using RankMonkey.Web.Data;
using RankMonkey.Web.Services;

namespace RankMonkey.Tests;

public class InviteTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private static Invitation Existing(InvitationStatus status, int respondedDaysAgo = 0) =>
        new() { Status = status, RespondedAt = status == InvitationStatus.Declined ? Now.AddDays(-respondedDaysAgo) : null };

    [Fact]
    public void An_invitation_goes_out_when_every_rule_is_met() =>
        Assert.Equal(InviteResult.Sent, Invites.Decide(true, false, false, false, null, 0, Now));

    [Fact]
    public void Only_followers_can_invite_and_nobody_invites_themselves()
    {
        Assert.Equal(InviteResult.NotAFollower, Invites.Decide(false, false, false, false, null, 0, Now));
        Assert.Equal(InviteResult.Self, Invites.Decide(true, true, false, false, null, 0, Now));
    }

    [Fact]
    public void A_person_gets_at_most_one_invitation_per_group_whoever_sends_it()
    {
        Assert.Equal(InviteResult.AlreadyInvited, Invites.Decide(true, false, false, false, Existing(InvitationStatus.Pending), 0, Now));
        Assert.Equal(InviteResult.AlreadyInvited, Invites.Decide(true, false, false, false, Existing(InvitationStatus.Accepted), 0, Now));
    }

    [Theory]
    [InlineData(1, InviteResult.Cooldown)]
    [InlineData(89, InviteResult.Cooldown)]
    [InlineData(90, InviteResult.Sent)]
    [InlineData(200, InviteResult.Sent)]
    public void After_Not_now_the_group_waits_90_days(int daysAgo, InviteResult expected) =>
        Assert.Equal(expected, Invites.Decide(true, false, false, false, Existing(InvitationStatus.Declined, daysAgo), 0, Now));

    [Fact]
    public void Invitations_can_be_turned_off_and_followers_are_not_invited()
    {
        Assert.Equal(InviteResult.InviteesOff, Invites.Decide(true, false, false, true, null, 0, Now));
        Assert.Equal(InviteResult.AlreadyFollowing, Invites.Decide(true, false, true, false, null, 0, Now));
    }

    [Fact]
    public void Senders_have_a_daily_limit()
    {
        Assert.Equal(InviteResult.Sent, Invites.Decide(true, false, false, false, null, Invites.MaxPerDay - 1, Now));
        Assert.Equal(InviteResult.LimitReached, Invites.Decide(true, false, false, false, null, Invites.MaxPerDay, Now));
    }

    [Fact]
    public void The_sender_is_never_told_what_the_invited_person_controls()
    {
        Assert.True(Invites.ShowsAsSent(InviteResult.InviteesOff));
        Assert.True(Invites.ShowsAsSent(InviteResult.Cooldown));
        Assert.True(Invites.ShowsAsSent(InviteResult.AlreadyInvited));
        Assert.False(Invites.ShowsAsSent(InviteResult.LimitReached));
    }

    private static Visitor VisitorFor(string device, string? user) => new(new FakeAccessor(device, user));

    [Fact]
    public async Task Sending_enforces_the_limits_against_the_database()
    {
        using var t = new TestDb();
        var (group, stat) = t.Group("Root");
        var sender = t.Follow(group, "sender", "Asha");
        var visitor = VisitorFor(sender.DeviceId, "sender");

        for (var i = 0; i < Invites.MaxPerDay; i++)
        {
            t.User($"target{i}");
            Assert.Equal(InviteResult.Sent, await Invites.Send(t.Db, group, sender, visitor, $"target{i}", stat.Id, Now));
        }
        t.User("one-too-many");
        Assert.Equal(InviteResult.LimitReached, await Invites.Send(t.Db, group, sender, visitor, "one-too-many", stat.Id, Now));
        Assert.Equal(InviteResult.Sent, await Invites.Send(t.Db, group, sender, visitor, "one-too-many", stat.Id, Now.AddHours(25)));

        // A second sender can't invite someone who already has a pending invitation to this group.
        var other = t.Follow(group, "other", "Ben");
        Assert.Equal(InviteResult.AlreadyInvited, await Invites.Send(t.Db, group, other, VisitorFor(other.DeviceId, "other"), "target0", stat.Id, Now));

        // The invitation carries the sender's name and share code so a follow is credited to them.
        var stored = t.Db.Invitations.Single(i => i.ToUserId == "target0");
        Assert.Equal("Asha", stored.FromNickname);
        Assert.Equal(sender.ShareCode, stored.FromShareCode);
    }

    [Fact]
    public async Task Not_now_blocks_the_group_for_90_days_then_it_may_invite_again()
    {
        using var t = new TestDb();
        var (group, stat) = t.Group("Root");
        var sender = t.Follow(group, "sender");
        var visitor = VisitorFor(sender.DeviceId, "sender");
        t.User("target");

        Assert.Equal(InviteResult.Sent, await Invites.Send(t.Db, group, sender, visitor, "target", stat.Id, Now));
        var invitation = t.Db.Invitations.Single();
        invitation.Status = InvitationStatus.Declined;
        invitation.RespondedAt = Now;
        t.Db.SaveChanges();

        Assert.Equal(InviteResult.Cooldown, await Invites.Send(t.Db, group, sender, visitor, "target", stat.Id, Now.AddDays(60)));
        Assert.Equal(InviteResult.Sent, await Invites.Send(t.Db, group, sender, visitor, "target", stat.Id, Now.AddDays(91)));
        Assert.Single(t.Db.Invitations);
        Assert.Equal(InvitationStatus.Pending, t.Db.Invitations.Single().Status);
    }

    [Fact]
    public async Task People_who_turned_invitations_off_and_existing_followers_get_none()
    {
        using var t = new TestDb();
        var (group, stat) = t.Group("Root");
        var sender = t.Follow(group, "sender");
        var visitor = VisitorFor(sender.DeviceId, "sender");
        t.User("off").InvitesOff = true;
        t.Db.SaveChanges();
        t.User("already");
        t.Follow(group, "already");

        Assert.Equal(InviteResult.InviteesOff, await Invites.Send(t.Db, group, sender, visitor, "off", stat.Id, Now));
        Assert.Equal(InviteResult.AlreadyFollowing, await Invites.Send(t.Db, group, sender, visitor, "already", stat.Id, Now));
        Assert.Empty(t.Db.Invitations);
    }

    [Theory]
    [InlineData(1, 20, true)]   // 1st of 20: top 10% is the top 2
    [InlineData(2, 20, true)]
    [InlineData(3, 20, false)]
    [InlineData(7, 840, true)]  // the example in the proposal
    [InlineData(84, 840, true)]
    [InlineData(85, 840, false)]
    [InlineData(1, 19, false)]  // fewer than 20 answers: no suggestion
    public void The_follow_nudge_needs_the_top_10_percent_of_at_least_20_answers(int rank, int total, bool expected) =>
        Assert.Equal(expected, FollowNudge.Qualifies(rank, total));
}
