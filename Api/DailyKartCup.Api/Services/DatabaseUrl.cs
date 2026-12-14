using Npgsql;

namespace DailyKartCup.Api.Services;

/// <summary>
/// Hosting sites (Neon, Render, Railway, Heroku...) hand out database addresses as URLs like
/// <c>postgresql://user:password@host/dbname?sslmode=require</c>, but Npgsql wants the
/// <c>Host=...;Username=...</c> format. This converts the first into the second, so you can
/// paste whatever the site gives you. Strings already in Npgsql format are returned unchanged.
/// </summary>
public static class DatabaseUrl
{
    public static string ToNpgsql(string connection)
    {
        if (!connection.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) &&
            !connection.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            return connection;
        }

        var uri = new Uri(connection);
        string[] userInfo = uri.UserInfo.Split(':', 2);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.IsDefaultPort || uri.Port <= 0 ? 5432 : uri.Port,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : null,
        };

        // Query options, e.g. ?sslmode=require. Npgsql knows sslmode but not libpq's channel_binding.
        foreach (string pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] kv = pair.Split('=', 2);
            string key = Uri.UnescapeDataString(kv[0]);
            string value = kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : "";
            if (key.Equals("sslmode", StringComparison.OrdinalIgnoreCase))
            {
                builder.SslMode = Enum.Parse<SslMode>(value.Replace("-", ""), ignoreCase: true);
            }
        }

        return builder.ConnectionString;
    }
}
