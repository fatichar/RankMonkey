using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Services;

namespace RankMonkey.Web.Pages;

[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class ProfileModel(AppDb db, Visitor visitor, LocationData locations) : PageModel
{
    public string? Name => User.FindFirstValue(ClaimTypes.Name);
    public string? Email => User.FindFirstValue(ClaimTypes.Email);

    public User? Account { get; private set; }
    public string? HomeCity { get; private set; }
    public DateTime? NextCityChange { get; private set; }
    /// <summary>The current home city as the picker needs it: country code, state code and city name.</summary>
    public HomePick? Home { get; private set; }
    public bool Saved { get; private set; }
    [TempData] public string? Note { get; set; }

    public async Task OnGet() => await Load();

    public async Task<IActionResult> OnPostSettings(string? countryCode, string? stateCode, string? city, bool showName, bool invitesOff, bool countInPlaces)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == visitor.UserId);
        if (user is null) return RedirectToPage();

        user.ShowNameOnPlaceBoards = showName;
        user.InvitesOff = invitesOff;
        user.CountInPlaceRankings = countInPlaces;

        if (!string.IsNullOrWhiteSpace(city))
        {
            var choice = await Places.ChooseHome(db, locations, user, countryCode, stateCode, city, DateTime.UtcNow);
            if (choice == Places.HomeChoice.TooSoon)
                Note = $"Your other settings are saved. You can change your city again on {Places.NextCityChange(user.HomeCityChangedAt!.Value):d MMMM yyyy}.";
            else if (choice == Places.HomeChoice.NotInList)
                Note = "Your other settings are saved. Pick your country, state and city from the lists.";
        }
        await db.SaveChangesAsync();
        Note ??= "Saved.";
        return RedirectToPage();
    }

    private async Task Load()
    {
        ViewData["Title"] = "Profile";
        Account = await db.Users.FirstOrDefaultAsync(u => u.Id == visitor.UserId);
        var places = await db.Places.ToListAsync();
        var chain = Places.Chain(places, Account?.HomeCityId);
        HomeCity = chain.FirstOrDefault()?.Name;
        Home = HomePick.From(chain);
        if (Account?.HomeCityChangedAt is { } changed && DateTime.UtcNow - changed < Places.CityChangeInterval)
            NextCityChange = Places.NextCityChange(changed);
    }
}
