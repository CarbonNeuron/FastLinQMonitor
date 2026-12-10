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
    CollectionIssue[] Issues,
    IscsiInventory? Iscsi = null);

public sealed record PortSample(
    string PciAddress,
    string InterfaceName,
    string Driver,
    string? BoardSerial,
    string? Firmware,
    string? MacAddress,
    LinkState Link,
    int? SpeedMbps,
    PortCounters Counters,
    PortPlacement? Placement = null,
    EthernetDetails? Details = null);

public sealed record PortPlacement(
    string? CardLabel,
    string? PhysicalPort,
    string? FirmwareLabel,
    string? Source);

public sealed record EthernetDetails(
    string? NetworkMaster,
    int? Mtu,
    string? PermanentMac,
    string? Duplex,
    ulong? RxAlignErrors,
    ulong? RxCarrierErrors,
    ulong? RxOversizePackets,
    ulong? RxUndersizePackets,
    ulong? RxMulticastPackets,
    ulong? RxBroadcastPackets,
    ulong? TxErrorDrops,
    ulong? LinkChanges,
    RxQueueSample[] Queues);

public sealed record RxQueueSample(int Queue, ulong? Packets, ulong? HardwareErrors, ulong? AllocationErrors);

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
