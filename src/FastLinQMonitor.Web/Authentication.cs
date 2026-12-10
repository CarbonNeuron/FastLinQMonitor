using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;

namespace FastLinQMonitor.Web;

internal sealed record MonitorAccess(string Username, string Password)
{
    public static MonitorAccess Load(IConfiguration config)
    {
        var username = config["Monitor:DashboardUsername"];
        var password = config["Monitor:DashboardPassword"];
        if (string.IsNullOrWhiteSpace(username) || password is not { Length: >= 16 })
            throw new InvalidOperationException("Configure Monitor:DashboardUsername and a password of at least 16 characters.");
        return new(username, password);
    }

    public bool Verify(string username, string password) =>
        Equal(Username, username) & Equal(Password, password);

    private static bool Equal(string expected, string provided) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(provided));
}

internal static class DashboardSignIn
{
    public static IResult Page(HttpContext context, IAntiforgery antiforgery)
    {
        if (context.User.Identity?.IsAuthenticated == true)
            return TypedResults.LocalRedirect("/");

        context.Response.Headers.CacheControl = "no-store";
        var tokens = antiforgery.GetAndStoreTokens(context);
        var error = context.Request.Query.ContainsKey("invalid")
            ? """<p class="alert" role="alert">The username or password was incorrect.</p>"""
            : "";
        return Results.Content($"""
            <!doctype html>
            <html lang="en">
            <head>
                <meta charset="utf-8">
                <meta name="viewport" content="width=device-width, initial-scale=1">
                <title>Sign in · FastLinQ Monitor</title>
                <link rel="stylesheet" href="/app.css">
            </head>
            <body>
                <main class="card sign-in">
                    <div class="brand"><span class="brand-mark" aria-hidden="true"></span>FastLinQ Monitor</div>
                    <h1>Sign in</h1>
                    {error}
                    <form action="/sign-in" method="post">
                        <input type="hidden" name="{WebUtility.HtmlEncode(tokens.FormFieldName)}" value="{WebUtility.HtmlEncode(tokens.RequestToken)}">
                        <label>Username <input name="username" autocomplete="username" required></label>
                        <label>Password <input type="password" name="password" autocomplete="current-password" required></label>
                        <button type="submit">Sign in</button>
                    </form>
                </main>
            </body>
            </html>
            """, "text/html; charset=utf-8");
    }

    public static async Task<IResult> AuthenticateAsync(HttpContext context, IAntiforgery antiforgery, MonitorAccess access)
    {
        if (!context.Request.HasFormContentType || !await antiforgery.IsRequestValidAsync(context))
            return TypedResults.BadRequest();

        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        if (!access.Verify(form["username"].ToString(), form["password"].ToString()))
            return TypedResults.LocalRedirect("/sign-in?invalid=1");

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, access.Username)], "Dashboard");
        await context.SignInAsync(new ClaimsPrincipal(identity));
        return TypedResults.LocalRedirect("/");
    }

    public static async Task<IResult> SignOutAsync(HttpContext context, IAntiforgery antiforgery)
    {
        if (!await antiforgery.IsRequestValidAsync(context))
            return TypedResults.BadRequest();
        await context.SignOutAsync();
        return TypedResults.LocalRedirect("/sign-in");
    }
}
