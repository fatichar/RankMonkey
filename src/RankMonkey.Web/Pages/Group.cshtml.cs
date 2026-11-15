using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Domain;
using RankMonkey.Web.Services;

namespace RankMonkey.Web.Pages;

/// <summary>A group's home: every stat with where you stand, plus invite and admin tools.</summary>
public class GroupModel(AppDb db, Visitor visitor) : PageModel
{
    public record Tile(Stat Stat, int Answered, Standing? Mine, double BeatenShare, bool IsNew);

    [BindProperty(SupportsGet = true)] public string? Via { get; set; }

    public Group Group { get; private set; } = null!;
    public List<Member> Members { get; private set; } = [];
    public Member? Me { get; private set; }
    public bool IsAdmin { get; private set; }
    public List<(string Category, List<Tile> Tiles)> Sections { get; private set; } = [];
    public int ActiveStats { get; private set; }
    public int NewMembersThisWeek { get; private set; }
    public int AnswersThisWeek { get; private set; }
    public string InviteUrl { get; private set; } = "";
    public string InviteText { get; private set; } = "";

    public async Task<IActionResult> OnGet(string slug)
    {
        if (!await Load(slug)) return NotFound();
        if (Via is { } via && (via.Length > 12 || !via.All(char.IsAsciiLetterOrDigit))) Via = null;

        if (!visitor.LooksLikeBot)
        {
            db.Events.Add(new Event { Name = "open", GroupId = Group.Id, DeviceId = visitor.DeviceId, Via = Via, At = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }

        var stats = Group.Stats.Where(s => s.ArchivedAt == null).ToList();
        ActiveStats = stats.Count;
        var statIds = stats.Select(s => s.Id).ToList();
        var answers = await db.Answers.Where(a => statIds.Contains(a.StatId)).ToListAsync();
        var nicknames = Members.ToDictionary(m => m.Id, m => m.Nickname);
        var answeredByMe = Me is null ? [] : answers.Where(a => a.MemberId == Me.Id).Select(a => a.StatId).ToHashSet();

        var weekAgo = DateTime.UtcNow.AddDays(-7);
        NewMembersThisWeek = Members.Count(m => m.JoinedAt >= weekAgo);
        AnswersThisWeek = answers.Count(a => a.UpdatedAt >= weekAgo);

        foreach (var cat in Standings.ByCategory(stats))
        {
            var tiles = cat.Select(s =>
            {
                var result = Standings.For(s, answers, nicknames, Me?.Id);
                var addedLater = s.CreatedAt > Group.CreatedAt.AddHours(1) && s.CreatedAt >= DateTime.UtcNow.AddDays(-14);
                return new Tile(s, result.Answered, result.Mine, result.BeatenShare, addedLater && !answeredByMe.Contains(s.Id));
            }).ToList();
            Sections.Add((cat.Key, tiles));
        }

        InviteUrl = $"{Request.Scheme}://{Request.Host}/g/{Group.Slug}" + (Me is null ? "" : $"?via={Me.ShareCode}");
        InviteText = $"Join {Group.Name} on RankMonkey. {ActiveStats} stat{(ActiveStats == 1 ? "" : "s")} so far. See where you stand.";
        return Page();
    }

    public async Task<IActionResult> OnPostLeave(string slug)
    {
        if (!await Load(slug)) return NotFound();
        if (Me is not null) await RemoveMember(Me);
        return Redirect("/");
    }

    public async Task<IActionResult> OnPostRemoveMember(string slug, int memberId)
    {
        if (!await Load(slug)) return NotFound();
        if (!IsAdmin) return StatusCode(StatusCodes.Status403Forbidden);
        var member = Members.FirstOrDefault(m => m.Id == memberId);
        if (member is not null) await RemoveMember(member);
        return Redirect($"/g/{Group.Slug}#members");
    }

    public async Task<IActionResult> OnPostArchive(string slug, int statId)
    {
        if (!await Load(slug)) return NotFound();
        if (!IsAdmin) return StatusCode(StatusCodes.Status403Forbidden);
        var stat = Group.Stats.FirstOrDefault(s => s.Id == statId);
        if (stat is not null)
        {
            stat.ArchivedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        return Redirect($"/g/{Group.Slug}");
    }

    public async Task<IActionResult> OnPostDelete(string slug)
    {
        if (!await Load(slug)) return NotFound();
        if (!IsAdmin) return StatusCode(StatusCodes.Status403Forbidden);
        var memberIds = Members.Select(m => m.Id).ToList();
        await db.ValueHistory.Where(h => memberIds.Contains(h.MemberId)).ExecuteDeleteAsync();
        db.Groups.Remove(Group);
        await db.SaveChangesAsync();
        return Redirect("/");
    }

    private async Task RemoveMember(Member member)
    {
        await db.ValueHistory.Where(h => h.MemberId == member.Id).ExecuteDeleteAsync();
        db.Members.Remove(member);
        await db.SaveChangesAsync();
    }

    private async Task<bool> Load(string slug)
    {
        var group = await db.Groups.Include(g => g.Stats).FirstOrDefaultAsync(g => g.Slug == slug);
        if (group is null) return false;
        Group = group;
        IsAdmin = visitor.Owns(group);
        Members = await db.Members.Where(m => m.GroupId == group.Id).OrderBy(m => m.Nickname).ToListAsync();
        Me = visitor.FindMember(Members);

        ViewData["Title"] = group.Name;
        ViewData["OgTitle"] = $"{group.Name} on RankMonkey";
        ViewData["OgDescription"] = $"{Members.Count} in so far. See where you stand. Takes 30 seconds, no account needed.";
        return true;
    }
}
