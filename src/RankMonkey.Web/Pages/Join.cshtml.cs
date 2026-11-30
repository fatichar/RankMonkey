using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Domain;
using RankMonkey.Web.Services;

namespace RankMonkey.Web.Pages;

/// <summary>
/// Join a group without answering a stat first, typically a bigger group suggested from a
/// smaller one. Answers the person gave elsewhere can come along, but only the ones they tick.
/// </summary>
public class JoinModel(AppDb db, Visitor visitor) : PageModel
{
    public record Reusable(Stat Stat, double Value, string Display, string FromGroup);

    /// <summary>Slug of the smaller group the person came from, for the page's wording.</summary>
    [BindProperty(SupportsGet = true)] public string? From { get; set; }
    [BindProperty(SupportsGet = true)] public string? Via { get; set; }

    public Group Group { get; private set; } = null!;
    public string? FromName { get; private set; }
    public int MemberCount { get; private set; }
    public List<Reusable> Offers { get; private set; } = [];
    public string Nickname { get; private set; } = "";
    public string? Error { get; private set; }
    public bool IsPending { get; private set; }
    public bool SignedIn => visitor.IsSignedIn;
    public bool RequiresApproval => Group.RequiresJoinApproval && !visitor.Owns(Group);
    /// <summary>Whether this group's place limit lets this visitor join.</summary>
    public PlaceLimit.Result Limit { get; private set; } = new(PlaceLimit.Gate.Open, null, null);

    public async Task<IActionResult> OnGet(string slug)
    {
        if (await Load(slug) is { } done) return done;
        if (!IsPending) Nickname = await LastNickname() ?? Trim(visitor.DisplayName);
        return Page();
    }

    public async Task<IActionResult> OnPost(string slug, List<int>? bring, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await Load(slug) is { } done) return done;
        if (IsPending || Error is not null || !Limit.IsOpen) return Page();

        Nickname = Request.Form["nickname"].ToString().Trim();
        if (Nickname.Length is < 1 or > 24)
        {
            Error = "Add your name, up to 24 characters.";
            return Page();
        }

        var now = DateTime.UtcNow;
        if (Via is { } via && (via.Length > 12 || !via.All(char.IsAsciiLetterOrDigit))) Via = null;
        if (RequiresApproval)
        {
            if (await db.JoinRequests.AnyAsync(r => r.GroupId == Group.Id && r.DeviceId == visitor.DeviceId, cancellationToken))
            {
                Error = "This browser already has a request from another account. Use that account to check its status.";
                return Page();
            }

            db.JoinRequests.Add(new JoinRequest
            {
                GroupId = Group.Id,
                DeviceId = visitor.DeviceId,
                UserId = visitor.UserId,
                Nickname = Nickname,
                Via = Via,
                RequestedAt = now,
            });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return RedirectToPage("/Join", new { slug = Group.Slug, From, Via });
        }

        var member = new Member
        {
            GroupId = Group.Id,
            DeviceId = visitor.DeviceId,
            UserId = visitor.UserId,
            Nickname = Nickname,
            ShareCode = Visitor.NewCode(6),
            Via = Via,
            JoinedAt = now,
        };

        // Only answers we offered, and only the ones ticked. Values come from the server, not the form.
        var chosen = Offers.Where(o => bring?.Contains(o.Stat.Id) == true).ToList();
        foreach (var o in chosen)
            member.Answers.Add(new Answer { StatId = o.Stat.Id, Value = o.Value, CreatedAt = now, UpdatedAt = now });

        db.Members.Add(member);
        await db.SaveChangesAsync(cancellationToken);

        db.ValueHistory.AddRange(chosen.Select(o => new ValueHistory { MemberId = member.Id, StatId = o.Stat.Id, Value = o.Value, At = now }));
        db.Events.Add(new Event { Name = "join", GroupId = Group.Id, DeviceId = visitor.DeviceId, Via = Via, At = now });
        db.Events.AddRange(chosen.Select(o => new Event { Name = "answer_reused", GroupId = Group.Id, StatId = o.Stat.Id, DeviceId = visitor.DeviceId, At = now }));
        await JoinRequests.ForVisitor(db, Group.Id, visitor).ExecuteDeleteAsync(cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Redirect($"/g/{Group.Slug}");
    }

    /// <returns>A redirect when there's nothing to do here, else null.</returns>
    private async Task<IActionResult?> Load(string slug)
    {
        var group = await db.Groups.Include(g => g.Stats).FirstOrDefaultAsync(g => g.Slug == slug);
        if (group is null) return NotFound();
        Group = group;

        var members = await db.Members.Where(m => m.GroupId == group.Id).ToListAsync();
        if (visitor.FindMember(members) is not null) return Redirect($"/g/{group.Slug}");
        MemberCount = members.Count;

        ViewData["Title"] = $"Join {group.Name}";
        if (From is not null)
            FromName = await db.Groups.Where(g => g.Slug == From).Select(g => g.Name).FirstOrDefaultAsync();

        if (members.Any(m => m.DeviceId == visitor.DeviceId))
            Error = "This browser is already used by another member. Sign in to that account or use another browser.";

        Limit = await PlaceLimit.Check(db, visitor, group);
        if (!Limit.IsOpen) return null;

        if (RequiresApproval)
        {
            IsPending = await JoinRequests.ForVisitor(db, group.Id, visitor).AnyAsync();
            return null;
        }

        // Signed-in people have one saved number per library stat, which counts here as soon as they follow.
        // Only guests, whose answers belong to a group, are offered a choice of what to bring.
        if (visitor.IsSignedIn) return null;

        // Answers this person gave to the same library stats in their other groups (latest first).
        var device = visitor.DeviceId;
        var user = visitor.UserId;
        var stats = group.Stats.Where(s => s.ArchivedAt == null && s.LibraryKey != null).ToList();
        var keys = stats.Select(s => s.LibraryKey!).ToList();
        var mine = await (
            from a in db.Answers
            join m in db.Members on a.MemberId equals m.Id
            join s in db.Stats on a.StatId equals s.Id
            join g in db.Groups on m.GroupId equals g.Id
            where (m.DeviceId == device || (user != null && m.UserId == user))
                  && s.LibraryKey != null && keys.Contains(s.LibraryKey)
            orderby a.UpdatedAt descending
            select new { s.LibraryKey, a.Value, GroupName = g.Name }).ToListAsync();

        foreach (var stat in Standings.ByCategory(stats).SelectMany(c => c))
        {
            var hit = mine.FirstOrDefault(x => x.LibraryKey == stat.LibraryKey);
            if (hit is not null)
                Offers.Add(new Reusable(stat, hit.Value, ValueFormat.Display(hit.Value, stat.Kind, stat.Unit), hit.GroupName));
        }

        return null;
    }

    private async Task<string?> LastNickname()
    {
        var device = visitor.DeviceId;
        var user = visitor.UserId;
        return await db.Members
            .Where(m => m.DeviceId == device || (user != null && m.UserId == user))
            .OrderByDescending(m => m.JoinedAt)
            .Select(m => m.Nickname)
            .FirstOrDefaultAsync();
    }

    private static string Trim(string? s) => s is null ? "" : s.Length <= 24 ? s : s[..24].TrimEnd();
}
