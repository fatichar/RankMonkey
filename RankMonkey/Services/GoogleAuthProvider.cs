using Microsoft.AspNetCore.Authentication;
using RankMonkey.Shared.Models;
using Microsoft.AspNetCore.Authentication.Cookies;
using System.Security.Claims;
using Google.Apis.Auth;

namespace RankMonkey.Services;

public class GoogleAuthProvider(
    IUserService userService,
    JwtService jwtService,
    ILogger<GoogleAuthProvider> logger) : IAuthProvider
{
    public AuthType AuthType => AuthType.Google;

    public async Task<Result<LoginResponse>> LoginAsync(HttpContext context)
    {
        var result = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (!result.Succeeded)
        {
            logger.LogError("Google authentication failed: {Failure}", result);
            return Result.Failure<LoginResponse>("Google authentication failed");
        }
        var googleId = result.Principal.FindFirst(ClaimTypes.NameIdentifier).Value;
        if (string.IsNullOrEmpty(googleId))
        {
            return Result.Failure<LoginResponse>("Google ID not found");
        }
        var email = result.Principal.FindFirst(ClaimTypes.Email).Value;
        var name = result.Principal.FindFirst(ClaimTypes.Name).Value;

        UserDto? user = await userService.GetByExternalIdAsync(googleId);
        if (user == null)
        {
            var userDto = new CreateUserRequest(name, email, AuthType, googleId);
            user = await userService.CreateUserAsync(userDto);
        }
        else
        {
            if (email != user.Email || name != user.Name)
            {
                var updateRequest = new UpdateUserRequest(user.Id, name, email);
                user = userService.UpdateUserAsync(updateRequest).Result.Payload;
            }
        }
        try
        {
            var jwt = jwtService.GenerateToken(user);
            return Result.Success(new LoginResponse(jwt));
        }
        catch (InvalidJwtException e)
        {
            logger.LogError(e, "Invalid jwt token: {user}", user);
        }

        return Result.Failure<LoginResponse>("Invalid token");
    }

    public Task LogoutAsync()
    {
        return Task.CompletedTask;
    }

    // region Private Methods
    // endregion Private Methods
}