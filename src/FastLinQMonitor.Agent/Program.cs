using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FastLinQMonitor.Agent;
using FastLinQMonitor.Contracts;
using Microsoft.AspNetCore.Http.HttpResults;

var node = Environment.GetEnvironmentVariable("FASTLINQ_NODE_ID") ?? Environment.MachineName.ToLowerInvariant();
var collector = new LinuxCollector(node);
if (args is ["--sample"])
{
    var snapshot = await collector.CollectAsync(CancellationToken.None);
    Console.WriteLine(JsonSerializer.Serialize(snapshot, TelemetryJson.Default.NodeSnapshot));
    return;
}

var token = Environment.GetEnvironmentVariable("FASTLINQ_AGENT_TOKEN");
if (token is not { Length: >= 32 })
    throw new InvalidOperationException("Set FASTLINQ_AGENT_TOKEN to a secret of at least 32 characters.");
var builder = WebApplication.CreateBuilder(args);
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.TypeInfoResolverChain.Insert(0, TelemetryJson.Default));
builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;
    options.Limits.MaxRequestBodySize = 0;
});
var app = builder.Build();
var gate = new SemaphoreSlim(1, 1);
NodeSnapshot? last = null;
var expectedToken = Encoding.UTF8.GetBytes(token);
app.MapGet(TelemetryApi.SnapshotPath, GetSnapshot);
await app.RunAsync();

async Task<Results<Ok<NodeSnapshot>, UnauthorizedHttpResult>> GetSnapshot(HttpRequest request, CancellationToken ct)
{
    if (!request.IsHttps ||
        !AuthenticationHeaderValue.TryParse(request.Headers.Authorization, out var header) ||
        !header.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) || header.Parameter is null ||
        !CryptographicOperations.FixedTimeEquals(expectedToken, Encoding.UTF8.GetBytes(header.Parameter)))
        return TypedResults.Unauthorized();

    await gate.WaitAsync(ct);
    try
    {
        if (last is null || DateTimeOffset.UtcNow - last.CapturedAt > TimeSpan.FromSeconds(3))
            last = await collector.CollectAsync(ct);
        request.HttpContext.Response.Headers.CacheControl = "no-store";
        return TypedResults.Ok(last);
    }
    finally { gate.Release(); }
}
