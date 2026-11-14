using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Domain;
using RankMonkey.Web.Services;

namespace RankMonkey.Web.Pages;

public class BoardModel(AppDb db, Visitor visitor) : PageModel
{
    public record Row(int EntryId, int Rank, string Nickname, string Value, bool IsMe);
    public record MetricView(BoardMetric Metric, string? Headline, string? Detail, List<Row> Rows);

    /// <summary>Below this many entries a rank says little, and we say so.</summary>
    public const int InterestingAt = 5;

    [BindProperty(SupportsGet = true)] public string? Via { get; set; }
    [BindProperty(SupportsGet = true)] public bool Edit { get; set; }

    public Board Board { get; private set; } = null!;
    public List<BoardMetric> Metrics { get; private set; } = [];
    public Entry? Mine { get; private set; }
    public bool IsOwner { get; private set; }
    public bool ShowForm { get; private set; }
    public bool NeedsConfirm { get; private set; }
    public string? Error { get; private set; }

    // Join form state
    public Dictionary<int, string> Inputs { get; } = [];
    public HashSet<int> Prefilled { get; } = [];
    public string Nickname { get; private set; } = "";

    // Result state
    public List<MetricView> Views { get; private set; } = [];
    public string ShareUrl { get; private set; } = "";
    public string ShareText { get; private set; } = "";
    public string? ShareTextWithRank { get; private set; }

