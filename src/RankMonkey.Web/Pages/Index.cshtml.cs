using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Services;

namespace RankMonkey.Web.Pages;

public class IndexModel(AppDb db, Visitor visitor) : PageModel
{
    public record GroupLink(string Slug, string Name, int Members, int Stats, bool IsOwner);

    public List<GroupLink> Groups { get; private set; } = [];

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
    }

    public async Task<IActionResult> OnPostSignOut()
    {
        await HttpContext.SignOutAsync();
        return Redirect("/");
    }
}
