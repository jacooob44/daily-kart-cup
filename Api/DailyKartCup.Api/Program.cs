using DailyKartCup.Api.Data;
using DailyKartCup.Api.Endpoints;
using DailyKartCup.Api.Services;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Hosting sites like Render tell the app which port to listen on through a PORT variable.
string? port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrEmpty(port)) builder.WebHost.UseUrls($"http://+:{port}");

// ----- Database: SQLite for local development, PostgreSQL in production -----
// DATABASE_URL (a postgres:// address, as Neon and Render give you) wins if it is set,
// and switches the provider to PostgreSQL automatically.
string? databaseUrl = builder.Configuration["DATABASE_URL"];
string provider = string.IsNullOrEmpty(databaseUrl)
    ? builder.Configuration.GetValue("Database:Provider", "Sqlite")!
    : "Postgres";
string connection = !string.IsNullOrEmpty(databaseUrl)
    ? DatabaseUrl.ToNpgsql(databaseUrl)
    : builder.Configuration.GetConnectionString("Default") ?? "Data Source=dailykartcup.db";
builder.Services.AddDbContext<GameDb>(options =>
{
    if (provider.Equals("Postgres", StringComparison.OrdinalIgnoreCase))
        options.UseNpgsql(DatabaseUrl.ToNpgsql(connection));
    else options.UseSqlite(connection);
});

// Online, requests reach us through the host's proxy. Without this every player would
// look like the proxy's IP address and share one rate limit. ForwardLimit = 1 means we
// only trust the address the proxy itself added, so players can't fake theirs.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

// ----- Services -----
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<DailyChallenges>();
builder.Services.AddGameRateLimits(builder.Configuration);

// The WebGL game runs on another address than the API, so the browser needs CORS
// permission to call us. An empty list or "*" allows any website; otherwise list your
// game's addresses (wildcards like https://*.itch.zone work).
string[] origins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
{
    if (origins.Length == 0 || origins.Contains("*")) policy.AllowAnyOrigin();
    else policy.WithOrigins(origins).SetIsOriginAllowedToAllowWildcardSubdomains();
    policy.AllowAnyHeader().AllowAnyMethod();
}));

var app = builder.Build();

app.UseForwardedHeaders();

// Create the database tables if they don't exist yet. Fine to start with; switch to
// EF Core migrations once the schema needs to change while real data exists.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<GameDb>();
    // The database may still be starting (docker compose) or waking up (Neon), so retry a few times.
    for (int attempt = 1; ; attempt++)
    {
        try
        {
            db.Database.EnsureCreated();
            break;
        }
        catch (Exception e) when (attempt < 10)
        {
            app.Logger.LogWarning("Database not ready yet ({Message}). Retrying in 3 s...", e.Message);
            Thread.Sleep(TimeSpan.FromSeconds(3));
        }
    }
}

app.UseCors();
app.UseRateLimiter();

app.MapGet("/", () => Results.Text("Daily Kart Cup API is running. Try /health or /api/daily."));
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapDailyEndpoints();
app.MapPlayerEndpoints();
app.MapRunEndpoints();
app.MapLeaderboardEndpoints();
app.MapGroupEndpoints();

app.Run();

/// <summary>Lets the integration tests start the app in memory.</summary>
public partial class Program;
