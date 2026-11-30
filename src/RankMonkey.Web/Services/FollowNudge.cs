using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Domain;
using Group = RankMonkey.Web.Data.Group;

namespace RankMonkey.Web.Services;

/// <summary>
/// The suggestion to follow a bigger group (or place) where someone already counts and ranks near the top.
/// One at a time, and never again for a target once dismissed.
/// </summary>
public static class FollowNudge
{
    public const int MinAnswers = 20;
    public const double TopShare = 0.10;

    public static bool Qualifies(int rank, int total) => total >= MinAnswers && rank <= Math.Ceiling(total * TopShare);

    public record Nudge(string Target, string Name, string? GroupSlug, string? PlaceSlug, int Rank, int Total, bool RequiresApproval, string StatName)
    {
        public string Headline => $"You're {ValueFormat.Ordinal(Rank)} of {Total} for {StatName.ToLowerInvariant()} in {Name}.";
        public string RankingUrl => GroupSlug is { } g ? $"/g/{g}" : $"/place/{PlaceSlug}";
    }

    public static string GroupTarget(int groupId) => $"g:{groupId}";
    public static string PlaceTarget(int placeId) => $"p:{placeId}";

    /// <summary>The first suggestion worth showing: nearest bigger group first, then city, state and country.</summary>
    public static async Task<Nudge?> Find(AppDb db, Stat stat, Group group, string userId, CancellationToken cancellationToken = default)
    {
        if (!PersonValues.IsShareable(stat)) return null;
        var dismissed = (await db.NudgeDismissals.Where(d => d.UserId == userId).Select(d => d.Target).ToListAsync(cancellationToken)).ToHashSet();
        var viewer = new BoardViewer(userId, null);

        var ancestors = await Boards.AncestorIds(db, group.Id, cancellationToken);
        if (ancestors.Count > 0)
        {
            var followed = (await db.Members.Where(m => m.UserId == userId && ancestors.Contains(m.GroupId)).Select(m => m.GroupId).ToListAsync(cancellationToken)).ToHashSet();
            foreach (var id in ancestors.Where(a => !followed.Contains(a) && !dismissed.Contains(GroupTarget(a))))
            {
                var parent = await db.Groups.Include(g => g.Stats).FirstOrDefaultAsync(g => g.Id == id, cancellationToken);
                var parentStat = parent?.Stats.FirstOrDefault(s => s.ArchivedAt == null && s.LibraryKey == stat.LibraryKey && s.Kind == stat.Kind && s.Unit == stat.Unit);
                if (parent is null || parentStat is null) continue;
                if (parent.PlaceId is not null && !await LivesIn(db, userId, parent.PlaceId.Value, cancellationToken)) continue;

                var scope = BoardScope.ForGroup(parentStat, parent.Id, await Boards.SubtreeIds(db, parent.Id, cancellationToken));
                var measured = await Boards.Measure(db, scope, await Boards.FindMine(db, scope, viewer, cancellationToken), cancellationToken);
                if (measured.Mine is { } m && Qualifies(m.Rank, m.Total))
                    return new Nudge(GroupTarget(parent.Id), parent.Name, parent.Slug, null, m.Rank, m.Total, parent.RequiresJoinApproval, stat.Name);
            }
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        var def = MetricLibrary.Find(stat.LibraryKey);
        if (user is not { HomeCityId: not null, CountInPlaceRankings: true } || def is null || def.Kind != stat.Kind || def.Unit != stat.Unit) return null;

        var places = await db.Places.ToListAsync(cancellationToken);
        var followedPlaces = (await db.PlaceFollows.Where(f => f.UserId == userId).Select(f => f.PlaceId).ToListAsync(cancellationToken)).ToHashSet();
        foreach (var place in Places.Chain(places, user.HomeCityId).Where(p => !followedPlaces.Contains(p.Id) && !dismissed.Contains(PlaceTarget(p.Id))))
        {
            var scope = BoardScope.ForPlace(def, place, Places.CitiesIn(places, place.Id));
            var measured = await Boards.Measure(db, scope, await Boards.FindMine(db, scope, viewer, cancellationToken), cancellationToken);
            if (measured.Mine is { } m && Qualifies(m.Rank, m.Total))
                return new Nudge(PlaceTarget(place.Id), place.Name, null, place.Slug, m.Rank, m.Total, false, stat.Name);
        }
        return null;
    }

    /// <summary>Whether a person's home city is inside a place, for groups limited to that place.</summary>
    private static async Task<bool> LivesIn(AppDb db, string userId, int placeId, CancellationToken cancellationToken)
    {
        var home = await db.Users.Where(u => u.Id == userId).Select(u => u.HomeCityId).FirstOrDefaultAsync(cancellationToken);
        return PlaceLimit.Decide(await db.Places.ToListAsync(cancellationToken), placeId, false, true, home) == PlaceLimit.Gate.Open;
    }
}
