using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RankMonkey.Shared.Models;
using Microsoft.AspNetCore.Authentication.Google;
using AuthenticationService = RankMonkey.Services.AuthenticationService;
using Microsoft.AspNetCore.Authentication.Cookies;
using RankMonkey.Services;

namespace RankMonkey.Controllers;

[Route("api/auth")]
[ApiController]
public class AuthController(AuthenticationService authService) : ControllerBase
{
    [HttpGet("login")]
    public IActionResult GetGoogleRedirect()
    {
        var properties = new AuthenticationProperties
        {
            RedirectUri = "/api/auth/signin-google",  // Updated to match CallbackPath
            AllowRefresh = true
        };

        return Challenge(properties, GoogleDefaults.AuthenticationScheme);
    }

    [HttpGet("signin-google")]
    [AllowAnonymous]
    public async Task<IActionResult> LoginWithGoogleAsync()
    {
        try
        {
            var loginResult = await authService.LoginAsync(HttpContext, AuthType.Google);
            if (loginResult.IsFailure)
            {
                return RedirectToAction("LoginFailed", "Auth");
            }

            // Set the JWT token in a cookie or header for client-side storage
            // For example, using a cookie:
            Response.Cookies.Append("jwt_token", loginResult.Payload.Token, new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Strict,
                Path = "/",
                Expires = DateTimeOffset.UtcNow.AddDays(1)
            });


            return Redirect("/");
        }
        catch (Exception ex)
        {
            return RedirectToAction("LoginFailed", "Auth");
        }
    }

    [HttpPost("login/guest")]
    public IActionResult LoginAsGuest()
    {
        var loginResult = authService.LoginAsGuest();
        if (loginResult.IsFailure)
            return Unauthorized();

        return Ok(loginResult.Payload);
    }

    [Authorize]
    [HttpGet("logout")]
    public Task<IActionResult> Logout()
    {
        Response.Cookies.Delete("jwt_token", new CookieOptions
        {
            Path = "/", // Ensure this matches the path used when setting the cookie
            Secure = true, // Match the Secure flag used when setting the cookie
            HttpOnly = true, // Match the HttpOnly flag
            SameSite = SameSiteMode.Strict // Match the SameSite setting
        });
        return Task.FromResult<IActionResult>(Redirect("/"));
    }

    public IActionResult LoginFailed()
    {
        return BadRequest("Login failed");
    }
}