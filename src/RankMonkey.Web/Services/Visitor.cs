using System.Security.Claims;
using System.Security.Cryptography;
using RankMonkey.Web.Data;

namespace RankMonkey.Web.Services;

/// <summary>Whether Google sign-in is configured for this deployment.</summary>
public record AuthFlags(bool GoogleEnabled);

/// <summary>
/// Who is making this request: always a device (a random id in a cookie, so
/// guests can come back to their entry), and a user id when signed in.
/// </summary>
public class Visitor(IHttpContextAccessor accessor)
{
    public const string CookieName = "rm_device";
    private const string ItemKey = "rm_device";

    private HttpContext Http => accessor.HttpContext!;

    public string DeviceId => (string)Http.Items[ItemKey]!;
    public string? UserId => Http.User.FindFirstValue(ClaimTypes.NameIdentifier);
    public bool IsSignedIn => UserId != null;

    public bool Owns(Entry e) => (UserId != null && e.UserId == UserId) || e.DeviceId == DeviceId;
    public bool Owns(Board b) => (UserId != null && b.OwnerUserId == UserId) || b.OwnerDeviceId == DeviceId;

    /// <summary>Link previews and crawlers fetch pages too; they should not count as people.</summary>
    public bool LooksLikeBot
    {
        get
        {
            var ua = Http.Request.Headers.UserAgent.ToString();
            if (ua.Length == 0) return true;
            string[] marks = ["bot", "crawler", "spider", "preview", "whatsapp", "facebookexternalhit", "slurp", "curl"];
            return marks.Any(m => ua.Contains(m, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>Middleware: make sure every request carries a device id.</summary>
    public static Task EnsureDevice(HttpContext ctx, RequestDelegate next)
    {
        var id = ctx.Request.Cookies[CookieName];
        if (id is not { Length: 32 } || !id.All(char.IsAsciiHexDigit))
        {
            id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            ctx.Response.Cookies.Append(CookieName, id, new CookieOptions
            {
                HttpOnly = true,
                IsEssential = true,
                SameSite = SameSiteMode.Lax,
                Secure = ctx.Request.IsHttps,
                MaxAge = TimeSpan.FromDays(365),
            });
        }
        ctx.Items[ItemKey] = id;
        return next(ctx);
    }

    public static string NewCode(int length) =>
        RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", length);
}
