using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Domain;
using RankMonkey.Web.Services;

namespace RankMonkey.Web.Pages;

/// <summary>
/// A built-in place (city, state or country) and its rankings. Place rankings need sign-in and a home city:
/// they count the signed-in people whose home city is inside the place.
/// </summary>
public class PlaceModel(AppDb db, Visitor visitor) : PageModel
{
    public record StatRow(MetricDef Def, int Answered, double? Mine);

    public Place Place { get; private set; } = null!;
    public Place? Parent { get; private set; }
    public List<Place> Inside { get; private set; } = [];
    public bool SignedIn => visitor.IsSignedIn;
    public bool NeedsCity { get; private set; }
    public bool Following { get; private set; }
    /// <summary>Whether this place is the viewer's city, state or country, the only places they can follow.</summary>
    public bool CanFollow { get; private set; }
    /// <summary>The viewer's own city, state and country, for the note on places they can't follow.</summary>
    public List<Place> HomeChain { get; private set; } = [];
    public User? Account { get; private set; }
    public List<(string Category, List<StatRow> Rows)> Sections { get; private set; } = [];

    public async Task<IActionResult> OnGet(string slug)
    {
        var place = await db.Places.FirstOrDefaultAsync(p => p.Slug == slug);
        if (place is null) return NotFound();
        Place = place;
        ViewData["Title"] = place.Name;
        ViewData["OgTitle"] = $"{place.Name} rankings on RankMonkey";

        var places = await db.Places.ToListAsync();
        Parent = places.FirstOrDefault(p => p.Id == place.ParentPlaceId);
        Inside = places.Where(p => p.ParentPlaceId == place.Id).OrderBy(p => p.Name).ToList();
        if (visitor.UserId is not { } userId) return Page();

        Account = await db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (Account?.HomeCityId is null)
        {
            NeedsCity = true;
            return Page();
        }

        Following = await db.PlaceFollows.AnyAsync(f => f.UserId == userId && f.PlaceId == place.Id);
        CanFollow = Places.CanFollow(places, Account.HomeCityId, place.Id);
        HomeChain = Places.Chain(places, Account.HomeCityId);
        var cityIds = Places.CitiesIn(places, place.Id);
        var counts = await Boards.PlaceCounts(db, cityIds);
        var mine = await db.PersonValues.Where(v => v.UserId == userId).ToDictionaryAsync(v => v.LibraryKey, v => v.Value);

        foreach (var cat in MetricLibrary.Suggestions.Where(m => PersonValues.IsShareable(m.Key)).GroupBy(m => m.Category))
            Sections.Add((cat.Key, cat.Select(m => new StatRow(m, counts.GetValueOrDefault(m.Key), mine.TryGetValue(m.Key, out var v) ? v : null)).ToList()));
        return Page();
    }
}
