using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Domain;
using Group = RankMonkey.Web.Data.Group;

namespace RankMonkey.Web.Services;

/// <summary>Who is looking at a board: their account and/or their member row in the board's own group.</summary>
public record BoardViewer(string? UserId, int? MemberId);

/// <summary>
/// What a board ranks. A group board ranks the people counted in a group (the people who follow it plus,
/// for library stats, signed-in people in its approved child groups, each once). A place board ranks
/// the signed-in people whose home city is in the place.
/// </summary>
public record BoardScope(
    string? LibraryKey, ValueKind Kind, string Unit, Direction Direction,
    bool Shared, int? StatId, IReadOnlyList<int> GroupIds, IReadOnlyList<int>? CityIds, bool PlaceBoard, int? PlaceId = null)
{
    public static BoardScope ForGroup(Stat stat, int rootGroupId, IReadOnlyList<int> groupIds, IReadOnlyList<int>? cityFilter = null) =>
        new(stat.LibraryKey, stat.Kind, stat.Unit, stat.Direction, PersonValues.IsShareable(stat), stat.Id,
            groupIds.Count == 0 ? [rootGroupId] : groupIds, cityFilter, false);

    public static BoardScope ForPlace(MetricDef def, Place place, IReadOnlyList<int> cityIds) =>
        new(def.Key, def.Kind, def.Unit, def.Direction, true, null, [], cityIds, true, place.Id);

    public bool LowerWins => Direction == Direction.LowerIsBetter;
}

/// <summary>One person's value on a board, before names are decided. Either a shared value (UserId) or a per-group answer (MemberId).</summary>
public record Cand
{
    public string? UserId { get; init; }
    public int? MemberId { get; init; }
    public string? Nickname { get; init; }
    public double Value { get; init; }
    public DateTime At { get; init; }

    /// <summary>For building one in memory. Queries use member initialisers so they stay translatable.</summary>
    public static Cand Of(string? userId, int? memberId, string? nickname, double value, DateTime at) =>
        new() { UserId = userId, MemberId = memberId, Nickname = nickname, Value = value, At = at };
}

/// <summary>The ranking figures that need no leaderboard rows: how many answered and where the viewer stands.</summary>
public record Measured(Cand? Me, Standing? Mine, int Total);

public record BoardResult(StatResult Result, IReadOnlyDictionary<int, string> AnonymousUsers);

/// <summary>
/// Ranking queries. Everything is computed in SQL (counts, nearest rival, top rows), so a page never loads a
/// whole hierarchy or place into memory.
/// </summary>
public static class Boards
{
    public const int TopRows = 50;

    // ---- group trees -------------------------------------------------------------------------------

    /// <summary>The group and every group beneath it through approved parent links, found in one query.</summary>
    public static async Task<List<int>> SubtreeIds(AppDb db, int rootId, CancellationToken cancellationToken = default)
    {
        var max = GroupLinks.MaxDepth;
        var ids = await db.Database.SqlQuery<int>($"""
            WITH RECURSIVE sub(Id, Depth) AS (
              SELECT {rootId}, 0
              UNION
              SELECT g."Id", sub.Depth + 1 FROM "Groups" g JOIN sub ON g."ParentGroupId" = sub.Id
              WHERE g."ParentApproved" = 1 AND sub.Depth < {max})
            SELECT Id AS "Value" FROM sub
            """).ToListAsync(cancellationToken);
        return ids.Distinct().ToList();
    }

    /// <summary>The groups above this one through approved links, nearest first, found in one query.</summary>
    public static async Task<List<int>> AncestorIds(AppDb db, int groupId, CancellationToken cancellationToken = default)
    {
        var max = GroupLinks.MaxDepth;
        var ids = await db.Database.SqlQuery<int>($"""
            WITH RECURSIVE up(Id, Depth) AS (
              SELECT "ParentGroupId", 1 FROM "Groups"
              WHERE "Id" = {groupId} AND "ParentApproved" = 1 AND "ParentGroupId" IS NOT NULL
              UNION
              SELECT g."ParentGroupId", up.Depth + 1 FROM "Groups" g JOIN up ON g."Id" = up.Id
              WHERE g."ParentApproved" = 1 AND g."ParentGroupId" IS NOT NULL AND up.Depth < {max})
            SELECT Id AS "Value" FROM up ORDER BY Depth
            """).ToListAsync(cancellationToken);
        return ids.Distinct().ToList();
    }

