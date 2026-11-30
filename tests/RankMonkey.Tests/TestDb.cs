using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Domain;
using RankMonkey.Web.Services;

namespace RankMonkey.Tests;

/// <summary>A throwaway in-memory SQLite database with the real schema and a few places (Pune, Mumbai, Bengaluru).</summary>
public sealed class TestDb : IDisposable
{
    private readonly SqliteConnection connection = new("DataSource=:memory:");
    private int groupCounter;
    private int memberCounter;

    public AppDb Db { get; }

    public TestDb(bool migrate = true)
    {
        connection.Open();
        Db = new AppDb(new DbContextOptionsBuilder<AppDb>().UseSqlite(connection).Options);
        if (migrate)
        {
            Db.Database.Migrate();
            foreach (var (city, state) in new[] { ("Pune", "MH"), ("Mumbai", "MH"), ("Bengaluru", "KA") })
                Places.Resolve(Db, Locations.Check("IN", state, city)!).GetAwaiter().GetResult();
        }
    }

    public SqliteConnection Connection => connection;

    /// <summary>The real worldwide location list from the web project, copied next to the tests at build time.</summary>
    public static LocationData Locations { get; } = new(Path.Combine(AppContext.BaseDirectory, "locations"));

    public void Dispose()
    {
        Db.Dispose();
        connection.Dispose();
    }

    public int City(string slug) => Db.Places.Single(p => p.Slug == slug).Id;

    public User User(string id, string? city = null, bool showName = false, bool countInPlaces = true)
    {
        var user = new User
        {
            Id = id, Name = id, CreatedAt = DateTime.UtcNow, ShowNameOnPlaceBoards = showName, CountInPlaceRankings = countInPlaces,
            HomeCityId = city is null ? null : City(city),
        };
        Db.Users.Add(user);
        Db.SaveChanges();
        return user;
    }

    /// <summary>A group with one library stat. A parent link is approved unless said otherwise.</summary>
    public (Group Group, Stat Stat) Group(string name, Group? parent = null, bool approved = true, string key = "plank")
    {
        var def = MetricLibrary.Find(key)!;
        var group = new Group
        {
            Slug = $"g{++groupCounter:D7}", Name = name, OwnerDeviceId = "owner", CreatedAt = DateTime.UtcNow,
            ParentGroupId = parent?.Id, ParentApproved = parent is not null && approved,
        };
        var stat = new Stat
        {
            LibraryKey = def.Key, Category = def.Category, Name = def.Name, Question = def.Question,
            Kind = def.Kind, Unit = def.Unit, Direction = def.Direction, CreatedAt = DateTime.UtcNow,
        };
        group.Stats.Add(stat);
        Db.Groups.Add(group);
        Db.SaveChanges();
        return (group, stat);
    }

    public Member Follow(Group group, string? userId, string? nickname = null)
    {
        var n = ++memberCounter;
        var member = new Member
        {
            GroupId = group.Id, DeviceId = $"dev{n:D29}", UserId = userId, Nickname = nickname ?? userId ?? $"Guest {n}",
            ShareCode = $"c{n:D5}", JoinedAt = DateTime.UtcNow,
        };
        Db.Members.Add(member);
        Db.SaveChanges();
        return member;
    }

    /// <summary>Saves a shared value for a signed-in person.</summary>
    public void Value(string userId, double value, string key = "plank", DateTime? at = null)
    {
        var def = MetricLibrary.Find(key)!;
        Db.PersonValues.Add(new PersonValue
        {
            UserId = userId, LibraryKey = key, Kind = def.Kind, Unit = def.Unit, Value = value, UpdatedAt = at ?? DateTime.UtcNow,
        });
        Db.SaveChanges();
    }

    /// <summary>A per-group answer (guests, custom stats).</summary>
    public void Answer(Member member, Stat stat, double value, DateTime? at = null)
    {
        Db.Answers.Add(new Answer { MemberId = member.Id, StatId = stat.Id, Value = value, CreatedAt = at ?? DateTime.UtcNow, UpdatedAt = at ?? DateTime.UtcNow });
        Db.SaveChanges();
    }

    public async Task<BoardResult> Board(Group group, Stat stat, string? viewerUser = null, int? viewerMember = null, int top = 50)
    {
        var ids = await Boards.SubtreeIds(Db, group.Id);
        return await Boards.Build(Db, stat, BoardScope.ForGroup(stat, group.Id, ids), new BoardViewer(viewerUser, viewerMember), group.Id, top);
    }
}
