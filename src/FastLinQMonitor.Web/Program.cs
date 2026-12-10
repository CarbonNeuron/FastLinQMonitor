using FastLinQMonitor.Web;
using FastLinQMonitor.Web.Components;
using Microsoft.AspNetCore.DataProtection;

var builder = WebApplication.CreateBuilder(args);
var access = MonitorAccess.Load(builder.Configuration);
var targets = PollingTarget.Load(builder.Configuration);
var state = builder.Configuration["Monitor:StatePath"] ?? Path.Combine(builder.Environment.ContentRootPath, "data");
Directory.CreateDirectory(state);
builder.Services.AddSingleton(access);
builder.Services.AddSingleton(targets);
builder.Services.AddSingleton(new SnapshotStore(Path.Combine(state, "telemetry.db")));
builder.Services.AddHostedService<TelemetryPoller>();
builder.Services.AddDataProtection().SetApplicationName("FastLinQMonitor")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(state, "keys")));
builder.Services.AddAuthentication("Dashboard")
    .AddCookie("Dashboard", options =>
    {
        options.LoginPath = "/sign-in";
        options.Cookie.Name = "fastlinq-session";
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = false;
    });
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
app.MapGet("/sign-in", DashboardSignIn.Page).AllowAnonymous();
app.MapPost("/sign-in", DashboardSignIn.AuthenticateAsync).AllowAnonymous();
app.MapPost("/sign-out", DashboardSignIn.SignOutAsync).RequireAuthorization();
app.MapGet("/healthz", () => TypedResults.Ok()).AllowAnonymous();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode().RequireAuthorization();
app.Run();
