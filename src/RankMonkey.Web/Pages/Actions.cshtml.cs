using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Services;

namespace RankMonkey.Web.Pages;

/// <summary>
/// Post-only actions that don't belong to one page: follow a group or place, answer an invitation,
/// send an invitation from an anonymous row, dismiss a suggestion, and home-city settings.
/// </summary>
public class ActionsModel(AppDb db, Visitor visitor, IDataProtectionProvider protection) : PageModel
{
    public IActionResult OnGet() => NotFound();

    private IActionResult Back(string? returnUrl, string? note = null) =>
        Redirect(SignInCompletion.SafeReturnUrl(returnUrl));

    private async Task<User?> CurrentUser() =>
        visitor.UserId is { } id ? await db.Users.FirstOrDefaultAsync(u => u.Id == id) : null;

    public async Task<IActionResult> OnPostFollowGroup(string slug, string? returnUrl, string? via)
    {
        var group = await db.Groups.FirstOrDefaultAsync(g => g.Slug == slug);
        if (group is null) return NotFound();
        if (await Following.FollowGroup(db, visitor, group, via) == FollowResult.OutsidePlace)
            return Redirect($"/g/{group.Slug}/join");
        return Back(returnUrl);
    }

    public async Task<IActionResult> OnPostFollowPlace(string slug, string? returnUrl)
    {
        if (await CurrentUser() is not { } user) return Back(returnUrl);
        var userId = user.Id;
        var place = await db.Places.FirstOrDefaultAsync(p => p.Slug == slug);
        if (place is null) return NotFound();
        if (!Places.CanFollow(await db.Places.ToListAsync(), user.HomeCityId, place.Id)) return Back(returnUrl);
        if (!await db.PlaceFollows.AnyAsync(f => f.UserId == userId && f.PlaceId == place.Id))
        {
            db.PlaceFollows.Add(new PlaceFollow { UserId = userId, PlaceId = place.Id, CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        return Back(returnUrl);
    }

    public async Task<IActionResult> OnPostUnfollowPlace(string slug, string? returnUrl)
    {
        if (visitor.UserId is not { } userId) return Back(returnUrl);
        await db.PlaceFollows.Where(f => f.UserId == userId && db.Places.Any(p => p.Id == f.PlaceId && p.Slug == slug)).ExecuteDeleteAsync();
        return Back(returnUrl);
    }

    /// <summary>"Not now" on a follow suggestion: never suggest that target again.</summary>
    public async Task<IActionResult> OnPostDismiss(string target, string? returnUrl)
    {
        if (visitor.UserId is not { } userId || target.Length > 20 || !(target.StartsWith("g:") || target.StartsWith("p:")))
            return Back(returnUrl);
        if (!await db.NudgeDismissals.AnyAsync(d => d.UserId == userId && d.Target == target))
        {
            db.NudgeDismissals.Add(new NudgeDismissal { UserId = userId, Target = target, At = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        return Back(returnUrl);
    }

    public async Task<IActionResult> OnPostAcceptInvite(int id, string? returnUrl)
    {
        if (visitor.UserId is not { } userId) return Back(returnUrl);
        var invite = await db.Invitations.FirstOrDefaultAsync(i => i.Id == id && i.ToUserId == userId && i.Status == InvitationStatus.Pending);
        if (invite is null) return Back(returnUrl);
        var group = await db.Groups.FirstOrDefaultAsync(g => g.Id == invite.GroupId);
        if (group is null) return Back(returnUrl);

        // The follow is credited to the sender like a ?via= share link.
        var result = await Following.FollowGroup(db, visitor, group, invite.FromShareCode);
        if (result == FollowResult.Failed) return Back(returnUrl);
        if (result == FollowResult.OutsidePlace) return Redirect($"/g/{group.Slug}/join");

        invite.Status = InvitationStatus.Accepted;
        invite.RespondedAt = DateTime.UtcNow;
        db.Events.Add(new Event { Name = "invite_accepted", GroupId = group.Id, DeviceId = visitor.DeviceId, Via = invite.FromShareCode, At = DateTime.UtcNow });
        await db.SaveChangesAsync();
        return Back(returnUrl);
    }

    public async Task<IActionResult> OnPostDeclineInvite(int id, string? returnUrl)
    {
        if (visitor.UserId is not { } userId) return Back(returnUrl);
        var invite = await db.Invitations.FirstOrDefaultAsync(i => i.Id == id && i.ToUserId == userId && i.Status == InvitationStatus.Pending);
        if (invite is null) return Back(returnUrl);
        invite.Status = InvitationStatus.Declined;
        invite.RespondedAt = DateTime.UtcNow;
        db.Events.Add(new Event { Name = "invite_declined", GroupId = invite.GroupId, DeviceId = visitor.DeviceId, At = DateTime.UtcNow });
        await db.SaveChangesAsync();
        return Back(returnUrl);
    }

    /// <summary>An Invite button on an anonymous row. The token names the person; the sender never sees who it is.</summary>
    public async Task<IActionResult> OnPostInvite(string slug, string token, string? returnUrl)
    {
        var group = await db.Groups.Include(g => g.Stats).FirstOrDefaultAsync(g => g.Slug == slug);
        if (group is null) return NotFound();

        string[] parts;
        try
        {
            var protector = protection.CreateProtector(StatModel.InvitePurpose).ToTimeLimitedDataProtector();
            parts = protector.Unprotect(token).Split('|', 3);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return BadRequest();
        }
        if (parts.Length != 3 || !int.TryParse(parts[0], out var groupId) || groupId != group.Id || !int.TryParse(parts[1], out var statId))
            return BadRequest();
        var targetUserId = parts[2];

        var members = await db.Members.Where(m => m.GroupId == group.Id).ToListAsync();
        var sender = visitor.FindMember(members);
        var stat = group.Stats.FirstOrDefault(s => s.Id == statId && s.ArchivedAt == null);
        if (sender is null || stat is null) return Back(returnUrl);

        // The person must really be counted on this board without following the group.
        var scope = BoardScope.ForGroup(stat, group.Id, PersonValues.IsShareable(stat) ? await Boards.SubtreeIds(db, group.Id) : [group.Id]);
        if (members.Any(m => m.UserId == targetUserId) ||
            await Boards.FindMine(db, scope, new BoardViewer(targetUserId, null)) is null)
            return Back(returnUrl);

        var result = await Invites.Send(db, group, sender, visitor, targetUserId, stat.Id, DateTime.UtcNow);
        if (result == InviteResult.LimitReached)
            TempData["InviteNote"] = $"You've sent your {Invites.MaxPerDay} invitations for today. Try again tomorrow.";
        return Back(returnUrl);
    }

    public async Task<IActionResult> OnPostSetCity(string? countryCode, string? stateCode, string? city, string? returnUrl, [FromServices] LocationData locations)
    {
        var user = await CurrentUser();
        if (user is null) return Back(returnUrl);

        switch (await Places.ChooseHome(db, locations, user, countryCode, stateCode, city, DateTime.UtcNow))
        {
            case Places.HomeChoice.Saved:
                await db.SaveChangesAsync();
                break;
            case Places.HomeChoice.TooSoon:
                TempData["CityNote"] = $"You can change your city again on {Places.NextCityChange(user.HomeCityChangedAt!.Value):d MMMM yyyy}.";
                break;
            case Places.HomeChoice.NotInList:
                TempData["CityNote"] = "Pick your country, state and city from the lists.";
                break;
        }
        return Back(returnUrl);
    }

    public async Task<IActionResult> OnPostSkipCity(string? returnUrl)
    {
        var user = await CurrentUser();
        if (user is not null)
        {
            user.CityPromptDismissedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        return Back(returnUrl);
    }

    public async Task<IActionResult> OnPostCountInPlaces(bool on, string? returnUrl)
    {
        var user = await CurrentUser();
        if (user is not null)
        {
            user.CountInPlaceRankings = on;
            await db.SaveChangesAsync();
        }
        return Back(returnUrl);
    }
}
