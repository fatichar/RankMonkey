using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;

namespace RankMonkey.Web.Pages;

/// <summary>The validation numbers per group. Open with /stats?key=… where the key is the Admin:Key setting.</summary>
public class StatsModel(AppDb db, IConfiguration config) : PageModel
{
    public record GroupStats(string Slug, string Name, int Opens, int Members, int Answers, int SignedIn, int Sharers, int ViaParticipants, int Returned);

    public List<GroupStats> Rows { get; private set; } = [];

    public async Task<IActionResult> OnGet(string? key)
    {
        var expected = config["Admin:Key"];
        if (string.IsNullOrEmpty(expected) || key is null ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(expected)))
            return NotFound();

        var groups = await db.Groups.Include(g => g.Members).ThenInclude(m => m.Answers).OrderByDescending(g => g.CreatedAt).ToListAsync();
        var byGroup = (await db.Events.Where(e => e.GroupId != null).ToListAsync()).ToLookup(e => e.GroupId!.Value);

        foreach (var g in groups)
        {
            var ev = byGroup[g.Id].ToList();
            var opens = ev.Where(e => e.Name == "open").ToList();
            var creatorCodes = g.Members.Where(m => m.DeviceId == g.OwnerDeviceId).Select(m => m.ShareCode).ToHashSet();

            Rows.Add(new GroupStats(
                g.Slug,
                g.Name,
                Opens: opens.Select(e => e.DeviceId).Distinct().Count(),
                Members: g.Members.Count,
                Answers: g.Members.Sum(m => m.Answers.Count),
                SignedIn: g.Members.Count(m => m.UserId != null),
                Sharers: ev.Where(e => e.Name.StartsWith("share_")).Select(e => e.DeviceId).Distinct().Count(),
                ViaParticipants: g.Members.Count(m => m.Via != null && !creatorCodes.Contains(m.Via)),
                // Returned: a member who opened the group again a day or more after joining.
                Returned: g.Members.Count(m => opens.Any(o => o.DeviceId == m.DeviceId && o.At >= m.JoinedAt.AddDays(1)))));
        }
        return Page();
    }
}
