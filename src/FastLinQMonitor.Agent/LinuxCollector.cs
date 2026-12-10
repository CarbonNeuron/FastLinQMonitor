using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using FastLinQMonitor.Contracts;

namespace FastLinQMonitor.Agent;

internal sealed class LinuxCollector(string nodeId)
{
    private readonly Guid _bootId = Guid.Parse(File.ReadAllText("/proc/sys/kernel/random/boot_id"));
    private Dictionary<string, string?> _serials = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset _refreshInventoryAt;

    public async Task<NodeSnapshot> CollectAsync(CancellationToken cancellationToken)
    {
        var capturedAt = DateTimeOffset.UtcNow;
        var issues = new List<CollectionIssue>();
        if (capturedAt >= _refreshInventoryAt)
        {
            var inventory = await ReadCommandAsync("/usr/sbin/devlink", ["-j", "dev", "info"], "devlink", issues, cancellationToken);
            if (inventory is not null)
            {
                try
                {
                    _serials = ParseSerials(inventory);
                    _refreshInventoryAt = capturedAt.AddMinutes(5);
                }
                catch (JsonException error)
                {
                    issues.Add(new("devlink", $"Unexpected inventory: {error.Message}"));
                }
            }
        }

        var ports = new List<PortSample>();
        foreach (var path in Directory.EnumerateDirectories("/sys/class/net"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var driver = LinkTargetName($"{path}/device/driver");
            if (driver != "qede")
                continue;

            var pciAddress = LinkTargetName($"{path}/device");
            if (pciAddress is null)
                continue;

            var name = Path.GetFileName(path);
            var driverInfo = await ReadCommandAsync("/usr/sbin/ethtool", ["-i", name], $"{name} driver", issues, cancellationToken);
            var statistics = await ReadCommandAsync("/usr/sbin/ethtool", ["-S", name], $"{name} statistics", issues, cancellationToken);
            var fields = ParseFields(statistics);
            var counters = new PortCounters(
                Counter(ReadFile(path, "statistics/rx_bytes")),
                Counter(ReadFile(path, "statistics/tx_bytes")),
                Counter(ReadFile(path, "statistics/rx_packets")),
                Counter(ReadFile(path, "statistics/tx_packets")),
                Counter(ReadFile(path, "statistics/rx_dropped")),
                Counter(ReadFile(path, "statistics/tx_dropped")),
                Counter(fields.GetValueOrDefault("rx_crc_errors")),
                Counter(fields.GetValueOrDefault("no_buff_discards")),
                Counter(fields.GetValueOrDefault("brb_discards")),
                Counter(fields.GetValueOrDefault("rx_pause_frames")),
                Counter(fields.GetValueOrDefault("tx_pause_frames")),
                Counter(fields.GetValueOrDefault("rx_pfc_frames")),
                Counter(fields.GetValueOrDefault("tx_pfc_frames")));
            var link = ReadFile(path, "carrier") switch
            {
                "1" => LinkState.Up,
                "0" => LinkState.Down,
                _ => ReadFile(path, "operstate") == "down" ? LinkState.Down : LinkState.Unknown
            };
            var speed = int.TryParse(ReadFile(path, "speed"), CultureInfo.InvariantCulture, out var mbps) && mbps > 0
                ? mbps
                : (int?)null;
            ports.Add(new(pciAddress, name, driver, _serials.GetValueOrDefault(pciAddress),
                ParseFields(driverInfo).GetValueOrDefault("firmware-version"), ReadFile(path, "address"),
                link, speed, counters));
        }

        if (ports.Count == 0)
            issues.Add(new("sysfs", "No qede network interfaces were found."));
        return new(nodeId, _bootId, capturedAt, ports.OrderBy(port => port.PciAddress).ToArray(), issues.ToArray());
    }

    private static Dictionary<string, string?> ParseSerials(string output)
    {
        using var json = JsonDocument.Parse(output);
        var serials = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (json.RootElement.ValueKind != JsonValueKind.Object ||
            !json.RootElement.TryGetProperty("info", out var devices) || devices.ValueKind != JsonValueKind.Object)
            return serials;
        foreach (var device in devices.EnumerateObject())
        {
            if (device.Name.StartsWith("pci/", StringComparison.Ordinal) &&
                device.Value.TryGetProperty("board.serial_number", out var serial) &&
                serial.ValueKind == JsonValueKind.String)
                serials[device.Name[4..]] = serial.GetString();
        }
        return serials;
    }

    private static Dictionary<string, string> ParseFields(string? output)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        if (output is null)
            return fields;
        foreach (var line in output.Split('\n'))
        {
            var colon = line.IndexOf(':');
            if (colon > 0)
                fields.TryAdd(line[..colon].Trim(), line[(colon + 1)..].Trim());
        }
        return fields;
    }

    private static ulong? Counter(string? raw) =>
        ulong.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static string? LinkTargetName(string path)
    {
        try { return new DirectoryInfo(path).ResolveLinkTarget(true)?.Name; }
        catch (IOException) { return null; } // Virtual interfaces have no PCI device link.
    }

    private static string? ReadFile(string directory, string name)
    {
        try { return File.ReadAllText(Path.Combine(directory, name)).Trim(); }
        catch (IOException) { return null; } // A driver may omit a field or remove an interface while polling.
        catch (UnauthorizedAccessException) { return null; }
    }

    private static async Task<string?> ReadCommandAsync(string executable, string[] args, string source,
        List<CollectionIssue> issues, CancellationToken cancellationToken)
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new(executable)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false
                }
            };
            foreach (var arg in args)
                process.StartInfo.ArgumentList.Add(arg);
            process.StartInfo.Environment["LC_ALL"] = "C";
            process.Start();

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
                await Task.WhenAll(stdout, stderr);
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
                cancellationToken.ThrowIfCancellationRequested();
                issues.Add(new(source, "Command timed out."));
                return null;
            }

            if (process.ExitCode == 0)
                return await stdout;
            issues.Add(new(source, $"Command exited with code {process.ExitCode}."));
            return null;
        }
        catch (Exception error) when (error is Win32Exception or IOException)
        {
            issues.Add(new(source, error.Message));
            return null;
        }
    }
}
