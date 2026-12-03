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
    public PhotoRef? Photo { get; private set; }
    public AvatarView AvatarHeader => new(Name ?? "?", Photo, 96);
    public AvatarView AvatarLarge => new(Name ?? "?", Photo, 96, "photo-preview-large");
    public AvatarView AvatarSmall => new(Name ?? "?", Photo, 40, "photo-preview-small");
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

    /// <summary>Saves the photo the browser sent. The browser shrinks it first; this only checks size and that it really is an image.</summary>
    public async Task<IActionResult> OnPostPhoto(IFormFile? photo)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == visitor.UserId);
        if (user is null) return RedirectToPage();
        if (photo is null || photo.Length == 0)
        {
            Note = "Choose a photo first.";
            return RedirectToPage();
        }
        if (photo.Length > Photos.MaxBytes)
        {
            Note = "That photo is too big. Choose one under 2 MB.";
            return RedirectToPage();
        }

        var data = new byte[photo.Length];
        await using (var stream = photo.OpenReadStream()) await stream.ReadExactlyAsync(data);
        if (Photos.DetectType(data) is not { } type)
        {
            Note = "Choose a JPG, PNG or WebP photo.";
            return RedirectToPage();
        }

        await Photos.Save(db, user, data, type, DateTime.UtcNow);
        await db.SaveChangesAsync();
        Note = "Photo saved. Tap the part of it you want in the middle of the circle, then save.";
        return RedirectToPage();
    }

    /// <summary>Saves which part of the photo stays in the middle of the circle.</summary>
    public async Task<IActionResult> OnPostPhotoFocus(int x, int y)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == visitor.UserId);
        if (user?.PhotoKey is null) return RedirectToPage();
        user.PhotoX = Photos.Clamp(x);
        user.PhotoY = Photos.Clamp(y);
        await db.SaveChangesAsync();
        Note = "Photo position saved.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostRemovePhoto()
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == visitor.UserId);
        if (user is null) return RedirectToPage();
        await Photos.Remove(db, user);
        await db.SaveChangesAsync();
        Note = "Photo removed.";
        return RedirectToPage();
    }

    private async Task Load()
    {
        ViewData["Title"] = "Profile";
        Account = await db.Users.FirstOrDefaultAsync(u => u.Id == visitor.UserId);
        Photo = PhotoRef.Of(Account);
        var places = await db.Places.ToListAsync();
        var chain = Places.Chain(places, Account?.HomeCityId);
        HomeCity = chain.FirstOrDefault()?.Name;
        Home = HomePick.From(chain);
        if (Account?.HomeCityChangedAt is { } changed && DateTime.UtcNow - changed < Places.CityChangeInterval)
            NextCityChange = Places.NextCityChange(changed);
    }
}
