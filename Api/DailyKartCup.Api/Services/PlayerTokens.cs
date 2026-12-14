using System.Security.Cryptography;
using System.Text;

namespace DailyKartCup.Api.Services;

/// <summary>
/// Players prove who they are with a token like "3f2a...c1.Qm9vb...". The first part
/// is their id, the second a random secret. We store only a hash of the secret,
/// like a password, so a leaked database doesn't leak working tokens.
/// </summary>
public static class PlayerTokens
{
    public static (string Token, byte[] Hash) Create(Guid playerId)
    {
        string secret = Base64Url(RandomNumberGenerator.GetBytes(32));
        return ($"{playerId:N}.{secret}", Hash(secret));
    }

    public static bool TryParse(string? token, out Guid playerId, out string secret)
    {
        playerId = Guid.Empty;
        secret = "";
        if (string.IsNullOrWhiteSpace(token)) return false;

        int dot = token.IndexOf('.');
        if (dot <= 0 || dot == token.Length - 1) return false;
        if (!Guid.TryParseExact(token[..dot], "N", out playerId)) return false;
        secret = token[(dot + 1)..];
        return true;
    }

    /// <summary>Constant-time compare, so timing can't reveal how much of a guess was right.</summary>
    public static bool Matches(string secret, byte[] storedHash) =>
        CryptographicOperations.FixedTimeEquals(Hash(secret), storedHash);

    static byte[] Hash(string secret) => SHA256.HashData(Encoding.UTF8.GetBytes(secret));

    static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
