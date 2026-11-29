using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<Visitor>();
builder.Services.AddScoped<Discovery>();
builder.Services.AddDbContext<AppDb>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Default") ?? "Data Source=rankmonkey.db"));

// Google sign-in is optional: without credentials the app runs guest-only.
var google = builder.Configuration.GetSection("Authentication:Google");
var googleEnabled = !string.IsNullOrWhiteSpace(google["ClientId"]) && !string.IsNullOrWhiteSpace(google["ClientSecret"]);
builder.Services.AddSingleton(new AuthFlags(googleEnabled));

var auth = builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/signin";
        o.ExpireTimeSpan = TimeSpan.FromDays(90);
        o.SlidingExpiration = true;
    });
if (googleEnabled)
{
    auth.AddGoogle(o =>
    {
        o.ClientId = google["ClientId"]!;
        o.ClientSecret = google["ClientSecret"]!;
    });
}

// Basic abuse guard: cap how fast one address can submit.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        HttpMethods.IsPost(ctx.Request.Method)
            ? RateLimitPartition.GetFixedWindowLimiter(
                ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) })
            : RateLimitPartition.GetNoLimiter("read"));
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDb>();
    db.Database.Migrate();

    // dotnet run -- --seed : replace all groups with sample data (Development only).
    if (args.Contains("--seed"))
    {
        if (!app.Environment.IsDevelopment())
            throw new InvalidOperationException("--seed only runs in Development. It deletes every group.");
        await DevSeed.Run(db);
        app.Logger.LogInformation("Seeded sample data. Open /dev/as to browse as someone.");
    }
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.Use(Visitor.EnsureDevice);

app.MapRazorPages();

if (app.Environment.IsDevelopment())
{
    // Browse as any seeded person by switching this browser's device cookie.
    app.MapGet("/dev/as/{device}", async (string device, string? to, HttpContext ctx, AppDb db) =>
    {
        if (device.Length != 32 || !device.All(char.IsAsciiHexDigit)) return Results.BadRequest();
        await ctx.SignOutAsync();
        ctx.Response.Cookies.Append(Visitor.CookieName, device, new CookieOptions
        {
            HttpOnly = true, IsEssential = true, SameSite = SameSiteMode.Lax, MaxAge = TimeSpan.FromDays(365),
        });
        var persona = DevSeed.Personas.FirstOrDefault(p => p.DeviceId == device);
        var start = persona is null ? null : await DevSeed.StartUrl(db, persona);
        return Results.Redirect(SafeReturnUrl(to ?? start ?? "/"));
    });
}

static string SafeReturnUrl(string? url) =>
    !string.IsNullOrEmpty(url) && url.StartsWith('/') && !url.StartsWith("//") && !url.StartsWith("/\\") ? url : "/";

app.MapGet("/signin", (string? returnUrl, AuthFlags flags) =>
    flags.GoogleEnabled
        ? Results.Challenge(
            new AuthenticationProperties { RedirectUri = "/signin/done?returnUrl=" + Uri.EscapeDataString(SafeReturnUrl(returnUrl)) },
            [GoogleDefaults.AuthenticationScheme])
        : Results.Redirect("/"));

// After Google returns: remember the user and attach what this device did as a guest.
// Signing in never changes who can see an entry; it only makes it yours to keep.
app.MapGet("/signin/done", async (string? returnUrl, HttpContext ctx, AppDb db, Visitor visitor) =>
{
    var userId = visitor.UserId;
    if (userId is null) return Results.Redirect("/");

    var now = DateTime.UtcNow;
    var user = await db.Users.FindAsync(userId);
    if (user is null)
    {
        user = new User { Id = userId, CreatedAt = now };
        db.Users.Add(user);
    }
    user.Email = ctx.User.FindFirstValue(ClaimTypes.Email);
    user.Name = ctx.User.FindFirstValue(ClaimTypes.Name);

    var device = visitor.DeviceId;
    var alreadyIn = await db.Members.Where(m => m.UserId == userId).Select(m => m.GroupId).ToListAsync();
    var guestMembers = await db.Members.Where(m => m.DeviceId == device && m.UserId == null).ToListAsync();
    foreach (var member in guestMembers.Where(m => !alreadyIn.Contains(m.GroupId)))
        member.UserId = userId;

    var guestGroups = await db.Groups.Where(g => g.OwnerDeviceId == device && g.OwnerUserId == null).ToListAsync();
    foreach (var group in guestGroups)
        group.OwnerUserId = userId;

    db.Events.Add(new Event { Name = "signin", DeviceId = device, At = now });
    await db.SaveChangesAsync();
    return Results.Redirect(SafeReturnUrl(returnUrl));
});

// Client-side events: share-button clicks and the install prompt.
string[] clientEvents = ["share_whatsapp", "share_copy", "share_native", "install_prompt_shown", "install_accepted", "install_dismissed", "installed", "share_status", "story_saved"];
app.MapPost("/e", async (ClientEvent e, AppDb db, Visitor visitor) =>
{
    if (!clientEvents.Contains(e.Name)) return Results.BadRequest();
    int? groupId = null;
    if (!string.IsNullOrEmpty(e.Slug))
    {
        groupId = await db.Groups.Where(g => g.Slug == e.Slug).Select(g => (int?)g.Id).FirstOrDefaultAsync();
        if (groupId is null) return Results.NotFound();
    }
    var statId = groupId is null || e.StatId is null
        ? null
        : await db.Stats.Where(s => s.Id == e.StatId && s.GroupId == groupId).Select(s => (int?)s.Id).FirstOrDefaultAsync();
    db.Events.Add(new Event { Name = e.Name, GroupId = groupId, StatId = statId, DeviceId = visitor.DeviceId, At = DateTime.UtcNow });
    await db.SaveChangesAsync();
    return Results.NoContent();
});

app.Run();

record ClientEvent(string Name, string? Slug, int? StatId);

public partial class Program;
