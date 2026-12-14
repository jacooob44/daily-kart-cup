using DailyKartCup.Api.Services;
using Npgsql;
using Xunit;

namespace DailyKartCup.Api.Tests;

public class DatabaseUrlTests
{
    [Fact]
    public void Converts_a_neon_style_url()
    {
        string result = DatabaseUrl.ToNpgsql(
            "postgresql://kart_owner:p%40ss:word@ep-cool-name-123.eu-central-1.aws.neon.tech/dailykartcup?sslmode=require&channel_binding=require");

        var parsed = new NpgsqlConnectionStringBuilder(result);
        Assert.Equal("ep-cool-name-123.eu-central-1.aws.neon.tech", parsed.Host);
        Assert.Equal(5432, parsed.Port);
        Assert.Equal("dailykartcup", parsed.Database);
        Assert.Equal("kart_owner", parsed.Username);
        Assert.Equal("p@ss:word", parsed.Password);
        Assert.Equal(SslMode.Require, parsed.SslMode);
    }

    [Fact]
    public void Keeps_an_explicit_port()
    {
        var parsed = new NpgsqlConnectionStringBuilder(DatabaseUrl.ToNpgsql("postgres://u:p@localhost:6543/db"));
        Assert.Equal(6543, parsed.Port);
    }

    [Fact]
    public void Leaves_npgsql_format_alone()
    {
        const string connection = "Host=db;Database=dailykartcup;Username=kart;Password=kart";
        Assert.Equal(connection, DatabaseUrl.ToNpgsql(connection));
    }
}
