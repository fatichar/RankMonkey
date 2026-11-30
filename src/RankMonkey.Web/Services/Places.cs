using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;

namespace RankMonkey.Web.Services;

/// <summary>
/// The built-in places (City → State → Country) and the rules around a person's home city.
/// Places come from the worldwide list in <see cref="LocationData"/>. A place gets a row the first time
/// someone picks a city in it, so the table only holds places people actually live in.
/// </summary>
public static class Places
{
    /// <summary>A person can move to a different home city at most once in this long.</summary>
    public static readonly TimeSpan CityChangeInterval = TimeSpan.FromDays(30);

    /// <summary>How long the city prompt stays quiet after "Not now".</summary>
    public static readonly TimeSpan CityPromptQuiet = TimeSpan.FromDays(14);

    /// <summary>Stable keys: "IN", "IN-MH" and "IN-MH/Pune".</summary>
    public static string CountryCode(LocationData.Country c) => c.Code;
    public static string StateCode(LocationData.Country c, LocationData.State s) => $"{c.Code}-{s.Code}";
    public static string CityCode(LocationData.Country c, LocationData.State s, string city) => $"{c.Code}-{s.Code}/{city}";

    /// <summary>
    /// The city row for a checked choice, adding the city, its state and its country if they're new.
    /// Slugs read well ("pune", "maharashtra", "india"); a name already taken elsewhere gets its parent's slug added.
    /// </summary>
    public static Task<Place> Resolve(AppDb db, LocationData.Choice choice, CancellationToken cancellationToken = default) =>
        Resolve(db, new LocationData.Area(choice.Country, choice.State, choice.City), cancellationToken);

    /// <summary>The row for a country, state or city, adding it and the places above it if they're new.</summary>
    public static async Task<Place> Resolve(AppDb db, LocationData.Area area, CancellationToken cancellationToken = default)
    {
        var (country, state, city) = area;
        var codes = new List<string> { CountryCode(country) };
        if (state is not null) codes.Add(StateCode(country, state));
        if (state is not null && city is not null) codes.Add(CityCode(country, state, city));
        var existing = await db.Places.Where(p => codes.Contains(p.Code)).ToDictionaryAsync(p => p.Code, cancellationToken);

        async Task<Place> Ensure(string code, string name, PlaceKind kind, Place? parent)
        {
            if (existing.TryGetValue(code, out var place)) return place;
            place = new Place { Code = code, Name = name, Kind = kind, ParentPlaceId = parent?.Id, Slug = await FreeSlug(db, name, parent, cancellationToken) };
            db.Places.Add(place);
            await db.SaveChangesAsync(cancellationToken);
            return place;
        }

        var c = await Ensure(codes[0], country.Name, PlaceKind.Country, null);
        if (state is null) return c;
        var s = await Ensure(codes[1], state.Name, PlaceKind.State, c);
        if (city is null) return s;
        return await Ensure(codes[2], city, PlaceKind.City, s);
    }

    private static async Task<string> FreeSlug(AppDb db, string name, Place? parent, CancellationToken cancellationToken)
    {
        var slug = Slugify(name);
        if (slug.Length == 0) slug = "place";
        if (!await db.Places.AnyAsync(p => p.Slug == slug, cancellationToken)) return slug;
        if (parent is not null)
        {
            var withParent = $"{slug}-{parent.Slug}";
            if (withParent.Length > 80) withParent = withParent[..80].TrimEnd('-');
            if (!await db.Places.AnyAsync(p => p.Slug == withParent, cancellationToken)) return withParent;
            slug = withParent;
        }
        for (var n = 2; ; n++)
        {
            var numbered = $"{slug}-{n}";
            if (!await db.Places.AnyAsync(p => p.Slug == numbered, cancellationToken)) return numbered;
        }
    }

    /// <summary>"São Paulo" → "sao-paulo". Letters and digits from any script are kept.</summary>
    public static string Slugify(string name)
    {
        var text = name.Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder();
        foreach (var ch in text)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var slug = sb.ToString().Trim('-');
        return slug.Length <= 60 ? slug : slug[..60].TrimEnd('-');
    }

    /// <summary>The city, its state and its country, in that order. Empty for an unknown city.</summary>
    public static List<Place> Chain(IReadOnlyCollection<Place> all, int? cityId)
    {
        var byId = all.ToDictionary(p => p.Id);
        var chain = new List<Place>();
        var cursor = cityId is { } id && byId.TryGetValue(id, out var city) ? city : null;
        while (cursor is not null && chain.Count < 4)
        {
            chain.Add(cursor);
            cursor = cursor.ParentPlaceId is { } p && byId.TryGetValue(p, out var up) ? up : null;
        }
        return chain;
    }

