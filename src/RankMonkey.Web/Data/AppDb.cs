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

    /// <summary>
    /// When set, only people whose home city is inside this place (a city, state or country) can join.
    /// Members who later move away stay members.
    /// </summary>
    public int? PlaceId { get; set; }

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

    /// <summary>The one city this person lives in. Their state and country follow from it.</summary>
    public int? HomeCityId { get; set; }
    /// <summary>When the home city last changed from one city to another (limits city-hopping).</summary>
    public DateTime? HomeCityChangedAt { get; set; }
    /// <summary>The person chose "not now" on the city prompt; ask again later.</summary>
    public DateTime? CityPromptDismissedAt { get; set; }
    /// <summary>Counted in the city, state and country rankings. On unless the person opts out.</summary>
    public bool CountInPlaceRankings { get; set; } = true;
    /// <summary>Show the nickname instead of "Member from Pune" on boards of groups and places they don't follow.</summary>
    public bool ShowNameOnPlaceBoards { get; set; }
    /// <summary>Don't let group members invite this person to follow their groups.</summary>
    public bool InvitesOff { get; set; }

    /// <summary>Random, unguessable id of the profile photo; changes with every upload so cached copies never go stale. Null when there is no photo.</summary>
    public string? PhotoKey { get; set; }
    /// <summary>The point of the photo (0 to 100, from the left) kept in the middle of the circle. Null means the centre.</summary>
    public int? PhotoX { get; set; }
    /// <summary>The point of the photo (0 to 100, from the top) kept in the middle of the circle. Null means the centre.</summary>
    public int? PhotoY { get; set; }
}

/// <summary>A signed-in person's profile photo, already shrunk by the browser. Kept apart from <see cref="User"/> so user queries never load the bytes.</summary>
public class UserPhoto
{
    public string UserId { get; set; } = "";
    public string ContentType { get; set; } = "";
    public byte[] Data { get; set; } = [];
    public DateTime UpdatedAt { get; set; }
}

public enum PlaceKind { City, State, Country }

/// <summary>
/// A built-in place: City → State → Country. Exactly one per place; nobody creates them.
/// A place ranks everyone whose home city is inside it. Rows are added when someone first picks a city.
/// </summary>
public class Place
{
    public int Id { get; set; }
    /// <summary>Stable key from the location list: "IN", "IN-MH" or "IN-MH/Pune".</summary>
    public string Code { get; set; } = "";
    public string Slug { get; set; } = "";
    public string Name { get; set; } = "";
    public PlaceKind Kind { get; set; }
    public int? ParentPlaceId { get; set; }
}

/// <summary>A signed-in person chose to follow a place, so it appears in their My Groups.</summary>
public class PlaceFollow
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public int PlaceId { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// One value per person per library stat, shared by every ranking that uses it.
/// Kind and unit are kept so a stat only reads a value it is really comparable to.
/// </summary>
public class PersonValue
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public string LibraryKey { get; set; } = "";
    public ValueKind Kind { get; set; }
    public string Unit { get; set; } = "";
    public double Value { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Append-only record of every shared value a person submitted.</summary>
public class PersonValueHistory
{
    public long Id { get; set; }
    public string UserId { get; set; } = "";
    public string LibraryKey { get; set; } = "";
    public double Value { get; set; }
    public DateTime At { get; set; }
}

/// <summary>"Don't suggest following this again": a dismissed follow nudge. Target is "g:{groupId}" or "p:{placeId}".</summary>
public class NudgeDismissal
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public string Target { get; set; } = "";
    public DateTime At { get; set; }
}

public enum InvitationStatus { Pending, Accepted, Declined }

/// <summary>
/// An in-app invitation to follow a group, sent from an anonymous leaderboard row.
/// The invited person's identity is never shown to the sender.
/// </summary>
public class Invitation
{
    public int Id { get; set; }
    public int GroupId { get; set; }
    /// <summary>The group's stat the invitation was sent from, so the invitee can see their rank there.</summary>
    public int? StatId { get; set; }
    public string ToUserId { get; set; } = "";
    public string FromDeviceId { get; set; } = "";
    public string? FromUserId { get; set; }
    public string FromNickname { get; set; } = "";
    /// <summary>The sender's share code, so a follow is credited to them like a ?via= link.</summary>
    public string FromShareCode { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public InvitationStatus Status { get; set; }
    public DateTime? RespondedAt { get; set; }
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
    public DbSet<UserPhoto> UserPhotos => Set<UserPhoto>();
    public DbSet<Place> Places => Set<Place>();
    public DbSet<PlaceFollow> PlaceFollows => Set<PlaceFollow>();
    public DbSet<PersonValue> PersonValues => Set<PersonValue>();
    public DbSet<PersonValueHistory> PersonValueHistory => Set<PersonValueHistory>();
    public DbSet<NudgeDismissal> NudgeDismissals => Set<NudgeDismissal>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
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
            e.HasOne<Place>().WithMany().HasForeignKey(x => x.PlaceId).OnDelete(DeleteBehavior.Restrict);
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
            e.HasIndex(x => new { x.StatId, x.Value });
            e.HasOne<Stat>().WithMany().HasForeignKey(x => x.StatId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<User>(e =>
        {
            e.Property(x => x.CountInPlaceRankings).HasDefaultValue(true);
            e.HasIndex(x => x.HomeCityId);
            e.HasIndex(x => x.PhotoKey).IsUnique();
            e.HasOne<Place>().WithMany().HasForeignKey(x => x.HomeCityId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<UserPhoto>().HasKey(x => x.UserId);

        b.Entity<Place>(e =>
        {
            e.HasIndex(x => x.Slug).IsUnique();
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Code).HasMaxLength(100);
            e.Property(x => x.Slug).HasMaxLength(80);
            e.Property(x => x.Name).HasMaxLength(80);
            e.HasOne<Place>().WithMany().HasForeignKey(x => x.ParentPlaceId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<PlaceFollow>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.PlaceId }).IsUnique();
            e.HasOne<Place>().WithMany().HasForeignKey(x => x.PlaceId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<PersonValue>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.LibraryKey }).IsUnique();
            e.HasIndex(x => new { x.LibraryKey, x.Value });
        });

        b.Entity<PersonValueHistory>().HasIndex(x => new { x.UserId, x.LibraryKey });

        b.Entity<NudgeDismissal>().HasIndex(x => new { x.UserId, x.Target }).IsUnique();

        b.Entity<Invitation>(e =>
        {
            e.HasOne<Group>().WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.GroupId, x.ToUserId }).IsUnique();
            e.HasIndex(x => new { x.ToUserId, x.Status });
            e.HasIndex(x => new { x.FromDeviceId, x.CreatedAt });
            e.HasIndex(x => new { x.FromUserId, x.CreatedAt });
            e.Property(x => x.FromNickname).HasMaxLength(24);
        });

        b.Entity<ValueHistory>().HasIndex(x => new { x.MemberId, x.StatId });
        b.Entity<Event>().HasIndex(x => new { x.GroupId, x.Name });
    }
}
