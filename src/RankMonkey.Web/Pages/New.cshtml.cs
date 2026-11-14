using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Domain;
using RankMonkey.Web.Services;

namespace RankMonkey.Web.Pages;

public class NewModel(AppDb db, Visitor visitor) : PageModel
{
    /// <summary>Slug of a board to reuse the questions from.</summary>
    [BindProperty(SupportsGet = true)] public string? From { get; set; }
    [BindProperty] public string? Name { get; set; }
    [BindProperty] public List<string> Keys { get; set; } = [];
    [BindProperty] public string? CustomName { get; set; }
    [BindProperty] public string? CustomUnit { get; set; }
    [BindProperty] public Direction CustomDirection { get; set; }

    public Board? Source { get; private set; }
    public string? Error { get; private set; }

    public async Task OnGet() => await LoadSource();

    public async Task<IActionResult> OnPost()
    {
        await LoadSource();

        var name = (Name ?? "").Trim();
        if (name.Length is < 3 or > 80)
        {
            Error = "Give your board a name of 3 to 80 characters.";
            return Page();
        }

        var metrics = new List<BoardMetric>();
        if (Source is not null)
        {
            metrics.AddRange(Source.Metrics.OrderBy(m => m.Position).Select(m => new BoardMetric
            {
                LibraryKey = m.LibraryKey, Name = m.Name, Question = m.Question,
                Kind = m.Kind, Unit = m.Unit, Direction = m.Direction,
            }));
        }
        else
        {
            foreach (var def in Keys.Distinct().Select(MetricLibrary.Find).OfType<MetricDef>())
            {
                metrics.Add(new BoardMetric
                {
                    LibraryKey = def.Key, Name = def.Name, Question = def.Question,
                    Kind = def.Kind, Unit = def.Unit, Direction = def.Direction,
                });
            }

            var custom = (CustomName ?? "").Trim();
            if (custom.Length > 0)
            {
                if (custom.Length > 60)
                {
                    Error = "Keep your own question under 60 characters.";
                    return Page();
                }
                var unit = (CustomUnit ?? "").Trim();
                metrics.Add(new BoardMetric
                {
                    Name = custom, Question = custom, Kind = ValueKind.Decimal,
                    Unit = unit.Length > 16 ? unit[..16] : unit,
                    Direction = Enum.IsDefined(CustomDirection) ? CustomDirection : Direction.HigherIsBetter,
                });
            }
        }

        if (metrics.Count is 0 or > MetricLibrary.MaxMetricsPerBoard)
        {
            Error = metrics.Count == 0
                ? "Pick at least one number to compare."
                : $"Pick at most {MetricLibrary.MaxMetricsPerBoard} numbers. Short boards get more answers.";
            return Page();
        }

        for (var i = 0; i < metrics.Count; i++) metrics[i].Position = i;

        var board = new Board
        {
            Slug = Visitor.NewCode(8),
            Name = name,
            OwnerDeviceId = visitor.DeviceId,
            OwnerUserId = visitor.UserId,
            SourceBoardId = Source?.Id,
            CreatedAt = DateTime.UtcNow,
            Metrics = metrics,
        };
        db.Boards.Add(board);
        await db.SaveChangesAsync();

        db.Events.Add(new Event { Name = "board_created", BoardId = board.Id, DeviceId = visitor.DeviceId, At = board.CreatedAt });
        await db.SaveChangesAsync();

        return Redirect($"/b/{board.Slug}");
    }

    private async Task LoadSource()
    {
        if (string.IsNullOrEmpty(From)) return;
        Source = await db.Boards.Include(b => b.Metrics).FirstOrDefaultAsync(b => b.Slug == From);
    }
}
