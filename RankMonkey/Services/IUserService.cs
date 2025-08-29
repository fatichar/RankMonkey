using RankMonkey.Shared.Models;

namespace RankMonkey.Services
{
    public interface IUserService
    {
        Task CreateOrUpdateUserAsync(string email);
        Task<UserDto?> CreateUserAsync(CreateUserRequest userDto);
        Task<UserDto?> GetByExternalIdAsync(string subject);
        Task<Result<UserDto>> UpdateUserAsync(UpdateUserRequest updateRequest);
    }
}