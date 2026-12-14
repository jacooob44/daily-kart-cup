namespace DailyKartCup.Api.Services;

/// <summary>Every error is JSON shaped like { "error": "..." } so the game can show it.</summary>
public static class ApiErrors
{
    public static IResult BadRequest(string message) => Results.Json(new { error = message }, statusCode: 400);
    public static IResult Unauthorized() => Results.Json(new { error = "Unknown player. Please pick a name again." }, statusCode: 401);
    public static IResult NotFound(string message) => Results.Json(new { error = message }, statusCode: 404);
    public static IResult Rejected(string message) => Results.Json(new { error = message }, statusCode: 422);
}
