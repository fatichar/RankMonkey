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

        var memberGroups = alreadyIn.Concat(guestMembers.Select(m => m.GroupId)).ToHashSet();
        var requests = await db.JoinRequests
            .Where(r => r.UserId == userId || (r.DeviceId == device && r.UserId == null))
            .ToListAsync(cancellationToken);
        var accountRequests = requests.Where(r => r.UserId == userId).Select(r => r.GroupId).ToHashSet();
        foreach (var request in requests)
        {
            if (memberGroups.Contains(request.GroupId) || (request.UserId is null && accountRequests.Contains(request.GroupId)))
                db.JoinRequests.Remove(request);
            else if (request.UserId is null)
                request.UserId = userId;
        }

        var guestGroups = await db.Groups.Where(g => g.OwnerDeviceId == device && g.OwnerUserId == null)
            .ToListAsync(cancellationToken);
        foreach (var group in guestGroups)
            group.OwnerUserId = userId;

        db.Events.Add(new Event { Name = "signin", DeviceId = device, At = now });
        await db.SaveChangesAsync(cancellationToken);

        // What they answered as a guest becomes their saved numbers, counted wherever they belong.
        await PersonValues.Absorb(db, userId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
