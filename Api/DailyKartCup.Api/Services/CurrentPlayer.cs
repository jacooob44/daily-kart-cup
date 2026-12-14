using DailyKartCup.Api.Data;

namespace DailyKartCup.Api.Services;

/// <summary>
/// Endpoint filter for routes that need a signed-in player. It reads the
/// X-Player-Token header, checks it, and stores the Player on the request
/// so the endpoint can use it. Without a valid token: 401.
/// </summary>
public class RequirePlayer(GameDb db) : IEndpointFilter
{
    public const string HeaderName = "X-Player-Token";
    const string ItemKey = "player";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var player = await FindAsync(context.HttpContext, db);
        if (player is null) return ApiErrors.Unauthorized();

        context.HttpContext.Items[ItemKey] = player;
        return await next(context);
    }

    /// <summary>The signed-in player, or null. Also usable on routes where signing in is optional.</summary>
    public static async Task<Player?> FindAsync(HttpContext http, GameDb db)
    {
        if (http.Items.TryGetValue(ItemKey, out var cached) && cached is Player p) return p;

        string? token = http.Request.Headers[HeaderName];
        if (!PlayerTokens.TryParse(token, out Guid id, out string secret)) return null;

        var player = await db.Players.FindAsync(id);
        return player is not null && PlayerTokens.Matches(secret, player.TokenHash) ? player : null;
    }

    public static Player Get(HttpContext http) => (Player)http.Items[ItemKey]!;
}
