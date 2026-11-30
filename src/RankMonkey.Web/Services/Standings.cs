using RankMonkey.Web.Data;
using RankMonkey.Web.Domain;

namespace RankMonkey.Web.Services;

/// <summary>One leaderboard row. <c>MemberId</c> is only an id for the row on this page; <c>Anonymous</c> rows show "Member from Pune".</summary>
public record LeaderRow(int MemberId, int Rank, string Nickname, double RawValue, string Value, bool IsMe, bool Anonymous = false);

/// <summary>
/// Everything a page needs to show one stat's ranking from one person's point of view. A board with
/// many people lists only the top rows (plus the viewer), so <paramref name="Count"/> carries the true total.
/// </summary>
public record StatResult(Stat Stat, IReadOnlyList<LeaderRow> Rows, Standing? Mine, int Count = -1, LeaderRow? NearestAhead = null)
{
    public int Answered => Count >= 0 ? Count : Rows.Count;

    /// <summary>The closest person ahead, if any.</summary>
    public LeaderRow? Rival => NearestAhead ?? (Mine?.NextEntryId is { } id ? Rows.FirstOrDefault(r => r.MemberId == id) : null);

    /// <summary>Share of the others this member beats, 0 to 1. Alone on a stat counts as full.</summary>
    public double BeatenShare => Mine is null ? 0 : Mine.Total <= 1 ? 1 : (double)Mine.BeatenCount / (Mine.Total - 1);
}

public static class Standings
{
    public static StatResult For(Stat stat, IEnumerable<Answer> answers, IReadOnlyDictionary<int, string> nicknames, int? myMemberId)
    {
        var values = answers
            .Where(a => a.StatId == stat.Id && nicknames.ContainsKey(a.MemberId))
            .Select(a => (a.MemberId, a.Value))
            .ToList();
        var standings = Ranking.Rank(values, stat.Direction);

        var rows = standings.Values
            .OrderBy(s => stat.Direction == Direction.Neutral ? 0 : s.Rank)
            .ThenBy(s => stat.Direction == Direction.Neutral ? -s.Value : 0)
            .ThenBy(s => nicknames[s.EntryId], StringComparer.OrdinalIgnoreCase)
            .Select(s => new LeaderRow(s.EntryId, s.Rank, nicknames[s.EntryId], s.Value,
                ValueFormat.Display(s.Value, stat.Kind, stat.Unit), s.EntryId == myMemberId))
            .ToList();

        var mine = myMemberId is { } me && standings.TryGetValue(me, out var m) ? m : null;
        return new StatResult(stat, rows, mine);
    }

    /// <summary>Stats in the order a group page shows them: by category, then by when they were added.</summary>
    public static IEnumerable<IGrouping<string, Stat>> ByCategory(IEnumerable<Stat> stats) =>
        stats
            .OrderBy(s => CategoryOrder(s.Category))
            .ThenBy(s => s.Position)
            .GroupBy(s => s.Category);

    private static int CategoryOrder(string category)
    {
        var i = MetricLibrary.Categories.ToList().IndexOf(category);
        return i < 0 ? int.MaxValue : i;
    }
}

public static class Avatar
{
    public static string Initials(string nickname)
    {
        var parts = nickname.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "?";
        var first = char.ToUpperInvariant(parts[0][0]).ToString();
        return parts.Length > 1 ? first + char.ToUpperInvariant(parts[^1][0]) : first;
    }

    /// <summary>A stable colour slot (0–5) per nickname.</summary>
    public static int Hue(string nickname)
    {
        var h = 0;
        foreach (var c in nickname.ToLowerInvariant()) h = (h * 31 + c) & 0x7fffffff;
        return h % 6;
    }
}