    // ---- candidate queries -------------------------------------------------------------------------

    private static IQueryable<Cand> SharedCands(AppDb db, BoardScope s)
    {
        var key = s.LibraryKey;
        var kind = s.Kind;
        var unit = s.Unit;
        var q = db.PersonValues.Where(v => v.LibraryKey == key && v.Kind == kind && v.Unit == unit);
        int[]? cities = s.CityIds?.ToArray();
        if (s.PlaceBoard)
        {
            q = q.Where(v => db.Users.Any(u => u.Id == v.UserId && u.CountInPlaceRankings && u.HomeCityId != null && cities!.Contains(u.HomeCityId.Value)));
        }
        else
        {
            int[] ids = [.. s.GroupIds];
            q = q.Where(v => db.Members.Any(m => m.UserId == v.UserId && ids.Contains(m.GroupId)));
            if (cities is not null)
                q = q.Where(v => db.Users.Any(u => u.Id == v.UserId && u.HomeCityId != null && cities.Contains(u.HomeCityId.Value)));
        }
        return q.Select(v => new Cand { UserId = v.UserId, Value = v.Value, At = v.UpdatedAt });
    }

    /// <summary>Per-group answers on the board's own stat: guests, and everyone for stats that aren't shared.</summary>
    private static IQueryable<Cand> AnswerCands(AppDb db, BoardScope s)
    {
        var statId = s.StatId ?? -1;
        var shared = s.Shared;
        int[]? cities = s.CityIds?.ToArray();
        var q = from a in db.Answers
                where a.StatId == statId
                join m in db.Members on a.MemberId equals m.Id
                where !shared || m.UserId == null
                select new { a, m };
        if (cities is not null)
            q = q.Where(x => x.m.UserId != null && db.Users.Any(u => u.Id == x.m.UserId && u.HomeCityId != null && cities.Contains(u.HomeCityId.Value)));
        return q.Select(x => new Cand { UserId = x.m.UserId, MemberId = x.m.Id, Nickname = x.m.Nickname, Value = x.a.Value, At = x.a.UpdatedAt });
    }

    private static IQueryable<Cand> Beating(IQueryable<Cand> q, BoardScope s, double v) =>
        s.LowerWins ? q.Where(c => c.Value < v) : q.Where(c => c.Value > v);

    private static IQueryable<Cand> Ordered(IQueryable<Cand> q, BoardScope s) =>
        s.LowerWins ? q.OrderBy(c => c.Value).ThenBy(c => c.At) : q.OrderByDescending(c => c.Value).ThenBy(c => c.At);

    // ---- measuring -----------------------------------------------------------------------------------

    private record Counts(int Total, int Higher, int Lower, int Equal);

    private static async Task<Counts> Count(IQueryable<Cand> q, double? mine, CancellationToken cancellationToken)
    {
        var v = mine ?? 0;
        var counts = await q.GroupBy(_ => 1)
            .Select(g => new Counts(g.Count(), g.Count(c => c.Value > v), g.Count(c => c.Value < v), g.Count(c => c.Value == v)))
            .FirstOrDefaultAsync(cancellationToken);
        return counts ?? new Counts(0, 0, 0, 0);
    }

    /// <summary>The viewer's own value on this board, if they are counted on it. One query.</summary>
    public static async Task<Cand?> FindMine(AppDb db, BoardScope s, BoardViewer viewer, CancellationToken cancellationToken = default)
    {
        if (s.Shared && viewer.UserId is { } user)
            return await SharedCands(db, s).Where(c => c.UserId == user).FirstOrDefaultAsync(cancellationToken);
        if (!s.PlaceBoard && viewer.MemberId is { } member)
            return await AnswerCands(db, s).Where(c => c.MemberId == member).FirstOrDefaultAsync(cancellationToken);
        return null;
    }

    /// <summary>How many answered and where the viewer stands. Two count queries, no rows.</summary>
    public static async Task<Measured> Measure(AppDb db, BoardScope s, Cand? mine, CancellationToken cancellationToken = default)
    {
        var shared = await Count(SharedCands(db, s), mine?.Value, cancellationToken);
        var own = s.PlaceBoard ? new Counts(0, 0, 0, 0) : await Count(AnswerCands(db, s), mine?.Value, cancellationToken);
        var total = shared.Total + own.Total;
        if (mine is null) return new Measured(null, null, total);

        var higher = shared.Higher + own.Higher;
        var lower = shared.Lower + own.Lower;
        var better = s.LowerWins ? lower : higher;
        var beaten = s.LowerWins ? higher : lower;
        var standing = new Standing(0, mine.Value, better + 1, total, Math.Max(0, shared.Equal + own.Equal - 1), lower, beaten, null, null);
        return new Measured(mine, standing, total);
    }

