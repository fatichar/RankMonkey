using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Domain;

namespace RankMonkey.Web.Data;

/// <summary>A named set of metrics shared with one audience. It has its own link and its own entries.</summary>
public class Board
{
    public int Id { get; set; }
    public string Slug { get; set; } = "";
    public string Name { get; set; } = "";
    public string OwnerDeviceId { get; set; } = "";
    public string? OwnerUserId { get; set; }
    /// <summary>The board this one was reused from, if any.</summary>
    public int? SourceBoardId { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<BoardMetric> Metrics { get; set; } = [];
    public List<Entry> Entries { get; set; } = [];
}

/// <summary>A metric as asked on one board. Copied from the library (or custom) so later library edits never change old boards.</summary>
public class BoardMetric
{
    public int Id { get; set; }
    public int BoardId { get; set; }
    public int Position { get; set; }
    public string? LibraryKey { get; set; }
    public string Name { get; set; } = "";
    public string Question { get; set; } = "";
    public ValueKind Kind { get; set; }
    public string Unit { get; set; } = "";
    public Direction Direction { get; set; }
}

/// <summary>One person's answers on one board. Guests are tied to a device; signing in attaches the user.</summary>
public class Entry
{
    public int Id { get; set; }
    public int BoardId { get; set; }
    public string DeviceId { get; set; } = "";
    public string? UserId { get; set; }
    public string Nickname { get; set; } = "";
    /// <summary>Short code this person's share link carries, so we can see whose share brought whom.</summary>
    public string ShareCode { get; set; } = "";
    /// <summary>The share code on the link this person arrived through, if any.</summary>
    public string? Via { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<EntryValue> Values { get; set; } = [];
}

public class EntryValue
{
    public int Id { get; set; }
    public int EntryId { get; set; }
    public int BoardMetricId { get; set; }
    public double Value { get; set; }
}

/// <summary>Append-only record of every value submitted, kept so personal progress can be shown later.</summary>
public class ValueHistory
{
    public long Id { get; set; }
    public int EntryId { get; set; }
    public int BoardMetricId { get; set; }
    public double Value { get; set; }
    public DateTime At { get; set; }
}

public class User
{
    /// <summary>The sign-in provider's stable subject id.</summary>
    public string Id { get; set; } = "";
    public string? Email { get; set; }
    public string? Name { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>Product analytics: opens, entries, shares, sign-ins.</summary>
public class Event
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public int? BoardId { get; set; }
    public string DeviceId { get; set; } = "";
    public string? Via { get; set; }
    public DateTime At { get; set; }
}

public class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<Board> Boards => Set<Board>();
    public DbSet<BoardMetric> BoardMetrics => Set<BoardMetric>();
    public DbSet<Entry> Entries => Set<Entry>();
    public DbSet<EntryValue> EntryValues => Set<EntryValue>();
    public DbSet<ValueHistory> ValueHistory => Set<ValueHistory>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Event> Events => Set<Event>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Board>(e =>
        {
            e.HasIndex(x => x.Slug).IsUnique();
            e.HasIndex(x => x.OwnerDeviceId);
            e.HasIndex(x => x.OwnerUserId);
            e.Property(x => x.Name).HasMaxLength(80);
            e.HasMany(x => x.Metrics).WithOne().HasForeignKey(x => x.BoardId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Entries).WithOne().HasForeignKey(x => x.BoardId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Entry>(e =>
        {
            e.HasIndex(x => new { x.BoardId, x.DeviceId }).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasIndex(x => x.DeviceId);
            e.Property(x => x.Nickname).HasMaxLength(24);
            e.HasMany(x => x.Values).WithOne().HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<EntryValue>().HasIndex(x => new { x.EntryId, x.BoardMetricId }).IsUnique();
        b.Entity<ValueHistory>().HasIndex(x => x.EntryId);
        b.Entity<Event>().HasIndex(x => new { x.BoardId, x.Name });
    }
}
