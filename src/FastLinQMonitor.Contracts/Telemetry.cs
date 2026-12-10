using System.Text.Json;
using System.Text.Json.Serialization;

namespace FastLinQMonitor.Contracts;

public static class TelemetryApi
{
    public const string SnapshotPath = "/api/v1/snapshots";
}

public sealed record NodeSnapshot(
    string NodeId,
    Guid BootId,
    DateTimeOffset CapturedAt,
    PortSample[] Ports,
    CollectionIssue[] Issues);

public sealed record PortSample(
    string PciAddress,
    string InterfaceName,
    string Driver,
    string? BoardSerial,
    string? Firmware,
    string? MacAddress,
    LinkState Link,
    int? SpeedMbps,
    PortCounters Counters);

public enum LinkState { Unknown, Down, Up }

public sealed record PortCounters(
    ulong? RxBytes,
    ulong? TxBytes,
    ulong? RxPackets,
    ulong? TxPackets,
    ulong? RxDropped,
    ulong? TxDropped,
    ulong? RxCrcErrors,
    ulong? RxNoBufferDiscards,
    ulong? RxBufferDiscards,
    ulong? RxPauseFrames,
    ulong? TxPauseFrames,
    ulong? RxPfcFrames,
    ulong? TxPfcFrames);

public sealed record CollectionIssue(string Source, string Detail);

[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    UseStringEnumConverter = true,
    RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(NodeSnapshot))]
public partial class TelemetryJson : JsonSerializerContext;
