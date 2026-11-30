using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Domain;

namespace RankMonkey.Web.Data;

/// <summary>A persistent set of people with one link. Stats are added to it over time.</summary>
public class Group
{
    public int Id { get; set; }
    public string Slug { get; set; } = "";
    public string Name { get; set; } = "";
    public string OwnerDeviceId { get; set; } = "";
    public string? OwnerUserId { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// A bigger group this one belongs to (Baner Vegans is part of Pune Vegans).
    /// Set by this group's admin; it only promotes the parent to members and never
    /// makes anyone a member of it.
    /// </summary>
    public int? ParentGroupId { get; set; }
    /// <summary>Whether the parent's admin accepted the link, so the parent lists this group.</summary>
    public bool ParentApproved { get; set; }
    public DateTime? ParentLinkedAt { get; set; }

    /// <summary>
    /// Listed on the Discover page so anyone can find it. Off by default:
    /// a group is link-only until its admin chooses to list it.
    /// </summary>
    public bool IsPublic { get; set; }
    public bool RequiresJoinApproval { get; set; }

    public List<Stat> Stats { get; set; } = [];
    public List<Member> Members { get; set; } = [];
}

/// <summary>
/// One number compared within one group, with its own ranking. Copied from the
/// library (or custom) so later library edits never change existing stats.
/// </summary>
public class Stat
{
    public int Id { get; set; }
    public int GroupId { get; set; }
    public int Position { get; set; }
    public string? LibraryKey { get; set; }
    public string Category { get; set; } = "";
    public string Name { get; set; } = "";
    public string Question { get; set; } = "";
    public ValueKind Kind { get; set; }
    public string Unit { get; set; } = "";
    public Direction Direction { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>Archived stats are hidden but keep their answers and history.</summary>
    public DateTime? ArchivedAt { get; set; }
}

/// <summary>A person in one group. Guests are tied to a device; signing in attaches the user.</summary>
public class Member
{
    public int Id { get; set; }
    public int GroupId { get; set; }
    public string DeviceId { get; set; } = "";
    public string? UserId { get; set; }
    public string Nickname { get; set; } = "";
    /// <summary>Short code this person's share links carry, so we can see whose share brought whom.</summary>
    public string ShareCode { get; set; } = "";
    /// <summary>The share code on the link this person first arrived through, if any.</summary>
    public string? Via { get; set; }
    public DateTime JoinedAt { get; set; }
    public List<Answer> Answers { get; set; } = [];
}

/// <summary>A request to join a group. Only approved requests become members.</summary>
public class JoinRequest
{
    public int Id { get; set; }
    public int GroupId { get; set; }
    public string DeviceId { get; set; } = "";
    public string? UserId { get; set; }
    public string Nickname { get; set; } = "";
    public string? Via { get; set; }
    public DateTime RequestedAt { get; set; }
}

/// <summary>One member's current value for one stat.</summary>
public class Answer
{
    public int Id { get; set; }
    public int MemberId { get; set; }
    public int StatId { get; set; }
    public double Value { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Append-only record of every value submitted, kept so personal progress can be shown later.</summary>
public class ValueHistory
{
    public long Id { get; set; }
    public int MemberId { get; set; }
    public int StatId { get; set; }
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

/// <summary>Product analytics: opens, joins, answers, shares, sign-ins.</summary>
public class Event
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public int? GroupId { get; set; }
    public int? StatId { get; set; }
    public string DeviceId { get; set; } = "";
    public string? Via { get; set; }
    public DateTime At { get; set; }
}

public class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<Group> Groups => Set<Group>();
    public DbSet<Stat> Stats => Set<Stat>();
    public DbSet<Member> Members => Set<Member>();
    public DbSet<JoinRequest> JoinRequests => Set<JoinRequest>();
    public DbSet<Answer> Answers => Set<Answer>();
    public DbSet<ValueHistory> ValueHistory => Set<ValueHistory>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Event> Events => Set<Event>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Group>(e =>
        {
            e.HasIndex(x => x.Slug).IsUnique();
            e.HasIndex(x => x.OwnerDeviceId);
            e.HasIndex(x => x.OwnerUserId);
            e.Property(x => x.Name).HasMaxLength(60);
            e.HasIndex(x => x.IsPublic);
            e.HasMany(x => x.Stats).WithOne().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Members).WithOne().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Group>().WithMany().HasForeignKey(x => x.ParentGroupId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<Member>(e =>
        {
            e.HasIndex(x => new { x.GroupId, x.DeviceId }).IsUnique();
            e.HasIndex(x => new { x.GroupId, x.UserId }).IsUnique().HasFilter("UserId IS NOT NULL");
            e.HasIndex(x => x.DeviceId);
            e.HasIndex(x => x.UserId);
            e.Property(x => x.Nickname).HasMaxLength(24);
            e.HasMany(x => x.Answers).WithOne().HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<JoinRequest>(e =>
        {
            e.HasOne<Group>().WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.GroupId, x.DeviceId }).IsUnique();
            e.HasIndex(x => new { x.GroupId, x.UserId }).IsUnique().HasFilter("UserId IS NOT NULL");
            e.HasIndex(x => x.UserId);
            e.Property(x => x.Nickname).HasMaxLength(24);
        });

        b.Entity<Answer>(e =>
        {
            e.HasIndex(x => new { x.MemberId, x.StatId }).IsUnique();
            e.HasIndex(x => x.StatId);
            e.HasOne<Stat>().WithMany().HasForeignKey(x => x.StatId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ValueHistory>().HasIndex(x => new { x.MemberId, x.StatId });
        b.Entity<Event>().HasIndex(x => new { x.GroupId, x.Name });
    }
}
