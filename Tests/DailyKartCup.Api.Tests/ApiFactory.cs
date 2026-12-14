using System.Net.Http.Json;
using DailyKartCup.Api.Services;
using DailyKartCup.Core;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace DailyKartCup.Api.Tests;

/// <summary>
/// Runs the API in memory with its own temporary SQLite file and a fake clock,
/// so tests can decide what "today" is.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    readonly string dbPath = Path.Combine(Path.GetTempPath(), $"dkc-test-{Guid.NewGuid():N}.db");

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(DailyChallenge.FirstDay.AddHours(12)));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("ConnectionStrings:Default", $"Data Source={dbPath}");
        builder.UseSetting("RateLimit:WritesPerMinute", "100000");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
        });
    }

    public async Task<(HttpClient Client, string Token)> RegisterAsync(string name)
    {
        var client = CreateClient();
        var response = await client.PostAsJsonAsync("/api/players", new { name });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<RegisterBody>();
        client.DefaultRequestHeaders.Add(RequirePlayer.HeaderName, body!.Token);
        return (client, body.Token);
    }

    public string Today => DailyChallenge.ToDateKey(Clock.GetUtcNow().UtcDateTime);

    public DailyChallenge TodayChallenge => DailyChallenge.ForDate(Clock.GetUtcNow().UtcDateTime);

    /// <summary>A legal lap for today's track, at the given speed.</summary>
    public string LegalLap(float speed) =>
        GhostCodec.ToBase64(DailyKartCup.Tests.TestLaps.DriveCenterline(TodayChallenge.Track, speed));

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { File.Delete(dbPath); } catch (IOException) { }
    }

    public record RegisterBody(Guid PlayerId, string Name, string Token);
}
