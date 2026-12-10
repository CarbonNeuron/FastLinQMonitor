using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using FastLinQMonitor.Contracts;

namespace FastLinQMonitor.Web;

internal sealed record PollingTarget(string Node, Uri Endpoint, string Token, string? TrustCertificate)
{
    public static PollingTarget[] Load(IConfiguration config)
    {
        var targets = new List<PollingTarget>();
        foreach (var entry in config.GetSection("Monitor:Targets").GetChildren())
        {
            var node = entry["NodeId"];
            var token = entry["Token"];
            if (string.IsNullOrWhiteSpace(node) || token is not { Length: >= 32 } ||
                !Uri.TryCreate(entry["Endpoint"], UriKind.Absolute, out var endpoint) ||
                endpoint.Scheme != Uri.UriSchemeHttps || endpoint.UserInfo.Length != 0 ||
                targets.Any(t => t.Node == node))
                throw new InvalidOperationException("Each monitor target needs a unique node ID, HTTPS endpoint, and token.");
            var trustFile = entry["TrustCertificate"];
            if (trustFile is not null && !File.Exists(trustFile))
                throw new InvalidOperationException($"The trust certificate for {node} was missing.");
            targets.Add(new(node, new Uri(endpoint, TelemetryApi.SnapshotPath), token, trustFile));
        }
        return targets.ToArray();
    }
}

internal sealed class TelemetryPoller(PollingTarget[] targets, SnapshotStore store, ILogger<TelemetryPoller> logger)
    : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken ct) =>
        Task.WhenAll(targets.Select(target => PollAsync(target, ct)));

    private async Task PollAsync(PollingTarget target, CancellationToken ct)
    {
        using var handler = new SocketsHttpHandler { AllowAutoRedirect = false };
        using var ca = target.TrustCertificate is { } path ? X509Certificate2.CreateFromPem(File.ReadAllText(path)) : null;
        if (ca is not null)
        {
            var trust = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust };
            trust.CustomTrustStore.Add(ca);
            handler.SslOptions.CertificateChainPolicy = trust;
        }

        using var http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(10),
            MaxResponseContentBufferSize = 512 * 1024
        };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", target.Token);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        var reporting = false;
        string? lastFailure = null;

        do
        {
            try
            {
                var snapshot = await http.GetFromJsonAsync(target.Endpoint, TelemetryJson.Default.NodeSnapshot, ct);
                var now = DateTimeOffset.UtcNow;
                if (snapshot is null || !IsValid(snapshot, target.Node, now))
                    throw new InvalidDataException("Agent returned an invalid snapshot.");
                await store.WriteAsync(snapshot, now, ct);
                if (!reporting)
                    logger.LogInformation("{Node} reporting {PortCount} interfaces", target.Node, snapshot.Ports.Length);
                reporting = true;
                lastFailure = null;
            }
            catch (Exception error) when (!ct.IsCancellationRequested &&
                error is HttpRequestException or IOException or OperationCanceledException or JsonException or Microsoft.Data.Sqlite.SqliteException)
            {
                if (lastFailure != error.Message)
                    logger.LogWarning("Polling {Node} failed: {Error}", target.Node, error.Message);
                reporting = false;
                lastFailure = error.Message;
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }

    private static bool IsValid(NodeSnapshot snapshot, string node, DateTimeOffset now) =>
        snapshot.NodeId == node && snapshot.BootId != Guid.Empty &&
        snapshot.CapturedAt >= now.AddMinutes(-2) && snapshot.CapturedAt <= now.AddMinutes(2) &&
        snapshot.Ports is { Length: <= 64 } && snapshot.Issues is { Length: <= 160 } &&
        snapshot.Ports.All(p => p is not null && p.Counters is not null && Enum.IsDefined(p.Link) &&
            p.PciAddress is { Length: 12 } && p.InterfaceName is { Length: > 0 and <= 15 } &&
            p.Driver is { Length: > 0 and <= 32 } && p.SpeedMbps is not <= 0) &&
        snapshot.Ports.Select(p => p.PciAddress).Distinct(StringComparer.OrdinalIgnoreCase).Count() == snapshot.Ports.Length &&
        snapshot.Issues.All(issue => issue is not null && !string.IsNullOrWhiteSpace(issue.Source) && issue.Detail is not null) &&
        IsValid(snapshot.Iscsi);

    private static bool IsValid(IscsiInventory? inventory) =>
        inventory is null || (
            inventory.Hosts is { Length: <= 128 } && inventory.Sessions is { Length: <= 512 } &&
            inventory.Hosts.All(host => host is not null && !string.IsNullOrWhiteSpace(host.Name)) &&
            inventory.Sessions.All(session => session is not null && session.Id >= 0 &&
                session.Connections is not null && session.Connections.All(connection => connection is not null) &&
                session.Paths is not null && session.Paths.All(path => path is not null)));

}
