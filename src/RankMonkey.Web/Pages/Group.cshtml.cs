using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Domain;
using RankMonkey.Web.Services;

namespace RankMonkey.Web.Pages;

/// <summary>A group's home: every stat with where you stand, plus invite and admin tools.</summary>
public class GroupModel(AppDb db, Visitor visitor, EventQueue events) : PageModel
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
    /// <summary>What the invite picture draws: the inviter, the group and where they stand in each stat. Empty until they have a number here.</summary>
    public string InviteCardJson { get; private set; } = "";

    public record ChildGroup(int Id, string Slug, string Name, int Members);
    public record Applicant(int Id, string Nickname);

    /// <summary>The member whose link brought this visitor here, if they haven't joined yet.</summary>
    public Member? Inviter { get; private set; }
    public PhotoRef? InviterPhoto { get; private set; }
    public Group? Parent { get; private set; }
    /// <summary>The place this group is limited to, if any.</summary>
    public Place? LimitPlace { get; private set; }
    public List<ChildGroup> Children { get; private set; } = [];
    public List<ChildGroup> PendingChildren { get; private set; } = [];
    public string? LinkError { get; private set; }
    public bool JoinPending { get; private set; }
    public List<Applicant> Applicants { get; private set; } = [];

    public async Task<IActionResult> OnGet(string slug)
    {
        if (!await Load(slug)) return NotFound();
        return await Show();
    }

    private async Task<IActionResult> Show()
    {
        if (Via is { } via && (via.Length > 12 || !via.All(char.IsAsciiLetterOrDigit))) Via = null;
        if (Me is null && Via is not null) Inviter = Members.FirstOrDefault(m => m.ShareCode == Via);
        if (Inviter?.UserId is { } inviterUser) InviterPhoto = (await Photos.For(db, [inviterUser])).GetValueOrDefault(inviterUser);
        if (Me is null && !IsAdmin && Group.RequiresJoinApproval)
            JoinPending = await JoinRequests.ForVisitor(db, Group.Id, visitor).AnyAsync();

        if (IsAdmin)
        {
            Applicants = await db.JoinRequests.Where(r => r.GroupId == Group.Id)
                .OrderBy(r => r.RequestedAt).ThenBy(r => r.Id).Take(50)
                .Select(r => new Applicant(r.Id, r.Nickname)).ToListAsync();
        }

        if (Group.ParentGroupId is { } parentId) Parent = await db.Groups.FirstOrDefaultAsync(g => g.Id == parentId);
        if (Group.PlaceId is { } placeId) LimitPlace = await db.Places.FirstOrDefaultAsync(p => p.Id == placeId);

        var children = await db.Groups
            .Where(g => g.ParentGroupId == Group.Id)
            .OrderBy(g => g.Name)
            .Select(g => new { g.ParentApproved, Child = new ChildGroup(g.Id, g.Slug, g.Name, g.Members.Count) })
            .ToListAsync();
        Children = children.Where(c => c.ParentApproved).Select(c => c.Child).ToList();
        if (IsAdmin) PendingChildren = children.Where(c => !c.ParentApproved).Select(c => c.Child).ToList();

        if (!visitor.LooksLikeBot)
        {
            events.Add(new Event { Name = "open", GroupId = Group.Id, DeviceId = visitor.DeviceId, Via = Via, At = DateTime.UtcNow });
        }

        var stats = Group.Stats.Where(s => s.ArchivedAt == null).ToList();
        ActiveStats = stats.Count;
        var statIds = stats.Select(s => s.Id).ToList();

        // The group's own tree, found once. Everything below is counted in SQL: a tile needs only
        // how many people answered and where the viewer stands, never the rows.
        var groupIds = await Boards.SubtreeIds(db, Group.Id);
        var user = visitor.UserId;
        var counted = Me is not null || (user is not null && await db.Members.AnyAsync(m => groupIds.Contains(m.GroupId) && m.UserId == user));
        var sharedMine = user is null || !counted
            ? []
            : await db.PersonValues.Where(v => v.UserId == user).ToDictionaryAsync(v => v.LibraryKey);
        var myAnswers = Me is null
            ? []
            : await db.Answers.Where(a => a.MemberId == Me.Id && statIds.Contains(a.StatId)).ToDictionaryAsync(a => a.StatId);

        var weekAgo = DateTime.UtcNow.AddDays(-7);
        NewMembersThisWeek = Members.Count(m => m.JoinedAt >= weekAgo);
        var keys = stats.Where(PersonValues.IsShareable).Select(s => s.LibraryKey!).Distinct().ToList();
        AnswersThisWeek = await db.Answers.CountAsync(a => statIds.Contains(a.StatId) && a.UpdatedAt >= weekAgo)
            + await db.PersonValues.CountAsync(v => keys.Contains(v.LibraryKey) && v.UpdatedAt >= weekAgo
                && db.Members.Any(m => m.UserId == v.UserId && groupIds.Contains(m.GroupId)));

        foreach (var cat in Standings.ByCategory(stats))
        {
            var tiles = new List<Tile>();
            foreach (var s in cat)
            {
                var scope = BoardScope.ForGroup(s, Group.Id, PersonValues.IsShareable(s) ? groupIds : [Group.Id]);
                Cand? mine = null;
                if (scope.Shared && user is not null)
                {
                    if (sharedMine.TryGetValue(s.LibraryKey!, out var pv) && pv.Kind == s.Kind && pv.Unit == s.Unit)
                        mine = Cand.Of(user, null, null, pv.Value, pv.UpdatedAt);
                }
                else if (myAnswers.TryGetValue(s.Id, out var answer))
                    mine = Cand.Of(null, Me!.Id, null, answer.Value, answer.UpdatedAt);

                var measured = await Boards.Measure(db, scope, mine);
                var share = measured.Mine is null ? 0 : measured.Total <= 1 ? 1 : (double)measured.Mine.BeatenCount / (measured.Total - 1);
                var addedLater = s.CreatedAt > Group.CreatedAt.AddHours(1) && s.CreatedAt >= DateTime.UtcNow.AddDays(-14);
                tiles.Add(new Tile(s, measured.Total, measured.Mine, share, addedLater && mine is null));
            }
            Sections.Add((cat.Key, tiles));
        }

        InviteUrl = $"{Request.Scheme}://{Request.Host}/g/{Group.Slug}" + (Me is null ? "" : $"?via={Me.ShareCode}");
        InviteText = Me is null
            ? $"Join {Group.Name} on RankMonkey. {ActiveStats} stat{(ActiveStats == 1 ? "" : "s")} so far. See where you stand."
            : $"I'm in {Group.Name} on RankMonkey. Join me and see where you stand. {Members.Count} of us so far.";
        if (Me is not null) await BuildInviteCard();
        return Page();
    }

    public record InviteRow(string Stat, string? Rank, int Total, string Value);

    public record InviteCard(
        string Group, string Name, int Members, List<InviteRow> Rows, string Challenge, string Link, string ShareText,
        string? Photo = null, int PhotoX = 50, int PhotoY = 50);

    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new(System.Text.Json.JsonSerializerDefaults.Web);

    /// <summary>The inviter's own numbers in this group, strongest first, so the picture shows them off. Only their own name, photo and numbers go on it.</summary>
    private async Task BuildInviteCard()
    {
        var rows = Sections.SelectMany(s => s.Tiles)
            .Where(t => t.Mine is not null)
            .OrderByDescending(t => t.BeatenShare).ThenByDescending(t => t.Answered)
            .Select(t => new InviteRow(
                t.Stat.Name,
                t.Stat.Direction == Direction.Neutral ? null : (t.Mine!.TiedWith > 0 ? "=" : "") + ValueFormat.Ordinal(t.Mine.Rank),
                t.Mine!.Total,
                ValueFormat.Display(t.Mine.Value, t.Stat.Kind, t.Stat.Unit)))
            .Take(30).ToList();
        if (rows.Count == 0) return;

        var photo = Me!.UserId is { } uid ? (await Photos.For(db, [uid])).GetValueOrDefault(uid) : null;
        InviteCardJson = System.Text.Json.JsonSerializer.Serialize(new InviteCard(
            Group.Name, Me.Nickname, Members.Count, rows,
            "Join me and see where you stand", $"{Request.Host}/g/{Group.Slug}",
            InviteText + " " + InviteUrl,
            photo?.Url, photo?.X ?? 50, photo?.Y ?? 50), JsonOptions);
    }

    /// <summary>Admin: say this group is part of a bigger one, by pasting the bigger group's link.</summary>
    public async Task<IActionResult> OnPostSetParent(string slug, string? parentLink)
    {
        if (!await Load(slug)) return NotFound();
        if (!IsAdmin) return StatusCode(StatusCodes.Status403Forbidden);

        var parentSlug = GroupLinks.ParseSlug(parentLink);
        var parent = parentSlug is null ? null : await db.Groups.FirstOrDefaultAsync(g => g.Slug == parentSlug);
        LinkError = parent is null
            ? "Paste the link to the bigger group, like the one its members share."
            : await GroupLinks.CheckLink(db, Group, parent);
        if (LinkError is not null) return await Show();

        Group.ParentGroupId = parent!.Id;
        // Admins of both groups need no approval step.
        Group.ParentApproved = visitor.Owns(parent);
        Group.ParentLinkedAt = DateTime.UtcNow;
        db.Events.Add(new Event { Name = "parent_linked", GroupId = Group.Id, DeviceId = visitor.DeviceId, At = DateTime.UtcNow });
        await db.SaveChangesAsync();
        return Redirect($"/g/{Group.Slug}#links");
    }

    /// <summary>Admin: list the group on the Discover page, or make it link-only again.</summary>
    public async Task<IActionResult> OnPostSetListed(string slug, bool listed)
    {
        if (!await Load(slug)) return NotFound();
        if (!IsAdmin) return StatusCode(StatusCodes.Status403Forbidden);
        Group.IsPublic = listed;
        db.Events.Add(new Event { Name = listed ? "group_listed" : "group_unlisted", GroupId = Group.Id, DeviceId = visitor.DeviceId, At = DateTime.UtcNow });
        await db.SaveChangesAsync();
        return Redirect($"/g/{Group.Slug}#listing");
    }

    public async Task<IActionResult> OnPostSetJoinPolicy(string slug, bool? requiresApproval, CancellationToken cancellationToken)
    {
        var group = await db.Groups.FirstOrDefaultAsync(g => g.Slug == slug, cancellationToken);
        if (group is null) return NotFound();
        if (!visitor.Owns(group)) return StatusCode(StatusCodes.Status403Forbidden);
        if (requiresApproval is null) return BadRequest();

        group.RequiresJoinApproval = requiresApproval.Value;
        await db.SaveChangesAsync(cancellationToken);
        return Redirect($"/g/{group.Slug}?joinSettings#join-settings");
    }

    public async Task<IActionResult> OnPostReviewJoin(string slug, int requestId, bool? approve, CancellationToken cancellationToken)
    {
        if (approve is null) return BadRequest();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var group = await db.Groups.FirstOrDefaultAsync(g => g.Slug == slug, cancellationToken);
        if (group is null) return NotFound();
        if (!visitor.Owns(group)) return StatusCode(StatusCodes.Status403Forbidden);

        var request = await db.JoinRequests.FirstOrDefaultAsync(r => r.Id == requestId && r.GroupId == group.Id, cancellationToken);
        if (request is null) return Redirect($"/g/{group.Slug}?joinSettings#join-settings");

        if (approve.Value)
        {
            var member = await db.Members.FirstOrDefaultAsync(m => m.GroupId == group.Id &&
                (m.DeviceId == request.DeviceId || (request.UserId != null && m.UserId == request.UserId)), cancellationToken);
            if (member is null)
            {
                var now = DateTime.UtcNow;
                db.Members.Add(new Member
                {
                    GroupId = group.Id,
                    DeviceId = request.DeviceId,
                    UserId = request.UserId,
                    Nickname = request.Nickname,
                    ShareCode = Visitor.NewCode(6),
                    Via = request.Via,
                    JoinedAt = now,
                });
                db.Events.Add(new Event { Name = "join", GroupId = group.Id, DeviceId = request.DeviceId, Via = request.Via, At = now });
            }
            else if (member.UserId is not null && member.UserId != request.UserId)
            {
                return StatusCode(StatusCodes.Status409Conflict, "This browser is already used by another member.");
            }
        }

        db.JoinRequests.Remove(request);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Redirect($"/g/{group.Slug}?joinSettings#join-settings");
    }

    public async Task<IActionResult> OnPostUnlinkParent(string slug)
    {
        if (!await Load(slug)) return NotFound();
        if (!IsAdmin) return StatusCode(StatusCodes.Status403Forbidden);
        Group.ParentGroupId = null;
        Group.ParentApproved = false;
        Group.ParentLinkedAt = null;
        await db.SaveChangesAsync();
        return Redirect($"/g/{Group.Slug}#links");
    }

    /// <summary>Admin of the bigger group: list a smaller group as part of this one, or decline it.</summary>
    public async Task<IActionResult> OnPostReviewChild(string slug, int childId, bool approve)
    {
        if (!await Load(slug)) return NotFound();
        if (!IsAdmin) return StatusCode(StatusCodes.Status403Forbidden);
        var child = await db.Groups.FirstOrDefaultAsync(g => g.Id == childId && g.ParentGroupId == Group.Id);
        if (child is not null)
        {
            if (approve)
            {
                child.ParentApproved = true;
            }
            else
            {
                child.ParentGroupId = null;
                child.ParentApproved = false;
                child.ParentLinkedAt = null;
            }
            await db.SaveChangesAsync();
        }
        return Redirect($"/g/{Group.Slug}#links");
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