    /// <summary>Ids of the cities inside a place: the place itself for a city, else every city beneath it.</summary>
    public static List<int> CitiesIn(IReadOnlyCollection<Place> all, int placeId)
    {
        var cities = new List<int>();
        var frontier = new HashSet<int> { placeId };
        for (var depth = 0; depth < 4 && frontier.Count > 0; depth++)
        {
            var next = new HashSet<int>();
            foreach (var p in all.Where(p => frontier.Contains(p.Id)))
            {
                if (p.Kind == PlaceKind.City) cities.Add(p.Id);
                else foreach (var child in all.Where(c => c.ParentPlaceId == p.Id)) next.Add(child.Id);
            }
            frontier = next;
        }
        return cities;
    }

    /// <summary>
    /// People follow only the places they live in: their city, its state and its country. Other places
    /// can be browsed but not followed, so nobody looks like a member of a second city.
    /// </summary>
    public static bool CanFollow(IReadOnlyCollection<Place> all, int? homeCityId, int placeId) =>
        Chain(all, homeCityId).Any(p => p.Id == placeId);

    /// <summary>After a move, follows of places outside the new home chain are removed.</summary>
    public static async Task DropFollowsOutsideHome(AppDb db, string userId, int homeCityId, CancellationToken cancellationToken = default)
    {
        var chain = Chain(await db.Places.ToListAsync(cancellationToken), homeCityId).Select(p => p.Id).ToList();
        await db.PlaceFollows.Where(f => f.UserId == userId && !chain.Contains(f.PlaceId)).ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>"Pune, Maharashtra and India".</summary>
    public static string Say(IReadOnlyList<Place> chain) => chain.Count switch
    {
        0 => "",
        1 => chain[0].Name,
        2 => $"{chain[0].Name} and {chain[1].Name}",
        _ => string.Join(", ", chain.Take(chain.Count - 1).Select(p => p.Name)) + " and " + chain[^1].Name,
    };

    public enum CityChange { Allowed, Unchanged, TooSoon }

    /// <summary>
    /// Whether a person may set <paramref name="newCityId"/> as their home city. The first choice is
    /// free; moving to a different city is allowed once every <see cref="CityChangeInterval"/>.
    /// </summary>
    public static CityChange CheckCityChange(int? currentCityId, DateTime? lastChangedAt, int newCityId, DateTime now)
    {
        if (currentCityId == newCityId) return CityChange.Unchanged;
        if (currentCityId is null) return CityChange.Allowed;
        return lastChangedAt is { } last && now - last < CityChangeInterval ? CityChange.TooSoon : CityChange.Allowed;
    }

    public static DateTime NextCityChange(DateTime lastChangedAt) => lastChangedAt + CityChangeInterval;

    public enum HomeChoice { Saved, Unchanged, TooSoon, NotInList }

    /// <summary>Checks a picked country, state and city against the list, then sets it as the user's home city if the limit allows.</summary>
    public static async Task<HomeChoice> ChooseHome(AppDb db, LocationData locations, User user,
        string? countryCode, string? stateCode, string? city, DateTime now, CancellationToken cancellationToken = default)
    {
        if (locations.Check(countryCode, stateCode, city) is not { } choice) return HomeChoice.NotInList;
        var current = user.HomeCityId is { } id ? await db.Places.Where(p => p.Id == id).Select(p => p.Code).FirstOrDefaultAsync(cancellationToken) : null;
        var code = CityCode(choice.Country, choice.State, choice.City);
        if (current == code) return HomeChoice.Unchanged;
        if (CheckCityChange(user.HomeCityId, user.HomeCityChangedAt, -1, now) == CityChange.TooSoon) return HomeChoice.TooSoon;

        var place = await Resolve(db, choice, cancellationToken);
        SetHomeCity(user, place.Id, now);
        await DropFollowsOutsideHome(db, user.Id, place.Id, cancellationToken);
        return HomeChoice.Saved;
    }

    /// <summary>Applies a home city choice to a user when the limit allows it.</summary>
    public static CityChange SetHomeCity(User user, int newCityId, DateTime now)
    {
        var result = CheckCityChange(user.HomeCityId, user.HomeCityChangedAt, newCityId, now);
        if (result != CityChange.Allowed) return result;
        if (user.HomeCityId is not null) user.HomeCityChangedAt = now;
        user.HomeCityId = newCityId;
        user.CityPromptDismissedAt = null;
        return result;
    }
}

/// <summary>A home city as the picker fills it in: country code, state code and city name, read back from the city's code.</summary>
public record HomePick(string CountryCode, string StateCode, string City)
{
    /// <param name="chain">City, state, country, as <see cref="Places.Chain"/> returns them.</param>
    public static HomePick? From(IReadOnlyList<Place> chain)
    {
        if (chain.Count == 0 || chain[0].Kind != PlaceKind.City) return null;
        var code = chain[0].Code;
        var slash = code.IndexOf('/');
        var dash = code.IndexOf('-');
        if (slash < 0 || dash < 0 || dash > slash) return null;
        return new HomePick(code[..dash], code[(dash + 1)..slash], code[(slash + 1)..]);
    }
}

/// <summary>
/// What the location picker shows: the current choice, if any, and whether a choice is required.
/// With <paramref name="AnyLevel"/> the state and city may be left empty, to pick a whole country or state.
/// </summary>
public record HomePicker(HomePick? Current, bool Required, bool AnyLevel = false);
