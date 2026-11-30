using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Domain;
using RankMonkey.Web.Services;

namespace RankMonkey.Web.Pages;

/// <summary>One library stat ranked across a place. Rows are anonymous ("Member from Pune") unless people opted in.</summary>
public class PlaceStatModel(AppDb db, Visitor visitor) : PageModel
{
    [BindProperty(SupportsGet = true)] public bool Edit { get; set; }

    public Place Place { get; private set; } = null!;
    public MetricDef Def { get; private set; } = null!;
    public Stat Stat { get; private set; } = null!;
    public StatResult Result { get; private set; } = null!;
    public double? MyValue { get; private set; }
    public bool Counted { get; private set; }
    public bool ShowForm { get; private set; }
    public string Input { get; private set; } = "";
    public string? Error { get; private set; }
    public bool NeedsConfirm { get; private set; }
    public string? HomeCity { get; private set; }

    public async Task<IActionResult> OnGet(string slug, string key)
    {
        var gate = await Load(slug, key);
        if (gate is not null) return gate;
        ShowForm = MyValue is null || Edit;
        if (MyValue is { } v) Input = ValueFormat.ForInput(v, Def.Kind);
        await BuildBoard();
        return Page();
    }

    public async Task<IActionResult> OnPost(string slug, string key, CancellationToken cancellationToken)
    {
        var gate = await Load(slug, key);
        if (gate is not null) return gate;

        Input = Request.Form["value"].ToString();
        var check = AnswerInput.Read(Input, Def.Kind, Def.Key, Request.Form["confirm"] == "1");
        Error = check.Error;
        NeedsConfirm = check.NeedsConfirm;
        if (Error is not null || NeedsConfirm)
        {
            ShowForm = true;
            await BuildBoard();
            return Page();
        }

        var userId = visitor.UserId!;
        var existing = await PersonValues.Find(db, userId, Def.Key, cancellationToken);
        await PersonValues.Save(db, userId, Stat, existing, check.Value, DateTime.UtcNow, cancellationToken);
        db.Events.Add(new Event { Name = existing is null ? "answer" : "answer_updated", DeviceId = visitor.DeviceId, At = DateTime.UtcNow });
        await db.SaveChangesAsync(cancellationToken);
        return Redirect($"/place/{Place.Slug}/s/{Def.Key}");
    }

    /// <returns>A redirect or error when this page can't be shown, else null.</returns>
    private async Task<IActionResult?> Load(string slug, string key)
    {
        var place = await db.Places.FirstOrDefaultAsync(p => p.Slug == slug);
        var def = MetricLibrary.Suggestions.FirstOrDefault(m => m.Key == key);
        if (place is null || def is null || !PersonValues.IsShareable(def.Key)) return NotFound();
        Place = place;
        Def = def;
        Stat = Boards.StatFor(def);
        ViewData["Title"] = $"{def.Name} · {place.Name}";

        // Place rankings need sign-in and a home city; the place page asks for both.
        if (visitor.UserId is not { } userId) return Redirect($"/place/{place.Slug}");
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user?.HomeCityId is null) return Redirect($"/place/{place.Slug}");
        HomeCity = await db.Places.Where(p => p.Id == user.HomeCityId).Select(p => p.Name).FirstOrDefaultAsync();
        MyValue = (await db.PersonValues.FirstOrDefaultAsync(v => v.UserId == userId && v.LibraryKey == def.Key && v.Kind == def.Kind && v.Unit == def.Unit))?.Value;
        return null;
    }

    private async Task BuildBoard()
    {
        var places = await db.Places.ToListAsync();
        var scope = BoardScope.ForPlace(Def, Place, Places.CitiesIn(places, Place.Id));
        var board = await Boards.Build(db, Stat, scope, new BoardViewer(visitor.UserId, null), null);
        Result = board.Result;
        Counted = Result.Mine is not null;
    }
}
