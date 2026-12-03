using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Domain;
using RankMonkey.Web.Services;

namespace RankMonkey.Web.Pages;

/// <summary>One stat in one group: answer it, then see where you stand.</summary>
public class StatModel(AppDb db, Visitor visitor, IDataProtectionProvider protection, EventQueue events) : PageModel
{
    public record OtherStat(Stat Stat, int Answered);
    public record Filter(string Key, string Label, bool Active);

    public const string InvitePurpose = "RankMonkey.Invite";

    [BindProperty(SupportsGet = true)] public string? Via { get; set; }
    [BindProperty(SupportsGet = true)] public bool Edit { get; set; }
    /// <summary>Set right after the creator makes the group.</summary>
    [BindProperty(SupportsGet = true)] public bool First { get; set; }
    /// <summary>Location filter on the leaderboard: city, state, country, or empty for everyone.</summary>
    [BindProperty(SupportsGet = true)] public string? Where { get; set; }

    public Group Group { get; private set; } = null!;
    public Stat Stat { get; private set; } = null!;
    public List<Member> Members { get; private set; } = [];
    public Member? Me { get; private set; }
    public bool IsAdmin { get; private set; }

    /// <summary>The viewer is on this ranking, whether they follow the group or are counted through a child group.</summary>
    public bool HasValue { get; private set; }
    public double? MyValue { get; private set; }
    /// <summary>The viewer's value is the shared one that every ranking of this stat uses.</summary>
    public bool SharedValue { get; private set; }
    public bool ShowForm { get; private set; }
    public bool NeedsConfirm { get; private set; }
    public string? Error { get; private set; }
    public string Input { get; private set; } = "";
    public bool Prefilled { get; private set; }
    public string Nickname { get; private set; } = "";

    public StatResult Result { get; private set; } = null!;
    public List<OtherStat> MoreStats { get; private set; } = [];
    public string ShareUrl { get; private set; } = "";
    public string ShareText { get; private set; } = "";
    public string? ShareTextWithRank { get; private set; }
    /// <summary>The member whose link brought this visitor here, if they haven't joined yet.</summary>
    public Member? Inviter { get; private set; }
    public PhotoRef? InviterPhoto { get; private set; }

    public List<Filter> Filters { get; private set; } = [];
    public string? FilterLabel { get; private set; }
    public Dictionary<int, string> InviteTokens { get; private set; } = [];
    public HashSet<int> InviteSent { get; private set; } = [];
    public FollowNudge.Nudge? Nudge { get; private set; }
    public List<Invites.Card> Invitations { get; private set; } = [];
    public List<Place> PlaceChain { get; private set; } = [];
    public bool CountsInPlaces { get; private set; } = true;
    public bool AskForCity { get; private set; }

    private Cand? mine;
    private List<int> groupIds = [];
    private List<Place> places = [];
    private User? user;

    public async Task<IActionResult> OnGet(string slug, int id)
    {
        if (!await Load(slug, id)) return NotFound();
        if (NeedsJoinApproval || await OutsidePlace()) return RedirectToPage("/Join", new { slug, Via });

        if (!visitor.LooksLikeBot)
        {
            events.Add(new Event { Name = "open", GroupId = Group.Id, StatId = Stat.Id, DeviceId = visitor.DeviceId, Via = Via, At = DateTime.UtcNow });
        }

        ShowForm = !HasValue || Edit;
        if (ShowForm) await Prefill();
        else await BuildResult();
        return Page();
    }

    public async Task<IActionResult> OnPostAnswer(string slug, int id, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await Load(slug, id)) return NotFound();
        if (NeedsJoinApproval || (Me is null && Members.Any(m => m.DeviceId == visitor.DeviceId)) || await OutsidePlace())
            return RedirectToPage("/Join", new { slug, Via });

        // Someone counted here through a child group can update their number without following this group.
        var needsMember = Me is null && !(SharedValue && HasValue);
        if (needsMember)
        {
            Nickname = Request.Form["nickname"].ToString().Trim();
            if (Nickname.Length is < 1 or > 24)
                Error = "Add your name, up to 24 characters.";
        }

