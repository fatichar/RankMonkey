using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.IdentityModel.JsonWebTokens;
using RankMonkey.Web.Data;
using RankMonkey.Web.Services;

namespace RankMonkey.Web.Pages;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class GoogleSignInModel(AuthFlags flags, AppDb db, Visitor visitor) : PageModel
{
    public FirebaseGoogle Config => flags.Firebase!;
    public string ReturnUrl { get; private set; } = "/";

    public IActionResult OnGet(string? returnUrl)
    {
        if (flags.Firebase is null) return NotFound();

        ReturnUrl = SignInCompletion.SafeReturnUrl(returnUrl);
        return visitor.IsSignedIn ? LocalRedirect(ReturnUrl) : Page();
    }

    public async Task<IActionResult> OnPostAsync(string? returnUrl, CancellationToken cancellationToken)
    {
        if (flags.Firebase is null) return NotFound();

        var auth = await HttpContext.AuthenticateAsync(FirebaseGoogle.Scheme);
        // Verify the signed Google provider identity before reusing the same user IDs as direct Google OAuth.
        var token = HttpContext.Features.Get<FirebaseTokenFeature>()?.Token;
        if (auth.Principal is not { } principal || !auth.Succeeded ||
            token is null || GetGoogleUserId(token) is not { } userId)
            return Unauthorized();

        var email = principal.FindFirstValue("email");
        var name = principal.FindFirstValue("name");
        var identity = new ClaimsIdentity(CookieAuthenticationDefaults.AuthenticationScheme);
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, userId));
        if (!string.IsNullOrEmpty(email)) identity.AddClaim(new Claim(ClaimTypes.Email, email));
        if (!string.IsNullOrEmpty(name)) identity.AddClaim(new Claim(ClaimTypes.Name, name));

        await SignInCompletion.AttachGuestAsync(db, visitor.DeviceId, userId, email, name, cancellationToken);
        await HttpContext.SignInAsync(new ClaimsPrincipal(identity));
        return new JsonResult(new { returnUrl = SignInCompletion.SafeReturnUrl(returnUrl) });
    }

    private static string? GetGoogleUserId(JsonWebToken token)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (token.Subject is not { Length: > 0 and <= 128 } ||
            !token.TryGetPayloadValue<long>("iat", out var issuedAt) || issuedAt > now ||
            !token.TryGetPayloadValue<long>("auth_time", out var authenticatedAt) || authenticatedAt > now ||
            !token.TryGetPayloadValue<JsonElement>("firebase", out var firebase) ||
            firebase.ValueKind != JsonValueKind.Object ||
            !firebase.TryGetProperty("sign_in_provider", out var provider) ||
            provider.ValueKind != JsonValueKind.String || provider.GetString() != "google.com" ||
            !firebase.TryGetProperty("identities", out var identities) || identities.ValueKind != JsonValueKind.Object ||
            !identities.TryGetProperty("google.com", out var google) ||
            google.ValueKind != JsonValueKind.Array || google.GetArrayLength() != 1 ||
            google[0].ValueKind != JsonValueKind.String)
            return null;

        return google[0].GetString() is { Length: > 0 } userId ? userId : null;
    }
}
