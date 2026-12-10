using System.Globalization;
using System.Text.Json;
using FastLinQMonitor.Contracts;

namespace FastLinQMonitor.Agent;

internal sealed partial class LinuxCollector
{
    private const string ProtocolStatsFile = "/run/fastlinq-iscsi/session-stats.json";

    private sealed record ProtocolStats(Guid BootId, DateTimeOffset CapturedAt,
        Dictionary<int, IscsiProtocolCounters> Sessions);

    private IscsiInventory CollectIscsi(DateTimeOffset now, List<CollectionIssue> issues, CancellationToken ct)
    {
        var visible = Directory.Exists("/sys/class/iscsi_host") || Directory.Exists("/sys/class/iscsi_session");
        var stats = ReadProtocolStats(now, issues);
        var hosts = new List<IscsiHostSample>();
        foreach (var path in Directories("/sys/class/iscsi_host", "host*"))
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(path);
            var pciPath = ClassDevice(path)?.Parent;
            var address = pciPath is { Name.Length: 12 } && pciPath.Name[4] == ':' && pciPath.Name[10] == '.'
                ? pciPath.Name
                : null;
            var board = address is null ? null : _serials.FirstOrDefault(entry =>
                entry.Key.AsSpan(0, 10).Equals(address.AsSpan(0, 10), StringComparison.OrdinalIgnoreCase)).Value;
            var placement = address is null ? null : _topology.Resolve(address, null, ReadFile(pciPath!.FullName, "label"));
            hosts.Add(new(name, ReadFile($"/sys/class/scsi_host/{name}", "proc_name"),
                address, board, ReadFile(path, "ipaddress"), ReadFile(path, "hwaddress"), placement));
        }

        var sessions = new List<IscsiSessionSample>();
        foreach (var path in Directories("/sys/class/iscsi_session", "session*"))
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(path);
            if (!int.TryParse(name.AsSpan("session".Length), CultureInfo.InvariantCulture, out var id))
                continue;
            var device = ClassDevice(path);
            if (device is null)
                continue;

            var connections = Directories(device.FullName, $"connection{id}:*").Select(connection =>
            {
                var connectionId = Path.GetFileName(connection);
                var directory = $"/sys/class/iscsi_connection/{connectionId}";
                return new IscsiConnectionSample(connectionId, ReadFile(directory, "address"),
                    ReadInteger(directory, "port"), ReadFile(directory, "state"));
            }).ToArray();

            var paths = new List<IscsiPathSample>();
            foreach (var target in Directories(device.FullName, "target*"))
            foreach (var lun in Directories(target, "*:*:*:*"))
            {
                var blockDevices = Directories($"{lun}/block", "*");
                if (blockDevices.Length == 0)
                    paths.Add(ReadLun(lun, null));
                else
                    paths.AddRange(blockDevices.Select(block => ReadLun(lun, block)));
            }

            sessions.Add(new(id, device.Parent?.Name, ReadFile(path, "targetname"), ReadFile(path, "state"),
                ReadFile(path, "target_state"), connections, paths.ToArray(), stats?.Sessions.GetValueOrDefault(id)));
        }

        return new(visible, hosts.OrderBy(host => host.Name, StringComparer.Ordinal).ToArray(),
            sessions.OrderBy(session => session.Id).ToArray(), stats?.CapturedAt);
    }

    private ProtocolStats? ReadProtocolStats(DateTimeOffset now, List<CollectionIssue> issues)
    {
        if (!File.Exists(ProtocolStatsFile))
            return null;
        try
        {
            var stats = JsonSerializer.Deserialize<ProtocolStats>(File.ReadAllText(ProtocolStatsFile), JsonSerializerOptions.Web);
            return stats?.BootId == _bootId && stats.Sessions is not null &&
                stats.CapturedAt >= now.AddSeconds(-90) && stats.CapturedAt <= now.AddSeconds(5) ? stats : null;
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            issues.Add(new("iSCSI protocol counters", "The local statistics report could not be read."));
            return null;
        }
    }

    private static IscsiPathSample ReadLun(string path, string? block) => new(
        Path.GetFileName(path), block is null ? null : Path.GetFileName(block), ReadFile(path, "state"),
        ReadInteger(path, "queue_depth"), ScsiCounter(path, "iorequest_cnt"), ScsiCounter(path, "iodone_cnt"),
        ScsiCounter(path, "ioerr_cnt"), ScsiCounter(path, "iotmo_cnt"), block is null ? null : ReadBlockCounters(block));

    private static IscsiBlockCounters? ReadBlockCounters(string path)
    {
        var fields = ReadFile(path, "stat")?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (fields is not { Length: >= 11 })
            return null;
        var counters = fields.Take(11).Select(Counter).ToArray();
        if (counters.Any(value => value is null))
            return null;
        // Linux block statistics use 512-byte sectors even on devices with larger logical blocks.
        if (counters[2] > ulong.MaxValue / 512 || counters[6] > ulong.MaxValue / 512)
            return null;
        return new(counters[0]!.Value, counters[2]!.Value * 512, counters[3]!.Value,
            counters[4]!.Value, counters[6]!.Value * 512, counters[7]!.Value,
            counters[8]!.Value, counters[9]!.Value);
    }

    private static ulong? ScsiCounter(string path, string key)
    {
        var value = ReadFile(path, key);
        return value?.StartsWith("0x", StringComparison.OrdinalIgnoreCase) == true
            ? ulong.TryParse(value.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var count) ? count : null
            : Counter(value);
    }

    private static DirectoryInfo? ClassDevice(string path)
    {
        // Resolve the class entry before its relative device symlink.
        var entry = LinkTargetPath(path);
        return entry is null ? null : LinkTargetPath(Path.Combine(entry.FullName, "device"));
    }

    private static DirectoryInfo? LinkTargetPath(string path)
    {
        try { return new DirectoryInfo(path).ResolveLinkTarget(true) as DirectoryInfo; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static string[] Directories(string path, string pattern)
    {
        try { return Directory.GetDirectories(path, pattern); }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }
}