        Input = Request.Form["value"].ToString();
        var check = AnswerInput.Read(Input, Stat.Kind, Stat.LibraryKey, Request.Form["confirm"] == "1");
        Error ??= check.Error;
        NeedsConfirm = check.NeedsConfirm;

        if (Error is not null || NeedsConfirm)
        {
            if (Error is not null) NeedsConfirm = false;
            ShowForm = true;
            return Page();
        }

        var now = DateTime.UtcNow;
        var value = check.Value;
        if (needsMember)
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

        bool isNew;
        if (PersonValues.UsesShared(Stat, visitor.IsSignedIn))
        {
            // One value per person: every ranking that uses this library stat reads it.
            var existing = await PersonValues.Find(db, visitor.UserId!, Stat.LibraryKey!, cancellationToken);
            isNew = existing is null || !HasValue;
            await PersonValues.Save(db, visitor.UserId!, Stat, existing, value, now, cancellationToken);
        }
        else
        {
            var answer = await db.Answers.FirstOrDefaultAsync(a => a.MemberId == Me!.Id && a.StatId == Stat.Id, cancellationToken);
            isNew = answer is null;
            if (answer is null)
                db.Answers.Add(new Answer { MemberId = Me!.Id, StatId = Stat.Id, Value = value, CreatedAt = now, UpdatedAt = now });
            else
            {
                answer.Value = value;
                answer.UpdatedAt = now;
            }
            db.ValueHistory.Add(new ValueHistory { MemberId = Me!.Id, StatId = Stat.Id, Value = value, At = now });
        }

