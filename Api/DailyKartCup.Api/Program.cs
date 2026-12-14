using DailyKartCup.Api.Data;
using DailyKartCup.Api.Endpoints;
using DailyKartCup.Api.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// ----- Database: SQLite for local development, PostgreSQL in production -----
string connection = builder.Configuration.GetConnectionString("Default") ?? "Data Source=dailykartcup.db";
string provider = builder.Configuration.GetValue("Database:Provider", "Sqlite")!;
builder.Services.AddDbContext<GameDb>(options =>
{
    if (provider.Equals("Postgres", StringComparison.OrdinalIgnoreCase)) options.UseNpgsql(connection);
    else options.UseSqlite(connection);
});

// ----- Services -----
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<DailyChallenges>();
builder.Services.AddGameRateLimits(builder.Configuration);

// The WebGL game runs on another address than the API, so the browser needs CORS
// permission to call us. In development any origin is allowed.
string[] origins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
{
    if (origins.Length == 0) policy.AllowAnyOrigin();
    else policy.WithOrigins(origins);
    policy.AllowAnyHeader().AllowAnyMethod();
}));

var app = builder.Build();

// Create the database tables if they don't exist yet. Fine to start with; switch to
// EF Core migrations once the schema needs to change while real data exists.
using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<GameDb>().Database.EnsureCreated();
}

app.UseCors();
app.UseRateLimiter();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapDailyEndpoints();
app.MapPlayerEndpoints();
app.MapRunEndpoints();
app.MapLeaderboardEndpoints();
app.MapGroupEndpoints();

app.Run();

/// <summary>Lets the integration tests start the app in memory.</summary>
public partial class Program;