    public async Task<IActionResult> OnGet(string slug)
    {
        if (!await Load(slug)) return NotFound();

        if (!visitor.LooksLikeBot)
        {
            db.Events.Add(new Event { Name = "open", BoardId = Board.Id, DeviceId = visitor.DeviceId, Via = Via, At = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }

        ShowForm = Mine is null || Edit;
        if (ShowForm) await PrefillForm();
        else BuildResult();
        return Page();
    }

    public async Task<IActionResult> OnPostJoin(string slug)
    {
        if (!await Load(slug)) return NotFound();

        Nickname = Request.Form["nickname"].ToString().Trim();
        if (Nickname.Length is < 1 or > 24)
            Error = "Add a name of up to 24 characters. A nickname is fine.";

        var confirmed = Request.Form["confirm"] == "1";
        var values = new Dictionary<int, double>();
        foreach (var m in Metrics)
        {
            var raw = Request.Form[$"v{m.Id}"].ToString();
            Inputs[m.Id] = raw;

            if (!ValueFormat.TryParse(raw, m.Kind, out var value))
            {
                Error ??= $"\"{m.Name}\" needs {ValueFormat.InputHint(m.Kind, "").Replace(", e.g.", ", like")}.";
                continue;
            }

            var (hardMin, hardMax, softMin, softMax) = MetricLibrary.BoundsFor(m.LibraryKey);
            if (value < hardMin || value > hardMax)
            {
                Error ??= $"\"{m.Name}\" doesn't look right. Check the number and try again.";
                continue;
            }
            if (value < softMin || value > softMax) NeedsConfirm = !confirmed;

            values[m.Id] = value;
        }

        if (Error is not null || NeedsConfirm)
        {
            if (Error is not null) NeedsConfirm = false;
            ShowForm = true;
            return Page();
        }

        var now = DateTime.UtcNow;
        var isNew = Mine is null;
        if (Mine is null)
        {
            Mine = new Entry
            {
                BoardId = Board.Id,
                DeviceId = visitor.DeviceId,
                UserId = visitor.UserId,
                ShareCode = Visitor.NewCode(6),
                Via = Via,
                CreatedAt = now,
            };
            db.Entries.Add(Mine);
        }
        Mine.Nickname = Nickname;
        Mine.UpdatedAt = now;

        foreach (var (metricId, value) in values)
        {
            var existing = Mine.Values.FirstOrDefault(v => v.BoardMetricId == metricId);
            if (existing is null) Mine.Values.Add(new EntryValue { BoardMetricId = metricId, Value = value });
            else existing.Value = value;
        }
        await db.SaveChangesAsync();

        // Past values are kept so we can show personal progress later.
        db.ValueHistory.AddRange(values.Select(v => new ValueHistory { EntryId = Mine.Id, BoardMetricId = v.Key, Value = v.Value, At = now }));
        db.Events.Add(new Event { Name = isNew ? "entry" : "entry_updated", BoardId = Board.Id, DeviceId = visitor.DeviceId, Via = Mine.Via, At = now });
        await db.SaveChangesAsync();

        return Redirect($"/b/{Board.Slug}");
    }

    public async Task<IActionResult> OnPostLeave(string slug)
    {
        if (!await Load(slug)) return NotFound();
        if (Mine is not null) await RemoveEntry(Mine);
        return Redirect($"/b/{Board.Slug}");
    }

    public async Task<IActionResult> OnPostRemove(string slug, int entryId)
    {
        if (!await Load(slug)) return NotFound();
        if (!IsOwner) return StatusCode(StatusCodes.Status403Forbidden);
        var entry = Board.Entries.FirstOrDefault(e => e.Id == entryId);
        if (entry is not null) await RemoveEntry(entry);
        return Redirect($"/b/{Board.Slug}");
    }

    public async Task<IActionResult> OnPostDeleteBoard(string slug)
    {
        if (!await Load(slug)) return NotFound();
        if (!IsOwner) return StatusCode(StatusCodes.Status403Forbidden);
        var entryIds = Board.Entries.Select(e => e.Id).ToList();
        await db.ValueHistory.Where(h => entryIds.Contains(h.EntryId)).ExecuteDeleteAsync();
        db.Boards.Remove(Board);
        await db.SaveChangesAsync();
        return Redirect("/");
    }

    private async Task RemoveEntry(Entry entry)
    {
        await db.ValueHistory.Where(h => h.EntryId == entry.Id).ExecuteDeleteAsync();
        db.Entries.Remove(entry);
        await db.SaveChangesAsync();
    }

    private async Task<bool> Load(string slug)
    {
        var board = await db.Boards
            .Include(b => b.Metrics)
            .Include(b => b.Entries).ThenInclude(e => e.Values)
            .AsSplitQuery()
            .FirstOrDefaultAsync(b => b.Slug == slug);
        if (board is null) return false;

        Board = board;
        Metrics = board.Metrics.OrderBy(m => m.Position).ToList();
        IsOwner = visitor.Owns(board);
        Mine = board.Entries.FirstOrDefault(e => visitor.UserId != null && e.UserId == visitor.UserId)
               ?? board.Entries.FirstOrDefault(e => e.DeviceId == visitor.DeviceId);

        if (Via is { } via && (via.Length > 12 || !via.All(char.IsAsciiLetterOrDigit))) Via = null;

        ViewData["Title"] = board.Name;
        ViewData["OgTitle"] = board.Entries.Count == 0
            ? $"{board.Name}: be the first in"
            : $"{board.Name}: {board.Entries.Count} in. Where are you?";
        return true;
    }

    private async Task PrefillForm()
    {
        if (Mine is not null)
        {
            Nickname = Mine.Nickname;
            foreach (var m in Metrics)
            {
                var v = Mine.Values.FirstOrDefault(x => x.BoardMetricId == m.Id);
                if (v is not null) Inputs[m.Id] = ValueFormat.ForInput(v.Value, m.Kind);
            }
            return;
        }

        // Returning visitor on a new board: offer what they answered last time.
        var device = visitor.DeviceId;
        var user = visitor.UserId;
        var last = await db.Entries
            .Where(e => e.DeviceId == device || (user != null && e.UserId == user))
            .OrderByDescending(e => e.UpdatedAt)
            .Select(e => e.Nickname)
            .FirstOrDefaultAsync();
        if (last is null) return;
        Nickname = last;

        var keys = Metrics.Where(m => m.LibraryKey != null).Select(m => m.LibraryKey!).ToList();
        if (keys.Count == 0) return;
        var previous = await (
            from v in db.EntryValues
            join e in db.Entries on v.EntryId equals e.Id
            join m in db.BoardMetrics on v.BoardMetricId equals m.Id
            where (e.DeviceId == device || (user != null && e.UserId == user))
                  && m.LibraryKey != null && keys.Contains(m.LibraryKey)
            orderby e.UpdatedAt descending
            select new { m.LibraryKey, v.Value }).ToListAsync();

        foreach (var m in Metrics.Where(m => m.LibraryKey != null))
        {
            var hit = previous.FirstOrDefault(p => p.LibraryKey == m.LibraryKey);
            if (hit is null) continue;
            Inputs[m.Id] = ValueFormat.ForInput(hit.Value, m.Kind);
            Prefilled.Add(m.Id);
        }
    }

    private void BuildResult()
    {
        var nicknames = Board.Entries.ToDictionary(e => e.Id, e => e.Nickname);
        var total = Board.Entries.Count;
        string? rankPhrase = null;

        foreach (var m in Metrics)
        {
            var values = Board.Entries
                .Select(e => (Entry: e, Value: e.Values.FirstOrDefault(v => v.BoardMetricId == m.Id)))
                .Where(x => x.Value is not null)
                .Select(x => (x.Entry.Id, x.Value!.Value))
                .ToList();
            var standings = Ranking.Rank(values, m.Direction);

            string? headline = null, detail = null;
            if (Mine is not null && standings.TryGetValue(Mine.Id, out var me))
            {
                if (m.Direction == Direction.Neutral)
                {
                    headline = me.Total == 1
                        ? "You're the first one in"
                        : $"Higher than {me.LowerCount} of the other {me.Total - 1}";
                    if (me.TiedWith > 0) detail = $"Same as {me.TiedWith} other{(me.TiedWith == 1 ? "" : "s")}.";
                }
                else
                {
                    var place = $"{ValueFormat.Ordinal(me.Rank)} of {me.Total}";
                    headline = me.TiedWith > 0 ? $"Tied {place}" : $"You're {place}";
                    rankPhrase ??= me.TiedWith > 0 ? $"tied {place}" : place;
                    if (me.NextEntryId is { } next && me.GapToNext is { } gap)
                        detail = $"{ValueFormat.Gap(gap, m.Kind, m.Unit)} behind {nicknames[next]}.";
                    else if (me.Total > 1)
                        detail = "Nobody is ahead of you.";
                }
            }

            var rows = standings.Values
                .OrderBy(s => s.Rank).ThenBy(s => nicknames[s.EntryId], StringComparer.OrdinalIgnoreCase)
                .Select(s => new Row(s.EntryId, s.Rank, nicknames[s.EntryId], ValueFormat.Display(s.Value, m.Kind, m.Unit), s.EntryId == Mine?.Id))
                .ToList();
            Views.Add(new MetricView(m, headline, detail, rows));
        }

        ShareUrl = $"{Request.Scheme}://{Request.Host}/b/{Board.Slug}?via={Mine?.ShareCode}";
        ShareText = total > 1
            ? $"I just added mine to \"{Board.Name}\". {total} in so far. Where are you?"
            : $"I just started \"{Board.Name}\". Add yours and see where you stand.";
        if (rankPhrase is not null && total > 1)
            ShareTextWithRank = $"I'm {rankPhrase} in \"{Board.Name}\". Where are you?";
    }
}