    // ---- full board ----------------------------------------------------------------------------------

    /// <summary>
    /// A leaderboard: the top rows, the viewer's own row, and their nearest rival, with the true total.
    /// Names follow the privacy rules: followers are named, everyone else is "Member from Pune" unless they opted in.
    /// </summary>
    public static async Task<BoardResult> Build(AppDb db, Stat stat, BoardScope s, BoardViewer viewer, int? followGroupId,
        int top = TopRows, CancellationToken cancellationToken = default)
    {
        var mine = await FindMine(db, s, viewer, cancellationToken);
        var measured = await Measure(db, s, mine, cancellationToken);

        var shown = (await Ordered(SharedCands(db, s), s).Take(top).ToListAsync(cancellationToken))
            .Concat(s.PlaceBoard ? [] : await Ordered(AnswerCands(db, s), s).Take(top).ToListAsync(cancellationToken))
            .ToList();
        shown = (s.LowerWins ? shown.OrderBy(c => c.Value) : shown.OrderByDescending(c => c.Value)).ThenBy(c => c.At).Take(top).ToList();

        Cand? rival = null;
        if (mine is not null && measured.Mine!.Rank > 1)
        {
            var near = new List<Cand>();
            near.AddRange(await Nearest(SharedCands(db, s), s, mine.Value, cancellationToken));
            if (!s.PlaceBoard) near.AddRange(await Nearest(AnswerCands(db, s), s, mine.Value, cancellationToken));
            rival = near.OrderBy(c => Math.Abs(c.Value - mine.Value)).ThenBy(c => c.At).FirstOrDefault();
        }

        var all = shown.ToList();
        if (mine is not null && !all.Any(c => Same(c, mine))) all.Add(mine);
        if (rival is not null && !all.Any(c => Same(c, rival))) all.Add(rival);
        var names = await Names(db, s, all, followGroupId, cancellationToken);

        var entry = 0;
        var ids = new Dictionary<Cand, int>();
        int IdOf(Cand c) => ids.TryGetValue(c, out var id) ? id : ids[c] = ++entry;

        var inShown = shown.Select(c => (Cand: c, Rank: 1 + shown.Count(o => Beats(s, o.Value, c.Value)))).ToList();
        var rows = new List<LeaderRow>();
        var anonymous = new Dictionary<int, string>();

        LeaderRow Row(Cand c, int rank)
        {
            var (name, anon) = names[Key(c)];
            var isMe = mine is not null && Same(c, mine);
            var id = IdOf(c);
            if (anon && !isMe && c.UserId is not null) anonymous[id] = c.UserId;
            return new LeaderRow(id, rank, name, c.Value, ValueFormat.Display(c.Value, stat.Kind, stat.Unit), isMe, anon);
        }

        foreach (var (c, rank) in inShown) rows.Add(Row(c, rank));
        if (mine is not null && !shown.Any(c => Same(c, mine))) rows.Add(Row(mine, measured.Mine!.Rank));

        LeaderRow? rivalRow = null;
        if (rival is not null)
        {
            var existing = rows.FirstOrDefault(r => IdOf(rival) == r.MemberId);
            if (existing is not null) rivalRow = existing;
            else
            {
                var better = (await Count(SharedCands(db, s), rival.Value, cancellationToken), s.PlaceBoard ? null : await Count(AnswerCands(db, s), rival.Value, cancellationToken));
                var h = better.Item1.Higher + (better.Item2?.Higher ?? 0);
                var l = better.Item1.Lower + (better.Item2?.Lower ?? 0);
                rivalRow = Row(rival, (s.LowerWins ? l : h) + 1);
            }
        }

        var standing = measured.Mine is { } m && mine is not null
            ? m with
            {
                EntryId = IdOf(mine),
                NextEntryId = rival is null ? null : IdOf(rival),
                GapToNext = rival is null ? null : Math.Abs(rival.Value - mine.Value),
            }
            : null;

        return new BoardResult(new StatResult(stat, rows, standing, measured.Total, rivalRow), anonymous);
    }

