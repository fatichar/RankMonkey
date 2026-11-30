using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using Group = RankMonkey.Web.Data.Group;

namespace RankMonkey.Web.Services;

public enum FollowResult { Followed, Requested, AlreadyFollowing, Failed, OutsidePlace }

/// <summary>Following a group is joining it: a Member row, or a join request when the admin approves new members.</summary>
public static class Following
{
    public static string? CleanVia(string? via) =>
        via is { Length: > 0 and <= 12 } && via.All(char.IsAsciiLetterOrDigit) ? via : null;

    /// <summary>The name this visitor used most recently, else their account name, else a placeholder.</summary>
    public static async Task<string> NicknameFor(AppDb db, Visitor visitor, CancellationToken cancellationToken = default)
    {
        var device = visitor.DeviceId;
        var user = visitor.UserId;
        var last = await db.Members
            .Where(m => m.DeviceId == device || (user != null && m.UserId == user))
            .OrderByDescending(m => m.JoinedAt)
            .Select(m => m.Nickname)
            .FirstOrDefaultAsync(cancellationToken);
        if (last is not null) return last;
        var name = visitor.DisplayName?.Trim();
        return string.IsNullOrEmpty(name) ? "Member" : name.Length <= 24 ? name : name[..24].TrimEnd();
    }

    public static async Task<FollowResult> FollowGroup(AppDb db, Visitor visitor, Group group, string? via, CancellationToken cancellationToken = default)
    {
        var members = await db.Members.Where(m => m.GroupId == group.Id).ToListAsync(cancellationToken);
        if (visitor.FindMember(members) is not null) return FollowResult.AlreadyFollowing;
        if (members.Any(m => m.DeviceId == visitor.DeviceId)) return FollowResult.Failed;
        if (!(await PlaceLimit.Check(db, visitor, group, cancellationToken)).IsOpen) return FollowResult.OutsidePlace;

        var now = DateTime.UtcNow;
        via = CleanVia(via);
        var nickname = await NicknameFor(db, visitor, cancellationToken);

        if (group.RequiresJoinApproval && !visitor.Owns(group))
        {
            if (!await JoinRequests.ForVisitor(db, group.Id, visitor).AnyAsync(cancellationToken))
            {
                db.JoinRequests.Add(new JoinRequest
                {
                    GroupId = group.Id, DeviceId = visitor.DeviceId, UserId = visitor.UserId,
                    Nickname = nickname, Via = via, RequestedAt = now,
                });
                await db.SaveChangesAsync(cancellationToken);
            }
            return FollowResult.Requested;
        }

        db.Members.Add(new Member
        {
            GroupId = group.Id, DeviceId = visitor.DeviceId, UserId = visitor.UserId, Nickname = nickname,
            ShareCode = Visitor.NewCode(6), Via = via, JoinedAt = now,
        });
        db.Events.Add(new Event { Name = "join", GroupId = group.Id, DeviceId = visitor.DeviceId, Via = via, At = now });
        await JoinRequests.ForVisitor(db, group.Id, visitor).ExecuteDeleteAsync(cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return FollowResult.Followed;
    }
}
