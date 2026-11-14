using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;

namespace RankMonkey.Web.Pages;

/// <summary>The validation numbers per board. Open with /stats?key=… where the key is the Admin:Key setting.</summary>
public class StatsModel(AppDb db, IConfiguration config) : PageModel
{
    public record BoardStats(string Slug, string Name, int Opens, int Entries, int SignedIn, int Sharers, int ViaParticipants, int Returned);

    public List<BoardStats> Rows { get; private set; } = [];

    public async Task<IActionResult> OnGet(string? key)
    {
        var expected = config["Admin:Key"];
        if (string.IsNullOrEmpty(expected) || key is null ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(expected)))
            return NotFound();

        var boards = await db.Boards.Include(b => b.Entries).OrderByDescending(b => b.CreatedAt).ToListAsync();
        var events = await db.Events.Where(e => e.BoardId != null).ToListAsync();
        var byBoard = events.ToLookup(e => e.BoardId!.Value);

        foreach (var b in boards)
        {
            var ev = byBoard[b.Id].ToList();
            var opens = ev.Where(e => e.Name == "open").ToList();
            var creatorCodes = b.Entries.Where(e => e.DeviceId == b.OwnerDeviceId).Select(e => e.ShareCode).ToHashSet();

            // Returned: a participant who opened the board again a day or more after joining.
            var returned = b.Entries.Count(entry => opens.Any(o => o.DeviceId == entry.DeviceId && o.At >= entry.CreatedAt.AddDays(1)));

            Rows.Add(new BoardStats(
                b.Slug,
                b.Name,
                Opens: opens.Select(e => e.DeviceId).Distinct().Count(),
                Entries: b.Entries.Count,
                SignedIn: b.Entries.Count(e => e.UserId != null),
                Sharers: ev.Where(e => e.Name.StartsWith("share_")).Select(e => e.DeviceId).Distinct().Count(),
                ViaParticipants: b.Entries.Count(e => e.Via != null && !creatorCodes.Contains(e.Via)),
                Returned: returned));
        }
        return Page();
    }
}
