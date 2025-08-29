using RankMonkey.Shared.Models;

namespace RankMonkey.Services;

public class AuthenticationService(IEnumerable<IAuthProvider> authServices, IServiceProvider serviceProvider)
{
    public async Task<Result<LoginResponse>> LoginAsync(HttpContext context, AuthType authType)
    {
        var authService = authServices.FirstOrDefault(x => x.AuthType == authType);
        if (authService == null)
        {
            throw new ArgumentException($"No auth service found for {authType}");
        }

        return await authService.LoginAsync(context);
    }

    public Result<LoginResponse> LoginAsGuest()
    {
        var guestAuthProvider = serviceProvider.GetService<GuestAuthProvider>();
        return guestAuthProvider?.Login() ?? throw new Exception("Guest auth provider not found");
    }
}