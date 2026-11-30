using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using Group = RankMonkey.Web.Data.Group;

namespace RankMonkey.Web.Services;

/// <summary>
/// Finding groups to join. Only groups their admin has listed (IsPublic) are ever shown,
/// plus bigger groups linked from groups you're already in.
/// </summary>
public class Discovery(AppDb db, Visitor visitor)
{
    public record Card(
        string Slug, string Name, int Members, IReadOnlyList<string> Stats, string? ParentName,
        bool IsMember, bool RequiresJoinApproval, string? Reason);

    /// <summary>
    /// Groups whose name matches, or whose bigger group's name matches (so "Pune" finds
    /// Baner Vegans too). Direct matches first, then by size.
    /// </summary>
    public async Task<List<Card>> Search(string query, int take = 30)
    {
        var q = query.Trim();
        if (q.Length == 0) return [];
        var pattern = $"%{q.Replace("%", "").Replace("_", "")}%";
        var ids = await db.Groups
            .Where(g => g.IsPublic)
            .Select(g => new
            {
                g.Id,
                Direct = EF.Functions.Like(g.Name, pattern),
                ViaParent = g.ParentApproved && db.Groups.Any(p => p.Id == g.ParentGroupId && EF.Functions.Like(p.Name, pattern)),
                Members = g.Members.Count,
            })
            .Where(x => x.Direct || x.ViaParent)
            .OrderByDescending(x => x.Direct)
            .ThenByDescending(x => x.Members)
            .Select(g => g.Id)
            .Take(take)
            .ToListAsync();
        return await Cards(ids.Select(id => (id, (string?)null)).ToList());
    }

    /// <summary>Most-joined listed groups the visitor isn't in.</summary>
    public async Task<List<Card>> Popular(int take = 12)
    {
        var mine = await MyGroupIds();
        var ids = await db.Groups
            .Where(g => g.IsPublic && !mine.Contains(g.Id))
            .OrderByDescending(g => g.Members.Count)
            .Select(g => g.Id)
            .Take(take)
            .ToListAsync();
        return await Cards(ids.Select(id => (id, (string?)null)).ToList());
    }

    /// <summary>
    /// Groups picked for this visitor: bigger groups above theirs, then listed groups
    /// that many of the people they compete with are also in.
    /// </summary>
    public async Task<List<Card>> Suggested(int take = 6)
    {
        var mine = await MyGroupIds();
        if (mine.Count == 0) return [];

        var picks = new List<(int Id, string? Reason)>();

        // Bigger groups: the parent of each group they're in, if they haven't joined it.
        var myGroups = await db.Groups.Where(g => mine.Contains(g.Id)).Select(g => new { g.Name, g.ParentGroupId }).ToListAsync();
        foreach (var g in myGroups.Where(g => g.ParentGroupId is { } p && !mine.Contains(p)))
            if (picks.All(x => x.Id != g.ParentGroupId)) picks.Add((g.ParentGroupId!.Value, $"{g.Name} is part of it"));

        // Groups their fellow members are in.
        var device = visitor.DeviceId;
        var user = visitor.UserId;
        var fellows = db.Members.Where(m => mine.Contains(m.GroupId) && m.DeviceId != device && (user == null || m.UserId != user))
            .Select(m => m.DeviceId);
        var shared = await db.Members
            .Where(m => fellows.Contains(m.DeviceId) && !mine.Contains(m.GroupId))
            .Join(db.Groups.Where(g => g.IsPublic), m => m.GroupId, g => g.Id, (m, g) => new { g.Id, m.DeviceId })
            .GroupBy(x => x.Id)
            .Select(x => new { Id = x.Key, People = x.Select(y => y.DeviceId).Distinct().Count() })
            .OrderByDescending(x => x.People)
            .Take(take)
            .ToListAsync();
        foreach (var s in shared.Where(s => s.People >= 2 && picks.All(p => p.Id != s.Id)))
            picks.Add((s.Id, $"{s.People} people from your groups are in it"));

        return await Cards(picks.Take(take).ToList());
    }

    public async Task<HashSet<int>> MyGroupIds()
    {
        var device = visitor.DeviceId;
        var user = visitor.UserId;
        var ids = await db.Members
            .Where(m => (user != null && m.UserId == user) || (m.DeviceId == device && (m.UserId == null || m.UserId == user)))
            .Select(m => m.GroupId)
            .ToListAsync();
        return ids.ToHashSet();
    }

    private async Task<List<Card>> Cards(List<(int Id, string? Reason)> picks)
    {
        if (picks.Count == 0) return [];
        var ids = picks.Select(p => p.Id).ToList();
        var mine = await MyGroupIds();
        var rows = await db.Groups
            .Where(g => ids.Contains(g.Id))
            .Select(g => new
            {
                g.Id, g.Slug, g.Name, g.RequiresJoinApproval,
                Members = g.Members.Count,
                Stats = g.Stats.Where(s => s.ArchivedAt == null).OrderBy(s => s.Position).Select(s => s.Name).ToList(),
                Parent = db.Groups.Where(p => p.Id == g.ParentGroupId && g.ParentApproved).Select(p => p.Name).FirstOrDefault(),
            })
            .ToListAsync();
        var byId = rows.ToDictionary(r => r.Id);
        return picks
            .Where(p => byId.ContainsKey(p.Id))
            .Select(p =>
            {
                var r = byId[p.Id];
                return new Card(r.Slug, r.Name, r.Members, r.Stats, r.Parent, mine.Contains(r.Id), r.RequiresJoinApproval, p.Reason);
            })
            .ToList();
    }
}
