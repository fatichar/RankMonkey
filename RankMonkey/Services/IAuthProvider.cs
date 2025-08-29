using RankMonkey.Shared.Models;

namespace RankMonkey.Services;

public interface IAuthProvider
{
    AuthType AuthType { get; }
    Task<Result<LoginResponse>> LoginAsync(HttpContext context);
    Task LogoutAsync();
}