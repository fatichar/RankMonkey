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
    scope.ServiceProvider.GetRequiredService<AppDb>().Database.Migrate();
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
    var alreadyOn = await db.Entries.Where(e => e.UserId == userId).Select(e => e.BoardId).ToListAsync();
    var guestEntries = await db.Entries.Where(e => e.DeviceId == device && e.UserId == null).ToListAsync();
    foreach (var entry in guestEntries.Where(e => !alreadyOn.Contains(e.BoardId)))
        entry.UserId = userId;

    var guestBoards = await db.Boards.Where(b => b.OwnerDeviceId == device && b.OwnerUserId == null).ToListAsync();
    foreach (var board in guestBoards)
        board.OwnerUserId = userId;

    db.Events.Add(new Event { Name = "signin", DeviceId = device, At = now });
    await db.SaveChangesAsync();
    return Results.Redirect(SafeReturnUrl(returnUrl));
});

// Share-button clicks, reported by the page.
string[] shareEvents = ["share_whatsapp", "share_copy", "share_native"];
app.MapPost("/e", async (ShareEvent e, AppDb db, Visitor visitor) =>
{
    if (!shareEvents.Contains(e.Name)) return Results.BadRequest();
    var boardId = await db.Boards.Where(b => b.Slug == e.Slug).Select(b => (int?)b.Id).FirstOrDefaultAsync();
    if (boardId is null) return Results.NotFound();
    db.Events.Add(new Event { Name = e.Name, BoardId = boardId, DeviceId = visitor.DeviceId, At = DateTime.UtcNow });
    await db.SaveChangesAsync();
    return Results.NoContent();
});

app.Run();

record ShareEvent(string Name, string Slug);

public partial class Program;