    private static async Task<List<Cand>> Nearest(IQueryable<Cand> q, BoardScope s, double v, CancellationToken cancellationToken)
    {
        var ahead = Beating(q, s, v);
        return await (s.LowerWins ? ahead.OrderByDescending(c => c.Value) : ahead.OrderBy(c => c.Value)).ThenBy(c => c.At)
            .Take(1).ToListAsync(cancellationToken);
    }

    private static bool Beats(BoardScope s, double a, double b) => s.LowerWins ? a < b : a > b;

    private static string Key(Cand c) => c.MemberId is { } m ? $"m:{m}" : $"u:{c.UserId}";

    private static bool Same(Cand a, Cand b) => Key(a) == Key(b);

    // ---- names ---------------------------------------------------------------------------------------

    private static async Task<Dictionary<string, (string Name, bool Anonymous)>> Names(
        AppDb db, BoardScope s, List<Cand> cands, int? followGroupId, CancellationToken cancellationToken)
    {
        var userIds = cands.Where(c => c.MemberId is null && c.UserId is not null).Select(c => c.UserId!).Distinct().ToList();
        var users = userIds.Count == 0 ? [] : await db.Users.Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, cancellationToken);
        var places = await db.Places.ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);

        // Followers of the board's own group are named by the nickname they chose there.
        var followers = followGroupId is { } g && userIds.Count > 0
            ? await db.Members.Where(m => m.GroupId == g && m.UserId != null && userIds.Contains(m.UserId))
                .ToDictionaryAsync(m => m.UserId!, m => m.Nickname, cancellationToken)
            : [];
        var placeFollowers = s.PlaceId is { } p && userIds.Count > 0
            ? (await db.PlaceFollows.Where(f => f.PlaceId == p && userIds.Contains(f.UserId)).Select(f => f.UserId).ToListAsync(cancellationToken)).ToHashSet()
            : [];

        // For people who opted in to being named: the nickname they used most recently, else their account name.
        var optedIn = userIds.Where(id => users.TryGetValue(id, out var u) && (u.ShowNameOnPlaceBoards || placeFollowers.Contains(id))).ToList();
        var nicknames = optedIn.Count == 0
            ? []
            : (await db.Members.Where(m => m.UserId != null && optedIn.Contains(m.UserId)).OrderByDescending(m => m.JoinedAt)
                .Select(m => new { m.UserId, m.Nickname }).ToListAsync(cancellationToken))
                .GroupBy(m => m.UserId!).ToDictionary(x => x.Key, x => x.First().Nickname);

        var result = new Dictionary<string, (string, bool)>();
        foreach (var c in cands)
        {
            if (c.MemberId is not null) { result[Key(c)] = (c.Nickname ?? "Member", false); continue; }
            users.TryGetValue(c.UserId!, out var user);

            if (followers.TryGetValue(c.UserId!, out var nick)) result[Key(c)] = (nick, false);
            else if (optedIn.Contains(c.UserId!))
                result[Key(c)] = (nicknames.GetValueOrDefault(c.UserId!) ?? Trim(user?.Name) ?? "Member", false);
            else
                result[Key(c)] = (user?.HomeCityId is { } city && places.TryGetValue(city, out var cityName) ? $"Member from {cityName}" : "Member", true);
        }
        return result;
    }

    private static string? Trim(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : name.Length <= 24 ? name : name[..24].TrimEnd();

    // ---- places --------------------------------------------------------------------------------------

    /// <summary>A stat object for a library metric, so a place board can reuse the group board's formatting.</summary>
    public static Stat StatFor(MetricDef def) => new()
    {
        LibraryKey = def.Key, Category = def.Category, Name = def.Name, Question = def.Question,
        Kind = def.Kind, Unit = def.Unit, Direction = def.Direction,
    };

    /// <summary>How many people answered each library stat in a place, in one grouped query.</summary>
    public static async Task<Dictionary<string, int>> PlaceCounts(AppDb db, IReadOnlyList<int> cityList, CancellationToken cancellationToken = default)
    {
        int[] cityIds = [.. cityList];
        return await (from v in db.PersonValues
               join u in db.Users on v.UserId equals u.Id
               where u.CountInPlaceRankings && u.HomeCityId != null && cityIds.Contains(u.HomeCityId.Value)
               group v by v.LibraryKey into g
               select new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);
    }
}
