using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Domain;
using RankMonkey.Web.Services;

namespace RankMonkey.Web.Pages;

public class NewModel(AppDb db, Visitor visitor, LocationData locations) : PageModel
{
    /// <summary>Slug of a group to copy the library stats from.</summary>
    [BindProperty(SupportsGet = true)] public string? From { get; set; }
    [BindProperty] public string? Name { get; set; }
    [BindProperty] public List<string> Keys { get; set; } = [];
    [BindProperty] public string? CustomName { get; set; }
    [BindProperty] public string? CustomMeasure { get; set; }
    [BindProperty] public string? CustomUnit { get; set; }
    [BindProperty] public Direction CustomDirection { get; set; }
    /// <summary>List the new group on the Discover page.</summary>
    [BindProperty] public bool Listed { get; set; }
    [BindProperty] public bool RequiresJoinApproval { get; set; }
    /// <summary>Only people whose home city is inside the picked place can join.</summary>
    [BindProperty] public bool LimitToPlace { get; set; }

    /// <summary>The place picker's starting point: what was posted, else the creator's home city.</summary>
    public HomePick? PlacePick { get; private set; }

    public string? SourceName { get; private set; }
    public string? Error { get; private set; }

    public StatPickerModel Picker => new(Keys, [], CustomName, CustomMeasure, CustomUnit, CustomDirection);

    public async Task OnGet()
    {
        PlacePick = await CreatorHome();
        if (string.IsNullOrEmpty(From)) return;
        var source = await db.Groups.Include(g => g.Stats).FirstOrDefaultAsync(g => g.Slug == From);
        if (source is null) return;
        SourceName = source.Name;
        Keys = source.Stats.Where(s => s.ArchivedAt == null && s.LibraryKey != null).Select(s => s.LibraryKey!).ToList();
    }

    public async Task<IActionResult> OnPost(string? countryCode, string? stateCode, string? city)
    {
        PlacePick = countryCode is { Length: 2 } ? new HomePick(countryCode, stateCode ?? "", city ?? "") : await CreatorHome();
        var name = (Name ?? "").Trim();
        if (name.Length is < 3 or > 60)
        {
            Error = "Give your group a name of 3 to 60 characters.";
            return Page();
        }

        LocationData.Area? area = null;
        if (LimitToPlace && (area = locations.CheckArea(countryCode, stateCode, city)) is null)
        {
            Error = "Pick the country, and optionally the state and city, from the lists.";
            return Page();
        }

        var now = DateTime.UtcNow;
        var (stats, error) = StatPicker.Build(Keys, CustomName, CustomMeasure, CustomUnit, CustomDirection, [], 0, 0, now);
        if (error is not null)
        {
            Error = error;
            return Page();
        }

        var place = area is null ? null : await Places.Resolve(db, area);
        var group = new Group
        {
            PlaceId = place?.Id,
            Slug = Visitor.NewCode(8),
            Name = name,
            OwnerDeviceId = visitor.DeviceId,
            OwnerUserId = visitor.UserId,
            CreatedAt = now,
            IsPublic = Listed,
            RequiresJoinApproval = RequiresJoinApproval,
            Stats = stats,
        };
        db.Groups.Add(group);
        await db.SaveChangesAsync();

        db.Events.Add(new Event { Name = "group_created", GroupId = group.Id, DeviceId = visitor.DeviceId, At = now });
        await db.SaveChangesAsync();

        // The creator answers first, so nobody who follows the link lands on an empty ranking.
        var first = Standings.ByCategory(stats).First().First();
        return Redirect($"/g/{group.Slug}/s/{first.Id}?first=true");
    }

    private async Task<HomePick?> CreatorHome()
    {
        if (visitor.UserId is not { } id) return null;
        var home = await db.Users.Where(u => u.Id == id).Select(u => u.HomeCityId).FirstOrDefaultAsync();
        return home is null ? null : HomePick.From(Places.Chain(await db.Places.ToListAsync(), home));
    }
}
