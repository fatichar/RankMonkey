using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Services;

namespace RankMonkey.Web.Pages;

/// <summary>Development only: pick a seeded person and see the app as them.</summary>
public class DevAsModel(AppDb db, Visitor visitor, IWebHostEnvironment env) : PageModel
{
    public record PersonRow(string DeviceId, string Name, int Groups, int Answers);
    public record PersonaRow(DevSeed.Persona Persona, List<string> Groups);

    public List<PersonaRow> Personas { get; private set; } = [];
    public List<PersonRow> Others { get; private set; } = [];
    public string CurrentDevice => visitor.DeviceId;
    public string? CurrentName { get; private set; }

    public async Task<IActionResult> OnGet()
    {
        if (!env.IsDevelopment()) return NotFound();

        var members = await db.Members
            .Join(db.Groups, m => m.GroupId, g => g.Id, (m, g) => new { m.DeviceId, m.Nickname, Group = g.Name, Answers = m.Answers.Count })
            .ToListAsync();
        var byDevice = members.GroupBy(m => m.DeviceId).ToDictionary(g => g.Key, g => g.ToList());

        Personas = DevSeed.Personas
            .Select(p => new PersonaRow(p, byDevice.GetValueOrDefault(p.DeviceId)?.Select(m => m.Group).OrderBy(n => n).ToList() ?? []))
            .ToList();

        var personaDevices = DevSeed.Personas.Select(p => p.DeviceId).ToHashSet();
        Others = byDevice
            .Where(kv => !personaDevices.Contains(kv.Key))
            .Select(kv => new PersonRow(kv.Key, kv.Value[0].Nickname, kv.Value.Count, kv.Value.Sum(m => m.Answers)))
            .OrderByDescending(p => p.Groups).ThenBy(p => p.Name)
            .Take(60)
            .ToList();

        CurrentName = byDevice.GetValueOrDefault(visitor.DeviceId)?.FirstOrDefault()?.Nickname;
        ViewData["Title"] = "Browse as";
        return Page();
    }
}
