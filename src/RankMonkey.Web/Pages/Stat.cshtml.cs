using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Domain;
using RankMonkey.Web.Services;

namespace RankMonkey.Web.Pages;

/// <summary>One stat in one group: answer it, then see where you stand.</summary>
public class StatModel(AppDb db, Visitor visitor) : PageModel
{
    public record OtherStat(Stat Stat, int Answered);
    public record MatchingStat(int StatId, string GroupName, int GroupId, int MemberId, Answer? Answer);

    [BindProperty(SupportsGet = true)] public string? Via { get; set; }
    [BindProperty(SupportsGet = true)] public bool Edit { get; set; }
    /// <summary>Set right after the creator makes the group.</summary>
    [BindProperty(SupportsGet = true)] public bool First { get; set; }
    [BindProperty] public List<int> AlsoUpdate { get; set; } = [];
    [TempData] public int AlsoUpdatedCount { get; set; }

    public Group Group { get; private set; } = null!;
    public Stat Stat { get; private set; } = null!;
    public List<Member> Members { get; private set; } = [];
    public Member? Me { get; private set; }
    public Answer? MyAnswer { get; private set; }
    public bool IsAdmin { get; private set; }

    public bool ShowForm { get; private set; }
    public bool NeedsConfirm { get; private set; }
    public string? Error { get; private set; }
    public string Input { get; private set; } = "";
    public bool Prefilled { get; private set; }
    public string Nickname { get; private set; } = "";
    public List<MatchingStat> MatchingStats { get; private set; } = [];

    public StatResult Result { get; private set; } = null!;
    public List<OtherStat> MoreStats { get; private set; } = [];
    public string ShareUrl { get; private set; } = "";
    public string ShareText { get; private set; } = "";
    public string? ShareTextWithRank { get; private set; }
    /// <summary>The member whose link brought this visitor here, if they haven't joined yet.</summary>
    public Member? Inviter { get; private set; }

    private List<Answer> answers = [];

