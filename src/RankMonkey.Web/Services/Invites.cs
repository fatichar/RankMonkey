using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Domain;
using Group = RankMonkey.Web.Data.Group;

namespace RankMonkey.Web.Services;

public enum InviteResult
{
    Sent, NotAFollower, Self, LimitReached, AlreadyFollowing, InviteesOff, AlreadyInvited, Cooldown, OutsidePlace,
}

/// <summary>
/// Invitations to follow a group, sent from an anonymous leaderboard row. The sender never learns who
/// is behind the row; the person invited sees who invited them.
/// </summary>
public static class Invites
{
    public const int MaxPerDay = 10;
    public static readonly TimeSpan DeclineCooldown = TimeSpan.FromDays(90);
    public const int ShownAtOnce = 3;

    /// <summary>
    /// The rules, in one place. One invitation per person per group at a time, whoever sends it;
    /// after "Not now" that group stays quiet for 90 days; people can turn invitations off; senders have a daily limit.
    /// </summary>
    public static InviteResult Decide(bool senderFollows, bool isSelf, bool targetFollows, bool targetInvitesOff,
        Invitation? existing, int sentInLastDay, DateTime now)
    {
        if (!senderFollows) return InviteResult.NotAFollower;
        if (isSelf) return InviteResult.Self;
        if (sentInLastDay >= MaxPerDay) return InviteResult.LimitReached;
        if (targetFollows) return InviteResult.AlreadyFollowing;
        if (targetInvitesOff) return InviteResult.InviteesOff;
        if (existing is not null)
        {
            if (existing.Status != InvitationStatus.Declined) return InviteResult.AlreadyInvited;
            if (existing.RespondedAt is { } at && now - at < DeclineCooldown) return InviteResult.Cooldown;
        }
        return InviteResult.Sent;
    }

    /// <summary>What the sender is told. Anything the invited person controls looks like success, so it reveals nothing about them.</summary>
    public static bool ShowsAsSent(InviteResult result) =>
        result is InviteResult.Sent or InviteResult.AlreadyInvited or InviteResult.InviteesOff or InviteResult.Cooldown or InviteResult.AlreadyFollowing
            or InviteResult.OutsidePlace;

    /// <summary>Sends an invitation if the rules allow it. The caller has checked that the target is counted on that board.</summary>
    public static async Task<InviteResult> Send(AppDb db, Group group, Member sender, Visitor visitor, string toUserId, int? statId,
        DateTime now, CancellationToken cancellationToken = default)
    {
        var target = await db.Users.FirstOrDefaultAsync(u => u.Id == toUserId, cancellationToken);
        var existing = await db.Invitations.FirstOrDefaultAsync(i => i.GroupId == group.Id && i.ToUserId == toUserId, cancellationToken);
        var targetFollows = await db.Members.AnyAsync(m => m.GroupId == group.Id && m.UserId == toUserId, cancellationToken);

        var since = now.AddDays(-1);
        var device = visitor.DeviceId;
        var user = visitor.UserId;
        var sentInLastDay = await db.Invitations.CountAsync(i => i.CreatedAt >= since
            && (i.FromDeviceId == device || (user != null && i.FromUserId == user)), cancellationToken);

        var result = Decide(true, visitor.UserId is not null && visitor.UserId == toUserId, targetFollows,
            target is null || target.InvitesOff, existing, sentInLastDay, now);
        if (result != InviteResult.Sent) return result;
        // A group limited to a place only invites people who live there; the sender isn't told why.
        if (group.PlaceId is not null &&
            PlaceLimit.Decide(await db.Places.ToListAsync(cancellationToken), group.PlaceId, false, true, target?.HomeCityId) != PlaceLimit.Gate.Open)
            return InviteResult.OutsidePlace;

        if (existing is null)
        {
            existing = new Invitation { GroupId = group.Id, ToUserId = toUserId };
            db.Invitations.Add(existing);
        }
        existing.StatId = statId;
        existing.FromDeviceId = visitor.DeviceId;
        existing.FromUserId = visitor.UserId;
        existing.FromNickname = sender.Nickname;
        existing.FromShareCode = sender.ShareCode;
        existing.CreatedAt = now;
        existing.Status = InvitationStatus.Pending;
        existing.RespondedAt = null;
        db.Events.Add(new Event { Name = "invite_sent", GroupId = group.Id, StatId = statId, DeviceId = visitor.DeviceId, At = now });
        await db.SaveChangesAsync(cancellationToken);
        return result;
    }

    /// <summary>User ids with a pending invitation to this group, so their rows read "Invitation sent".</summary>
    public static async Task<HashSet<string>> PendingTargets(AppDb db, int groupId, IReadOnlyCollection<string> userIds, CancellationToken cancellationToken = default) =>
        userIds.Count == 0
            ? []
            : (await db.Invitations.Where(i => i.GroupId == groupId && i.Status == InvitationStatus.Pending && userIds.Contains(i.ToUserId))
                .Select(i => i.ToUserId).ToListAsync(cancellationToken)).ToHashSet();

    public record Card(int Id, string GroupSlug, string GroupName, string FromNickname, string? Rank, bool RequiresApproval, PhotoRef? FromPhoto = null);

    /// <summary>Invitations waiting for this person, newest first, with their rank in the inviting group when they have one.</summary>
    public static async Task<List<Card>> CardsFor(AppDb db, string userId, CancellationToken cancellationToken = default)
    {
        var pending = await (
            from i in db.Invitations
            join g in db.Groups on i.GroupId equals g.Id
            where i.ToUserId == userId && i.Status == InvitationStatus.Pending
                  && !db.Members.Any(m => m.GroupId == g.Id && m.UserId == userId)
            orderby i.CreatedAt descending
            select new { i.Id, i.StatId, i.FromNickname, i.FromUserId, Group = g })
            .Take(ShownAtOnce).ToListAsync(cancellationToken);

        var photos = await Photos.For(db, pending.Where(p => p.FromUserId != null).Select(p => p.FromUserId!).Distinct().ToList(), cancellationToken);
        var cards = new List<Card>();
        foreach (var p in pending)
        {
            string? rank = null;
            var stat = p.StatId is { } sid ? await db.Stats.FirstOrDefaultAsync(s => s.Id == sid && s.GroupId == p.Group.Id, cancellationToken) : null;
            if (stat is not null)
            {
                var scope = BoardScope.ForGroup(stat, p.Group.Id, await Boards.SubtreeIds(db, p.Group.Id, cancellationToken));
                var measured = await Boards.Measure(db, scope, await Boards.FindMine(db, scope, new BoardViewer(userId, null), cancellationToken), cancellationToken);
                if (measured.Mine is { } m)
                    rank = $"You're {ValueFormat.Ordinal(m.Rank)} of {m.Total} for {stat.Name.ToLowerInvariant()} there.";
            }
            cards.Add(new Card(p.Id, p.Group.Slug, p.Group.Name, p.FromNickname, rank, p.Group.RequiresJoinApproval,
                p.FromUserId is { } sender ? photos.GetValueOrDefault(sender) : null));
        }
        return cards;
    }
}
