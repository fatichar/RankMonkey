using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using RankMonkey.Web.Services;

namespace RankMonkey.Web.Pages;

public class DiscoverModel(Discovery discovery) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }

    public List<Discovery.Card> Results { get; private set; } = [];
    public List<Discovery.Card> Suggested { get; private set; } = [];
    public List<Discovery.Card> Popular { get; private set; } = [];
    public bool Searched => !string.IsNullOrWhiteSpace(Q);

    public async Task OnGet()
    {
        ViewData["Title"] = "Find a group";
        if (Searched)
        {
            Q = Q!.Trim();
            if (Q.Length > 60) Q = Q[..60];
            Results = await discovery.Search(Q);
            return;
        }

        Suggested = await discovery.Suggested();
        var skip = Suggested.Select(s => s.Slug).ToHashSet();
        Popular = (await discovery.Popular(16)).Where(p => !skip.Contains(p.Slug)).ToList();
    }
}
