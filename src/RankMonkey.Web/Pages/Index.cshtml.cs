using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Services;

namespace RankMonkey.Web.Pages;

public class IndexModel(AppDb db, Visitor visitor, IWebHostEnvironment env, Discovery discovery) : PageModel
{
    public record GroupLink(string Slug, string Name, int Members, int Stats, bool IsOwner);

    public record PlaceLink(string Slug, string Name, string Kind);

    /// <summary>Only groups this person follows (or started). Groups they are merely counted in never appear here.</summary>
    public List<GroupLink> Groups { get; private set; } = [];
    public List<PlaceLink> FollowedPlaces { get; private set; } = [];
    /// <summary>The signed-in person's city, state and country, linking to their place rankings.</summary>
    public List<PlaceLink> HomePlaces { get; private set; } = [];
    public List<Invites.Card> Invitations { get; private set; } = [];

    /// <summary>Development only: how many groups exist that this browser isn't part of.</summary>
    public int SampleGroups { get; private set; }

    /// <summary>Groups to join: suggestions for members, popular ones for everyone else.</summary>
    public List<Discovery.Card> ToJoin { get; private set; } = [];
    public bool ToJoinAreSuggestions { get; private set; }

    public async Task OnGet()
    {
        var device = visitor.DeviceId;
        var user = visitor.UserId;

        Groups = await db.Groups
            .Where(g => g.OwnerDeviceId == device
                        || (user != null && g.OwnerUserId == user)
                        || g.Members.Any(m => m.DeviceId == device || (user != null && m.UserId == user)))
            .OrderByDescending(g => g.CreatedAt)
            .Select(g => new GroupLink(
                g.Slug,
                g.Name,
                g.Members.Count,
                g.Stats.Count(s => s.ArchivedAt == null),
                g.OwnerDeviceId == device || (user != null && g.OwnerUserId == user)))
            .Take(50)
            .ToListAsync();

        if (user is not null)
        {
            var places = await db.Places.ToListAsync();
            var followed = await db.PlaceFollows.Where(f => f.UserId == user).Select(f => f.PlaceId).ToListAsync();
            FollowedPlaces = places.Where(p => followed.Contains(p.Id)).OrderBy(p => p.Kind).ThenBy(p => p.Name)
                .Select(p => new PlaceLink(p.Slug, p.Name, p.Kind.ToString())).ToList();
            var home = await db.Users.Where(u => u.Id == user).Select(u => u.HomeCityId).FirstOrDefaultAsync();
            HomePlaces = Places.Chain(places, home).Select(p => new PlaceLink(p.Slug, p.Name, p.Kind.ToString())).ToList();
            Invitations = await Invites.CardsFor(db, user);
        }

        if (env.IsDevelopment() && Groups.Count == 0)
            SampleGroups = await db.Groups.CountAsync();

        ToJoin = await discovery.Suggested(4);
        ToJoinAreSuggestions = ToJoin.Count > 0;
        if (ToJoin.Count == 0) ToJoin = await discovery.Popular(4);
    }

    public async Task<IActionResult> OnPostSignOut()
    {
        await HttpContext.SignOutAsync();
        return Redirect("/");
    }
}
