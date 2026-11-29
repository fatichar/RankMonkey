using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;

namespace RankMonkey.Web.Services;

public static class SignInCompletion
{
    public static string SafeReturnUrl(string? url) =>
        !string.IsNullOrEmpty(url) && url[0] == '/' && !url.StartsWith("//") && !url.StartsWith("/\\")
        && !url.Any(char.IsControl) ? url : "/";

    public static async Task AttachGuestAsync(AppDb db, string device, string userId, string? email, string? name,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var now = DateTime.UtcNow;
        var user = await db.Users.FindAsync([userId], cancellationToken);
        if (user is null)
        {
            user = new User { Id = userId, CreatedAt = now };
            db.Users.Add(user);
        }
        user.Email = email;
        user.Name = name;

        var alreadyIn = await db.Members.Where(m => m.UserId == userId)
            .Select(m => m.GroupId).ToListAsync(cancellationToken);
        var guestMembers = await db.Members.Where(m => m.DeviceId == device && m.UserId == null)
            .ToListAsync(cancellationToken);
        foreach (var member in guestMembers.Where(m => !alreadyIn.Contains(m.GroupId)))
            member.UserId = userId;

        var guestGroups = await db.Groups.Where(g => g.OwnerDeviceId == device && g.OwnerUserId == null)
            .ToListAsync(cancellationToken);
        foreach (var group in guestGroups)
            group.OwnerUserId = userId;

        db.Events.Add(new Event { Name = "signin", DeviceId = device, At = now });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
