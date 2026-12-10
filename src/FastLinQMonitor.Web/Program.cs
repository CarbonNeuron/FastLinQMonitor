using FastLinQMonitor.Web;
using FastLinQMonitor.Web.Components;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authentication;

var builder = WebApplication.CreateBuilder(args);
var useForwardAuth = builder.Configuration.GetValue<bool>("Monitor:UseForwardAuth");
var targets = PollingTarget.Load(builder.Configuration);
var state = builder.Configuration["Monitor:StatePath"] ?? Path.Combine(builder.Environment.ContentRootPath, "data");
Directory.CreateDirectory(state);
builder.Services.AddSingleton(targets);
builder.Services.AddSingleton(new SnapshotStore(Path.Combine(state, "telemetry.db")));
builder.Services.AddHostedService<TelemetryPoller>();
builder.Services.AddDataProtection().SetApplicationName("FastLinQMonitor")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(state, "keys")));
var authentication = builder.Services.AddAuthentication("Dashboard");
if (useForwardAuth)
    authentication.AddScheme<AuthenticationSchemeOptions, ForwardAuthAuthentication>("Dashboard", _ => { });
else
{
    builder.Services.AddSingleton(MonitorAccess.Load(builder.Configuration));
    authentication.AddCookie("Dashboard", options =>
    {
        options.LoginPath = "/sign-in";
        options.Cookie.Name = "fastlinq-session";
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = false;
    });
}
builder.Services.AddAuthorization();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();

var app = builder.Build();
await app.Services.GetRequiredService<SnapshotStore>().InitializeAsync();
if (!app.Environment.IsDevelopment())
    app.UseExceptionHandler("/Error", createScopeForErrors: true);

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.MapStaticAssets();
if (!useForwardAuth)
{
    app.MapGet("/sign-in", DashboardSignIn.Page).AllowAnonymous();
    app.MapPost("/sign-in", DashboardSignIn.AuthenticateAsync).AllowAnonymous();
    app.MapPost("/sign-out", DashboardSignIn.SignOutAsync).RequireAuthorization();
}
app.MapGet("/healthz", () => TypedResults.Ok()).AllowAnonymous();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode().RequireAuthorization();
app.Run();
