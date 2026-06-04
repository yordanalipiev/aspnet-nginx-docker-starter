using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders =
        ForwardedHeaders.XForwardedFor |
        ForwardedHeaders.XForwardedProto;

    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

var app = builder.Build();

app.UseForwardedHeaders();

app.MapGet("/", () => Results.Content("""
<!doctype html>
<html>
<head>
    <title>ASP.NET Core behind nginx with HTTPS</title>
</head>
<body>
    <h1>Hello from ASP.NET Core behind nginx</h1>
    <p>This site is running through HTTPS on yordan.ddns.net.</p>
</body>
</html>
""", "text/html"));

app.MapGet("/api/health", (HttpContext context) => new
{
    status = "ok",
    scheme = context.Request.Scheme,
    host = context.Request.Host.ToString(),
    machine = Environment.MachineName,
    timeUtc = DateTime.UtcNow
});

app.Run();