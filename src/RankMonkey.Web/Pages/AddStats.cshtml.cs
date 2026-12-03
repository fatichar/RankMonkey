using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Domain;
using RankMonkey.Web.Services;

namespace RankMonkey.Web.Pages;

/// <summary>Group admins add stats to an existing group.</summary>
public class AddStatsModel(AppDb db, Visitor visitor) : PageModel
{
    [BindProperty] public List<string> Keys { get; set; } = [];
    [BindProperty] public string? CustomName { get; set; }
    [BindProperty] public string? CustomMeasure { get; set; }
    [BindProperty] public string? CustomUnit { get; set; }
    [BindProperty] public Direction CustomDirection { get; set; }

    public Group Group { get; private set; } = null!;
    public string? Error { get; private set; }
    private List<Stat> Active => Group.Stats.Where(s => s.ArchivedAt == null).ToList();

    public StatPickerModel Picker =>
        new(Keys, Active.Where(s => s.LibraryKey != null).Select(s => s.LibraryKey!).ToHashSet(), CustomName, CustomMeasure, CustomUnit, CustomDirection);

    public async Task<IActionResult> OnGet(string slug) => await Load(slug) ?? Page();

    public async Task<IActionResult> OnPost(string slug)
    {
        if (await Load(slug) is { } denied) return denied;

        var active = Active;
        var now = DateTime.UtcNow;
        var (stats, error) = StatPicker.Build(
            Keys, CustomName, CustomMeasure, CustomUnit, CustomDirection,
            active.Where(s => s.LibraryKey != null).Select(s => s.LibraryKey!).ToHashSet(),
            active.Count,
            Group.Stats.Count == 0 ? 0 : Group.Stats.Max(s => s.Position) + 1,
            now);
        if (error is not null)
        {
            Error = error;
            return Page();
        }

        Group.Stats.AddRange(stats);
        db.Events.Add(new Event { Name = "stats_added", GroupId = Group.Id, DeviceId = visitor.DeviceId, At = now });
        await db.SaveChangesAsync();
        return Redirect($"/g/{Group.Slug}");
    }

    private async Task<IActionResult?> Load(string slug)
    {
        var group = await db.Groups.Include(g => g.Stats).FirstOrDefaultAsync(g => g.Slug == slug);
        if (group is null) return NotFound();
        if (!visitor.Owns(group)) return StatusCode(StatusCodes.Status403Forbidden);
        Group = group;
        ViewData["Title"] = $"Add stats · {group.Name}";
        return null;
    }
}
