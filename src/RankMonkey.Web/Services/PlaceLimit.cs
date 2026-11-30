using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using Group = RankMonkey.Web.Data.Group;

namespace RankMonkey.Web.Services;

/// <summary>
/// A group can be limited to people who live in a place (a city, state or country), using their home city.
/// The group's admin can always take part. Members who later move away stay members.
/// </summary>
public static class PlaceLimit
{
    public enum Gate { Open, NeedsSignIn, NeedsCity, LivesElsewhere }

    public record Result(Gate Gate, Place? Place, Place? HomeCity)
    {
        public bool IsOpen => Gate == Gate.Open;

        /// <summary>What to tell someone who can't join yet.</summary>
        public string? Message => Gate switch
        {
            Gate.NeedsSignIn => $"This group is for people who live in {Place!.Name}. Sign in and set your home city to join.",
            Gate.NeedsCity => $"This group is for people who live in {Place!.Name}. Set your home city to join.",
            Gate.LivesElsewhere => $"This group is for people who live in {Place!.Name}. Your home city is {HomeCity!.Name}.",
            _ => null,
        };
    }

    /// <summary>The rule itself: whether a home city falls inside the limiting place.</summary>
    public static Gate Decide(IReadOnlyCollection<Place> places, int? limitPlaceId, bool isAdmin, bool signedIn, int? homeCityId)
    {
        if (limitPlaceId is null || isAdmin) return Gate.Open;
        if (!signedIn) return Gate.NeedsSignIn;
        if (homeCityId is null) return Gate.NeedsCity;
        return Places.Chain(places, homeCityId).Any(p => p.Id == limitPlaceId) ? Gate.Open : Gate.LivesElsewhere;
    }

    public static async Task<Result> Check(AppDb db, Visitor visitor, Group group, CancellationToken cancellationToken = default)
    {
        if (group.PlaceId is null || visitor.Owns(group)) return new Result(Gate.Open, null, null);
        var places = await db.Places.ToListAsync(cancellationToken);
        var home = visitor.UserId is { } id
            ? await db.Users.Where(u => u.Id == id).Select(u => u.HomeCityId).FirstOrDefaultAsync(cancellationToken)
            : null;
        var gate = Decide(places, group.PlaceId, false, visitor.IsSignedIn, home);
        return new Result(gate, places.FirstOrDefault(p => p.Id == group.PlaceId), places.FirstOrDefault(p => p.Id == home));
    }
}