        db.Events.Add(new Event
        {
            Name = isNew ? "answer" : "answer_updated",
            GroupId = Group.Id, StatId = Stat.Id, DeviceId = visitor.DeviceId, Via = Via, At = now,
        });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Redirect($"/g/{Group.Slug}/s/{Stat.Id}");
    }

    public async Task<IActionResult> OnPostRemoveAnswer(string slug, int id)
    {
        if (!await Load(slug, id)) return NotFound();
        if (PersonValues.UsesShared(Stat, visitor.IsSignedIn))
        {
            await PersonValues.Remove(db, visitor.UserId!, Stat.LibraryKey!);
        }
        else if (Me is not null)
        {
            var answer = await db.Answers.FirstOrDefaultAsync(a => a.MemberId == Me.Id && a.StatId == Stat.Id);
            if (answer is not null)
            {
                await db.ValueHistory.Where(h => h.MemberId == Me.Id && h.StatId == Stat.Id).ExecuteDeleteAsync();
                db.Answers.Remove(answer);
                await db.SaveChangesAsync();
            }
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
        Me = visitor.FindMember(Members);
        SharedValue = PersonValues.UsesShared(stat, visitor.IsSignedIn);
        groupIds = PersonValues.IsShareable(stat) ? await Boards.SubtreeIds(db, group.Id) : [group.Id];

        var scope = BoardScope.ForGroup(stat, group.Id, groupIds);
        mine = await Boards.FindMine(db, scope, new BoardViewer(visitor.UserId, Me?.Id));
        HasValue = mine is not null;
        MyValue = mine?.Value;

        if (Via is { } via && (via.Length > 12 || !via.All(char.IsAsciiLetterOrDigit))) Via = null;
        if (Me is null && Via is not null) Inviter = Members.FirstOrDefault(m => m.ShareCode == Via);
        if (Inviter?.UserId is { } inviterUser) InviterPhoto = (await Photos.For(db, [inviterUser])).GetValueOrDefault(inviterUser);

        var total = (await Boards.Measure(db, scope, null)).Total;
        ViewData["Title"] = $"{stat.Name} · {group.Name}";
        ViewData["OgTitle"] = total == 0
            ? $"{group.Name} · {stat.Name}: be the first in"
            : $"{group.Name} · {stat.Name}: {total} in. Where are you?";
        ViewData["OgDescription"] = "See where you stand in your group. Takes 30 seconds, no account needed.";
        return true;
    }

    private bool NeedsJoinApproval => Group.RequiresJoinApproval && Me is null && !IsAdmin;

    /// <summary>
    /// A non-member who doesn't live in the group's place can't join it. Someone already counted here
    /// through a child group can still update their number, as that doesn't make them a member.
    /// </summary>
    private async Task<bool> OutsidePlace() =>
        Me is null && Group.PlaceId is not null && !(SharedValue && HasValue) && !(await PlaceLimit.Check(db, visitor, Group)).IsOpen;

    private async Task Prefill()
    {
        if (mine is not null)
        {
            Input = ValueFormat.ForInput(mine.Value, Stat.Kind);
            return;
        }

        if (Me is null)
        {
            var device = visitor.DeviceId;
            var user = visitor.UserId;
            Nickname = await db.Members.Where(m => m.DeviceId == device || (user != null && m.UserId == user))
                           .OrderByDescending(m => m.JoinedAt).Select(m => m.Nickname).FirstOrDefaultAsync()
                       ?? Trim(visitor.DisplayName, 24);
        }

        if (Stat.LibraryKey is null) return;

        // A signed-in person's saved number for this stat, or what a guest answered in another group.
        double? previous;
        if (SharedValue)
        {
            previous = (await PersonValues.Find(db, visitor.UserId!, Stat.LibraryKey))?.Value;
        }
        else
        {
            var device = visitor.DeviceId;
            previous = await (
                from a in db.Answers
                join m in db.Members on a.MemberId equals m.Id
                join s in db.Stats on a.StatId equals s.Id
                where m.DeviceId == device && m.UserId == null && s.LibraryKey == Stat.LibraryKey
                orderby a.UpdatedAt descending
                select (double?)a.Value).FirstOrDefaultAsync();
        }
        if (previous is null) return;
        Input = ValueFormat.ForInput(previous.Value, Stat.Kind);
        Prefilled = true;
    }

    private static string Trim(string? s, int max) => s is null ? "" : s.Length <= max ? s : s[..max].TrimEnd();

    private async Task BuildResult()
    {
        places = await db.Places.ToListAsync();
        user = visitor.UserId is { } uid ? await db.Users.FirstOrDefaultAsync(u => u.Id == uid) : null;
        var viewer = new BoardViewer(visitor.UserId, Me?.Id);

        // Location filter: the viewer's own city, state or country.
        var chain = Places.Chain(places, user?.HomeCityId);
        var chosen = chain.FirstOrDefault(p => p.Kind.ToString().ToLowerInvariant() == Where);
        Filters = chain.Select(p => new Filter(p.Kind.ToString().ToLowerInvariant(), p.Name, p == chosen)).ToList();
        if (chain.Count > 0) Filters.Add(new Filter("", "Everyone", chosen is null));
        var selected = Filters.FirstOrDefault(f => f.Active && f.Key != "");
        var filterPlace = chosen;
        FilterLabel = filterPlace?.Name;

        var scope = BoardScope.ForGroup(Stat, Group.Id, groupIds);
        var overall = await Boards.Measure(db, scope, mine);
        var filteredScope = filterPlace is null ? scope : scope with { CityIds = Places.CitiesIn(places, filterPlace.Id) };
        var board = await Boards.Build(db, Stat, filteredScope, viewer, Group.Id);
        if (filterPlace is not null && board.Result.Mine is null)
        {
            FilterLabel = null;
            board = await Boards.Build(db, Stat, scope, viewer, Group.Id);
        }
        Result = board.Result;
        var summary = filterPlace is null ? Result : new StatResult(Stat, [], overall.Mine, overall.Total);

        // Invite buttons: only followers see them, and only on anonymous rows.
        if (Me is not null && board.AnonymousUsers.Count > 0)
        {
            var protector = protection.CreateProtector(InvitePurpose).ToTimeLimitedDataProtector();
            var pending = await Invites.PendingTargets(db, Group.Id, board.AnonymousUsers.Values.ToList());
            foreach (var (entry, userId) in board.AnonymousUsers)
            {
                if (pending.Contains(userId)) InviteSent.Add(entry);
                else InviteTokens[entry] = protector.Protect($"{Group.Id}|{Stat.Id}|{userId}", TimeSpan.FromHours(2));
            }
        }

        // Other stats in this group the viewer hasn't answered yet.
        var answeredIds = Me is null ? [] : await db.Answers.Where(a => a.MemberId == Me.Id).Select(a => a.StatId).ToListAsync();
        var myKeys = visitor.UserId is { } u
            ? (await db.PersonValues.Where(v => v.UserId == u).Select(v => v.LibraryKey).ToListAsync()).ToHashSet()
            : [];
        var unanswered = Standings.ByCategory(Group.Stats.Where(s => s.ArchivedAt == null && s.Id != Stat.Id
                && !(PersonValues.UsesShared(s, visitor.IsSignedIn) ? myKeys.Contains(s.LibraryKey!) : answeredIds.Contains(s.Id))))
            .SelectMany(g => g).Take(6).ToList();
        foreach (var s in unanswered)
        {
            var ids = PersonValues.IsShareable(s) ? groupIds : [Group.Id];
            var measured = await Boards.Measure(db, BoardScope.ForGroup(s, Group.Id, ids), null);
            MoreStats.Add(new OtherStat(s, measured.Total));
        }

        ShareUrl = $"{Request.Scheme}://{Request.Host}/g/{Group.Slug}/s/{Stat.Id}" + (Me is null ? "" : $"?via={Me.ShareCode}");
        var count = summary.Answered;
        ShareText = count > 1
            ? $"{Group.Name} · {Stat.Name}: {count} of us are in. Where are you?"
            : $"{Group.Name} · {Stat.Name}: I'm in. Add yours and see where you stand.";
        if (summary.Mine is { } mineStanding && count > 1 && Stat.Direction != Direction.Neutral)
        {
            var place = $"{ValueFormat.Ordinal(mineStanding.Rank)} of {mineStanding.Total}";
            ShareTextWithRank = $"I'm {(mineStanding.TiedWith > 0 ? "tied " : "")}{place} in {Group.Name} · {Stat.Name}. Can you beat {ValueFormat.Display(mineStanding.Value, Stat.Kind, Stat.Unit)}?";
        }
        StoryCardJson = summary.Mine is null ? "" : JsonSerializer.Serialize(BuildStoryCard(summary), JsonOptions);

        if (visitor.UserId is { } me && PersonValues.IsShareable(Stat))
        {
            Nudge = await FollowNudge.Find(db, Stat, Group, me);
            Invitations = await Invites.CardsFor(db, me);
            if (user?.HomeCityId is not null)
            {
                PlaceChain = chain;
                CountsInPlaces = user.CountInPlaceRankings;
            }
            else if (user is not null && (user.CityPromptDismissedAt is null || DateTime.UtcNow - user.CityPromptDismissedAt > Places.CityPromptQuiet))
            {
                AskForCity = true;
            }
        }
    }

    /// <summary>What the status/story picture shows. Only this person's own name and number go on it.</summary>
    public record StoryCard(
        string Group, string Stat, bool Neutral, string? Rank, int Total, double Share,
        string Headline, string Sub, string Value, string Name, string Challenge, string Link, string ShareText,
        string? Photo = null, int PhotoX = 50, int PhotoY = 50);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string StoryCardJson { get; private set; } = "";

    private StoryCard BuildStoryCard(StatResult result)
    {
        var mine = result.Mine!;
        var photo = PhotoRef.Of(user);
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
            Group.Name, Stat.Name, neutral, rank, mine.Total, result.BeatenShare,
            headline, sub, value, Me?.Nickname ?? Trim(visitor.DisplayName, 24),
            neutral ? "Where do you land?" : $"Can you beat {value}?",
            $"{Request.Host}/g/{Group.Slug}",
            ShareTextWithRank ?? ShareText,
            photo?.Url, photo?.X ?? 50, photo?.Y ?? 50);
    }
}
