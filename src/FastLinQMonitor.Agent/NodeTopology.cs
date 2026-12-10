using System.Text.Json;
using FastLinQMonitor.Contracts;

namespace FastLinQMonitor.Agent;

internal sealed record TopologyOverride(string? CardLabel, string? PhysicalPort, string? Source);

internal sealed class NodeTopology(Dictionary<string, TopologyOverride> overrides)
{
    public static NodeTopology Load()
    {
        var file = Environment.GetEnvironmentVariable("FASTLINQ_TOPOLOGY_FILE");
        if (string.IsNullOrWhiteSpace(file))
            return new(new(StringComparer.OrdinalIgnoreCase));

        var entries = JsonSerializer.Deserialize<Dictionary<string, TopologyOverride>>(
            File.ReadAllText(file), JsonSerializerOptions.Web)
            ?? throw new InvalidDataException("The topology file was empty.");
        return new(new(entries, StringComparer.OrdinalIgnoreCase));
    }

    public PortPlacement Resolve(string pciAddress, string? reportedPort, string? firmwareLabel)
    {
        overrides.TryGetValue(pciAddress, out var entry);
        return new(entry?.CardLabel, reportedPort ?? entry?.PhysicalPort, firmwareLabel,
            reportedPort is not null ? "Linux driver" : entry?.Source);
    }

    public static string? PhysicalName(string? name) =>
        name is { Length: > 1 } && name[0] == 'p' && name[1..].All(char.IsAsciiDigit) ? name : null;

    public static Dictionary<string, string> ParseDriverPorts(string? output)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (output is null)
            return result;
        using var json = JsonDocument.Parse(output);
        if (json.RootElement.ValueKind != JsonValueKind.Object ||
            !json.RootElement.TryGetProperty("port", out var ports) || ports.ValueKind != JsonValueKind.Object)
            return result;
        foreach (var asset in ports.EnumerateObject())
        {
            var port = asset.Value;
            if (port.ValueKind != JsonValueKind.Object ||
                !port.TryGetProperty("flavour", out var flavour) || flavour.ValueKind != JsonValueKind.String ||
                flavour.GetString() != "physical" ||
                !port.TryGetProperty("netdev", out var netdev) || netdev.ValueKind != JsonValueKind.String ||
                !port.TryGetProperty("port", out var number) || number.ValueKind != JsonValueKind.Number ||
                !number.TryGetUInt32(out var index))
                continue;
            result[netdev.GetString()!] = $"p{index}";
        }
        return result;
    }
}
