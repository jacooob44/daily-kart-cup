using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace DailyKartCup.Api.Services;

/// <summary>Stops one client spamming sign-ups or lap submissions: N writes per minute per IP address.</summary>
public static class RateLimits
{
    public const string Writes = "writes";

    public static IServiceCollection AddGameRateLimits(this IServiceCollection services, IConfiguration config)
    {
        int perMinute = config.GetValue("RateLimit:WritesPerMinute", 30);
        return services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(Writes, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1) }));
        });
    }
}
