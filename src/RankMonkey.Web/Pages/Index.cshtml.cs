using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Services;

namespace RankMonkey.Web.Pages;

public class IndexModel(AppDb db, Visitor visitor) : PageModel
{
    public record BoardLink(string Slug, string Name, int Entries, bool IsOwner);

    public List<BoardLink> Boards { get; private set; } = [];

    public async Task OnGet()
    {
        var device = visitor.DeviceId;
        var user = visitor.UserId;

        var rows = await db.Boards
            .Where(b => b.OwnerDeviceId == device
                        || (user != null && b.OwnerUserId == user)
                        || b.Entries.Any(e => e.DeviceId == device || (user != null && e.UserId == user)))
            .OrderByDescending(b => b.CreatedAt)
            .Select(b => new
            {
                b.Slug,
                b.Name,
                Entries = b.Entries.Count,
                IsOwner = b.OwnerDeviceId == device || (user != null && b.OwnerUserId == user),
            })
            .Take(50)
            .ToListAsync();

        Boards = rows.Select(r => new BoardLink(r.Slug, r.Name, r.Entries, r.IsOwner)).ToList();
    }

    public async Task<IActionResult> OnPostSignOut()
    {
        await HttpContext.SignOutAsync();
        return Redirect("/");
    }
}
