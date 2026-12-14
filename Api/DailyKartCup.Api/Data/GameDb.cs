using Microsoft.EntityFrameworkCore;

namespace DailyKartCup.Api.Data;

/// <summary>
/// Entity Framework Core database context. Works with SQLite (easy local
/// development, just a file) and PostgreSQL (production), picked in appsettings.
/// </summary>
public class GameDb(DbContextOptions<GameDb> options) : DbContext(options)
{
    public DbSet<Player> Players => Set<Player>();
    public DbSet<Run> Runs => Set<Run>();
    public DbSet<Group> Groups => Set<Group>();
    public DbSet<GroupMember> GroupMembers => Set<GroupMember>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Player>(e =>
        {
            e.Property(p => p.Name).HasMaxLength(16);
        });

        model.Entity<Run>(e =>
        {
            // One best run per player per day, and fast lookups for a day's leaderboard.
            e.HasIndex(r => new { r.PlayerId, r.Day }).IsUnique();
            e.HasIndex(r => new { r.Day, r.Frames });
            e.Property(r => r.Splits).HasMaxLength(100);
        });

        model.Entity<Group>(e =>
        {
            e.HasIndex(g => g.Code).IsUnique();
            e.Property(g => g.Code).HasMaxLength(8);
            e.Property(g => g.Name).HasMaxLength(32);
        });

        model.Entity<GroupMember>(e =>
        {
            e.HasKey(m => new { m.GroupId, m.PlayerId });
        });
    }
}