    public async Task<IActionResult> OnGet(string slug, int id)
    {
        if (!await Load(slug, id)) return NotFound();
        if (NeedsJoinApproval) return RedirectToPage("/Join", new { slug, Via });

        if (!visitor.LooksLikeBot)
        {
            db.Events.Add(new Event { Name = "open", GroupId = Group.Id, StatId = Stat.Id, DeviceId = visitor.DeviceId, Via = Via, At = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }

        ShowForm = MyAnswer is null || Edit;
        if (ShowForm)
        {
            await Prefill();
            MatchingStats = await FindMatchingStats(HttpContext.RequestAborted);
        }
        else await BuildResult();
        return Page();
    }

    public async Task<IActionResult> OnPostAnswer(string slug, int id, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await Load(slug, id)) return NotFound();
        if (NeedsJoinApproval || (Me is null && Members.Any(m => m.DeviceId == visitor.DeviceId)))
            return RedirectToPage("/Join", new { slug, Via });

        if (Me is null)
        {
            Nickname = Request.Form["nickname"].ToString().Trim();
            if (Nickname.Length is < 1 or > 24)
                Error = "Add your name, up to 24 characters.";
        }

        Input = Request.Form["value"].ToString();
        double value = 0;
        if (!ValueFormat.TryParse(Input, Stat.Kind, out value))
        {
            Error ??= Stat.Kind == ValueKind.Duration
                ? "Enter minutes and seconds, like 2:30."
                : Stat.Kind == ValueKind.Whole ? "Enter a whole number." : "Enter a number.";
        }
        else
        {
            var (hardMin, hardMax, softMin, softMax) = MetricLibrary.BoundsFor(Stat.LibraryKey);
            if (value < hardMin || value > hardMax)
                Error ??= "That number doesn't look right. Check it and try again.";
            else if ((value < softMin || value > softMax) && Request.Form["confirm"] != "1")
                NeedsConfirm = true;
        }

        if (AlsoUpdate.Count > 0 || Error is not null || NeedsConfirm)
            MatchingStats = await FindMatchingStats(cancellationToken);

        var selected = AlsoUpdate.ToHashSet();
        var destinations = MatchingStats.Where(m => selected.Contains(m.StatId)).ToList();
        if (destinations.Count != selected.Count)
            Error ??= "Some selected groups are no longer available. Review your choices and save again.";

        if (Error is not null || NeedsConfirm)
        {
            if (Error is not null) NeedsConfirm = false;
            ShowForm = true;
            return Page();
        }

        var now = DateTime.UtcNow;
        var joined = Me is null;
        if (Me is null)
        {
            Me = new Member
            {
                GroupId = Group.Id,
                DeviceId = visitor.DeviceId,
                UserId = visitor.UserId,
                Nickname = Nickname,
                ShareCode = Visitor.NewCode(6),
                Via = Via,
                JoinedAt = now,
            };
            db.Members.Add(Me);
            await db.SaveChangesAsync(cancellationToken);
            await JoinRequests.ForVisitor(db, Group.Id, visitor).ExecuteDeleteAsync(cancellationToken);
            db.Events.Add(new Event { Name = "join", GroupId = Group.Id, StatId = Stat.Id, DeviceId = visitor.DeviceId, Via = Via, At = now });
        }

        SaveAnswer(Group.Id, Stat.Id, Me.Id, MyAnswer, value, now, Via);
        foreach (var destination in destinations)
            SaveAnswer(destination.GroupId, destination.StatId, destination.MemberId, destination.Answer, value, now, via: null);

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (destinations.Count > 0) AlsoUpdatedCount = destinations.Count;

        return Redirect($"/g/{Group.Slug}/s/{Stat.Id}");
    }

    private void SaveAnswer(int groupId, int statId, int memberId, Answer? answer, double value, DateTime now, string? via)
    {
        var isNew = answer is null;
        if (answer is null)
            db.Answers.Add(new Answer { MemberId = memberId, StatId = statId, Value = value, CreatedAt = now, UpdatedAt = now });
        else
        {
            answer.Value = value;
            answer.UpdatedAt = now;
        }

        db.ValueHistory.Add(new ValueHistory { MemberId = memberId, StatId = statId, Value = value, At = now });
        db.Events.Add(new Event
        {
            Name = isNew ? "answer" : "answer_updated",
            GroupId = groupId, StatId = statId, DeviceId = visitor.DeviceId, Via = via, At = now,
        });
    }

    private async Task<List<MatchingStat>> FindMatchingStats(CancellationToken cancellationToken)
    {
        if (Stat.LibraryKey is null) return [];

        return await (
            from stat in db.Stats
            join member in VisitorMemberships() on stat.GroupId equals member.GroupId
            join targetGroup in db.Groups on stat.GroupId equals targetGroup.Id
            join answer in db.Answers on new { MemberId = member.Id, StatId = stat.Id }
                equals new { answer.MemberId, answer.StatId } into memberAnswers
            from answer in memberAnswers.DefaultIfEmpty()
            where stat.GroupId != Group.Id && stat.ArchivedAt == null && stat.LibraryKey == Stat.LibraryKey
                  && stat.Kind == Stat.Kind && stat.Unit == Stat.Unit
            orderby targetGroup.Name, stat.Id
            select new MatchingStat(stat.Id, targetGroup.Name, targetGroup.Id, member.Id, answer)).ToListAsync(cancellationToken);
    }

    private IQueryable<Member> VisitorMemberships()
    {
        var device = visitor.DeviceId;
        var user = visitor.UserId;
        return db.Members.Where(m =>
            (user != null && m.UserId == user) ||
            (m.DeviceId == device && m.UserId == null &&
                (user == null || !db.Members.Any(other => other.GroupId == m.GroupId && other.UserId == user))));
    }

    public async Task<IActionResult> OnPostRemoveAnswer(string slug, int id)
    {
        if (!await Load(slug, id)) return NotFound();
        if (Me is not null && MyAnswer is not null)
        {
            await db.ValueHistory.Where(h => h.MemberId == Me.Id && h.StatId == Stat.Id).ExecuteDeleteAsync();
            db.Answers.Remove(MyAnswer);
            await db.SaveChangesAsync();
        }
        return Redirect($"/g/{Group.Slug}");
    }

    private async Task<bool> Load(string slug, int id)
    {
        var group = await db.Groups.Include(g => g.Stats).FirstOrDefaultAsync(g => g.Slug == slug);
        var stat = group?.Stats.FirstOrDefault(s => s.Id == id && s.ArchivedAt == null);
        if (group is null || stat is null) return false;

        Group = group;
        Stat = stat;
        IsAdmin = visitor.Owns(group);
        Members = await db.Members.Where(m => m.GroupId == group.Id).ToListAsync();
        answers = await db.Answers.Where(a => a.StatId == stat.Id).ToListAsync();
        Me = visitor.FindMember(Members);
        MyAnswer = Me is null ? null : answers.FirstOrDefault(a => a.MemberId == Me.Id);

        if (Via is { } via && (via.Length > 12 || !via.All(char.IsAsciiLetterOrDigit))) Via = null;
        if (Me is null && Via is not null) Inviter = Members.FirstOrDefault(m => m.ShareCode == Via);

        ViewData["Title"] = $"{stat.Name} · {group.Name}";
        ViewData["OgTitle"] = answers.Count == 0
            ? $"{group.Name} · {stat.Name}: be the first in"
            : $"{group.Name} · {stat.Name}: {answers.Count} in. Where are you?";
        ViewData["OgDescription"] = "See where you stand in your group. Takes 30 seconds, no account needed.";
        return true;
    }

    private bool NeedsJoinApproval => Group.RequiresJoinApproval && Me is null && !IsAdmin;

    private async Task Prefill()
    {
        if (MyAnswer is not null)
        {
            Input = ValueFormat.ForInput(MyAnswer.Value, Stat.Kind);
            return;
        }

        var mine = VisitorMemberships();

        if (Me is null)
            Nickname = await mine.OrderByDescending(m => m.JoinedAt).Select(m => m.Nickname).FirstOrDefaultAsync()
                       ?? Trim(visitor.DisplayName, 24);

        // Answered the same library stat in another group? Offer that value.
        if (Stat.LibraryKey is null) return;
        var previous = await (
            from a in db.Answers
            join m in mine on a.MemberId equals m.Id
            join s in db.Stats on a.StatId equals s.Id
            where s.LibraryKey == Stat.LibraryKey
            orderby a.UpdatedAt descending
            select (double?)a.Value).FirstOrDefaultAsync();
        if (previous is null) return;
        Input = ValueFormat.ForInput(previous.Value, Stat.Kind);
        Prefilled = true;
    }

    private static string Trim(string? s, int max) => s is null ? "" : s.Length <= max ? s : s[..max].TrimEnd();

    private async Task BuildResult()
    {
        var nicknames = Members.ToDictionary(m => m.Id, m => m.Nickname);
        Result = Standings.For(Stat, answers, nicknames, Me?.Id);

        // Other stats in this group the member hasn't answered yet.
        var answeredIds = await db.Answers.Where(a => a.MemberId == Me!.Id).Select(a => a.StatId).ToListAsync();
        var activeIds = Group.Stats.Where(s => s.ArchivedAt == null).Select(s => s.Id).ToList();
        var counts = await db.Answers
            .Where(a => activeIds.Contains(a.StatId))
            .GroupBy(a => a.StatId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);
        MoreStats = Standings.ByCategory(Group.Stats.Where(s => s.ArchivedAt == null && !answeredIds.Contains(s.Id)))
            .SelectMany(g => g)
            .Select(s => new OtherStat(s, counts.GetValueOrDefault(s.Id)))
            .ToList();

        ShareUrl = $"{Request.Scheme}://{Request.Host}/g/{Group.Slug}/s/{Stat.Id}?via={Me!.ShareCode}";
        var count = Result.Answered;
        ShareText = count > 1
            ? $"{Group.Name} · {Stat.Name}: {count} of us are in. Where are you?"
            : $"{Group.Name} · {Stat.Name}: I'm in. Add yours and see where you stand.";
        if (Result.Mine is { } mine && count > 1 && Stat.Direction != Direction.Neutral)
        {
            var place = $"{ValueFormat.Ordinal(mine.Rank)} of {mine.Total}";
            ShareTextWithRank = $"I'm {(mine.TiedWith > 0 ? "tied " : "")}{place} in {Group.Name} · {Stat.Name}. Can you beat {ValueFormat.Display(mine.Value, Stat.Kind, Stat.Unit)}?";
        }

        StoryCardJson = JsonSerializer.Serialize(BuildStoryCard(), JsonOptions);
    }

    /// <summary>What the status/story picture shows. Only this member's own name and number go on it.</summary>
    public record StoryCard(
        string Group, string Stat, bool Neutral, string? Rank, int Total, double Share,
        string Headline, string Sub, string Value, string Name, string Challenge, string Link, string ShareText);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string StoryCardJson { get; private set; } = "";

    private StoryCard BuildStoryCard()
    {
        var mine = Result.Mine!;
        var value = ValueFormat.Display(mine.Value, Stat.Kind, Stat.Unit);
        var neutral = Stat.Direction == Direction.Neutral;
        string headline, sub;
        if (neutral)
        {
            headline = value;
            sub = mine.Total == 1 ? "First one in" : $"Higher than {mine.LowerCount} of {mine.Total - 1} others";
        }
        else if (mine.Total == 1) { headline = "First one in"; sub = $"in {Group.Name}"; }
        else if (mine.BeatenCount == mine.Total - 1) { headline = "Top of the group"; sub = $"ahead of all {mine.Total - 1} others"; }
        else if (mine.BeatenCount == 0) { headline = "On the board"; sub = "and coming for you"; }
        else { headline = $"I beat {mine.BeatenCount}"; sub = $"of {mine.Total - 1} others in {Group.Name}"; }

        var rank = neutral ? null : (mine.TiedWith > 0 ? "=" : "") + ValueFormat.Ordinal(mine.Rank);
        return new StoryCard(
            Group.Name, Stat.Name, neutral, rank, mine.Total, Result.BeatenShare,
            headline, sub, value, Me!.Nickname,
            neutral ? "Where do you land?" : $"Can you beat {value}?",
            $"{Request.Host}/g/{Group.Slug}",
            ShareTextWithRank ?? ShareText);
    }
}
