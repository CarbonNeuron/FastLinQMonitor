namespace FastLinQMonitor.Contracts;

public sealed record IscsiInventory(
    bool KernelVisible,
    IscsiHostSample[] Hosts,
    IscsiSessionSample[] Sessions,
    DateTimeOffset? ProtocolCountersAt);

public sealed record IscsiHostSample(
    string Name,
    string? Transport,
    string? PciAddress,
    string? BoardSerial,
    string? InitiatorAddress,
    string? HardwareAddress,
    PortPlacement? Placement);

public sealed record IscsiSessionSample(
    int Id,
    string? Host,
    string? Target,
    string? State,
    string? TargetState,
    IscsiConnectionSample[] Connections,
    IscsiPathSample[] Paths,
    IscsiProtocolCounters? Protocol);

public sealed record IscsiConnectionSample(string Id, string? Address, int? Port, string? State);

public sealed record IscsiPathSample(
    string ScsiAddress,
    string? BlockDevice,
    string? State,
    int? QueueDepth,
    ulong? Requests,
    ulong? Completions,
    ulong? Errors,
    ulong? Timeouts,
    IscsiBlockCounters? Block);

public sealed record IscsiBlockCounters(
    ulong Reads, ulong ReadBytes, ulong ReadMilliseconds,
    ulong Writes, ulong WrittenBytes, ulong WriteMilliseconds,
    ulong InFlight, ulong BusyMilliseconds);

public sealed record IscsiProtocolCounters(
    ulong? TxDataOctets,
    ulong? RxDataOctets,
    ulong? ScsiCommands,
    ulong? ScsiResponses,
    ulong? DigestErrors,
    ulong? TimeoutErrors,
    ulong? Aborts);
