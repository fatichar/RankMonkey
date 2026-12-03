using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using RankMonkey.Web.Data;
using RankMonkey.Web.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<Visitor>();
builder.Services.AddScoped<Discovery>();
builder.Services.AddSingleton(LocationData.ForWebRoot(builder.Environment.WebRootPath));
builder.Services.AddSingleton<EventQueue>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<EventQueue>());
builder.Services.AddDbContext<AppDb>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Default") ?? "Data Source=rankmonkey.db"));

// Google sign-in is optional. A Firebase web configuration takes precedence.
var google = builder.Configuration.GetSection("Authentication:Google");
var googleEnabled = !string.IsNullOrWhiteSpace(google["ClientId"]) && !string.IsNullOrWhiteSpace(google["ClientSecret"]);
var firebaseConfig = builder.Configuration.GetSection("Authentication:Firebase");
var firebase = firebaseConfig["ApiKey"] is { Length: > 0 } apiKey &&
    firebaseConfig["AuthDomain"] is { Length: > 0 } authDomain &&
    firebaseConfig["ProjectId"] is { Length: > 0 } projectId
        ? new FirebaseGoogle(apiKey, authDomain, projectId)
        : null;
builder.Services.AddSingleton(new AuthFlags(googleEnabled, firebase));

var auth = builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/signin";
        o.ExpireTimeSpan = TimeSpan.FromDays(90);
        o.SlidingExpiration = true;
        // Without IsPersistent the cookie has no Expires and is dropped when the browser closes.
        o.Events.OnSigningIn = ctx =>
        {
            ctx.Properties.IsPersistent = true;
            return Task.CompletedTask;
        };
    });
if (googleEnabled)
{
    auth.AddGoogle(o =>
    {
        o.ClientId = google["ClientId"]!;
        o.ClientSecret = google["ClientSecret"]!;
    });
}
if (firebase is not null)
{
    var issuer = $"https://securetoken.google.com/{firebase.ProjectId}";
    auth.AddJwtBearer(FirebaseGoogle.Scheme, options =>
    {
        options.Authority = issuer;
        options.Audience = firebase.ProjectId;
        options.MapInboundClaims = false;
        options.SaveToken = false;
        options.TokenValidationParameters.ValidIssuer = issuer;
        options.TokenValidationParameters.ValidateIssuerSigningKey = true;
        options.TokenValidationParameters.ValidAlgorithms = [SecurityAlgorithms.RsaSha256];
        options.TokenValidationParameters.TryAllIssuerSigningKeys = false;
        options.TokenValidationParameters.ClockSkew = TimeSpan.Zero;
        options.Events.OnTokenValidated = context =>
        {
            if (context.SecurityToken is JsonWebToken token)
                context.HttpContext.Features.Set(new FirebaseTokenFeature(token));
            return Task.CompletedTask;
        };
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
        await DevSeed.Run(db, scope.ServiceProvider.GetRequiredService<LocationData>());
        app.Logger.LogInformation("Seeded sample data. Open /dev/as to browse as someone.");
    }
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.Use(RequestTiming.Measure);
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.Use(Visitor.EnsureDevice);

app.MapRazorPages();

// Profile photos. The key is random and changes with every upload, so the answer can be cached for good.
app.MapGet("/photo/{key}", async (string key, HttpContext ctx, AppDb db) =>
{
    if (key.Length != Photos.KeyLength || !key.All(char.IsAsciiLetterOrDigit)) return Results.NotFound();
    var photo = await (from u in db.Users
                       where u.PhotoKey == key
                       join p in db.UserPhotos on u.Id equals p.UserId
                       select new { p.Data, p.ContentType }).FirstOrDefaultAsync();
    if (photo is null) return Results.NotFound();
    ctx.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
    ctx.Response.Headers.XContentTypeOptions = "nosniff";
    return Results.File(photo.Data, photo.ContentType);
});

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

        // Seeded people with an account are signed in as that account, so their saved numbers and city apply.
        var account = await db.Users.FirstOrDefaultAsync(u => u.Id == DevSeed.UserIdFor(device));
        if (account is not null)
        {
            var identity = new ClaimsIdentity(CookieAuthenticationDefaults.AuthenticationScheme);
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, account.Id));
            if (account.Name is not null) identity.AddClaim(new Claim(ClaimTypes.Name, account.Name));
            await ctx.SignInAsync(new ClaimsPrincipal(identity));
        }
        var persona = DevSeed.Personas.FirstOrDefault(p => p.DeviceId == device);
        var start = persona is null ? null : await DevSeed.StartUrl(db, persona);
        return Results.Redirect(SignInCompletion.SafeReturnUrl(to ?? start ?? "/"));
    });
}

app.MapGet("/signin", (string? returnUrl, AuthFlags flags) =>
{
    var destination = SignInCompletion.SafeReturnUrl(returnUrl);
    if (flags.Firebase is not null)
        return Results.Redirect(QueryHelpers.AddQueryString("/signin/google", "returnUrl", destination));
    if (flags.GoogleOAuthEnabled)
        return Results.Challenge(
            new AuthenticationProperties { RedirectUri = QueryHelpers.AddQueryString("/signin/done", "returnUrl", destination) },
            [GoogleDefaults.AuthenticationScheme]);
    return Results.Redirect("/");
});

// After Google returns: remember the user and attach what this device did as a guest.
// Signing in never changes who can see an entry; it only makes it yours to keep.
app.MapGet("/signin/done", async (string? returnUrl, HttpContext ctx, AppDb db, Visitor visitor, AuthFlags flags) =>
{
    var userId = visitor.UserId;
    if (!flags.GoogleOAuthEnabled || userId is null) return Results.Redirect("/");

    await SignInCompletion.AttachGuestAsync(db, visitor.DeviceId, userId,
        ctx.User.FindFirstValue(ClaimTypes.Email), ctx.User.FindFirstValue(ClaimTypes.Name), ctx.RequestAborted);
    return Results.Redirect(SignInCompletion.SafeReturnUrl(returnUrl));
});

// Client-side events: share-button clicks and the install prompt.
string[] clientEvents = ["share_whatsapp", "share_copy", "share_native", "install_prompt_shown", "install_accepted", "install_dismissed", "installed", "share_status", "story_saved", "invite_picture_shared", "invite_picture_saved"];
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

RequestTiming.WarmUpAfterStart(app);
app.Run();

record ClientEvent(string Name, string? Slug, int? StatId);

public partial class Program;
