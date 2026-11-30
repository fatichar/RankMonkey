using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Services;

namespace RankMonkey.Tests;

public class PlaceLimitTests
{
    private static Visitor VisitorFor(string device, string? user) => new(new FakeAccessor(device, user));

    private static async Task<Group> Limited(TestDb t, string slug)
    {
        var (group, _) = t.Group("Local runners");
        group.PlaceId = t.Db.Places.Single(p => p.Slug == slug).Id;
        await t.Db.SaveChangesAsync();
        return group;
    }

    [Fact]
    public void A_place_limit_lets_in_people_who_live_inside_it_and_the_admin()
    {
        using var t = new TestDb();
        var places = t.Db.Places.ToList();
        int Id(string s) => places.Single(p => p.Slug == s).Id;
        var pune = t.City("pune");

        Assert.Equal(PlaceLimit.Gate.Open, PlaceLimit.Decide(places, null, false, false, null));
        Assert.Equal(PlaceLimit.Gate.Open, PlaceLimit.Decide(places, Id("maharashtra"), false, true, pune));
        Assert.Equal(PlaceLimit.Gate.Open, PlaceLimit.Decide(places, Id("india"), false, true, t.City("bengaluru")));
        Assert.Equal(PlaceLimit.Gate.LivesElsewhere, PlaceLimit.Decide(places, pune, false, true, t.City("mumbai")));
        Assert.Equal(PlaceLimit.Gate.LivesElsewhere, PlaceLimit.Decide(places, Id("maharashtra"), false, true, t.City("bengaluru")));
        Assert.Equal(PlaceLimit.Gate.NeedsCity, PlaceLimit.Decide(places, pune, false, true, null));
        Assert.Equal(PlaceLimit.Gate.NeedsSignIn, PlaceLimit.Decide(places, pune, false, false, null));
        Assert.Equal(PlaceLimit.Gate.Open, PlaceLimit.Decide(places, pune, true, false, null));
    }

    [Fact]
    public async Task A_whole_state_or_country_can_be_picked()
    {
        using var t = new TestDb();
        var country = TestDb.Locations.CheckArea("FR", null, null)!;
        Assert.Null(country.State);
        var france = await Places.Resolve(t.Db, country);
        Assert.Equal((PlaceKind.Country, "FR"), (france.Kind, france.Code));

        var state = TestDb.Locations.StatesOf("IN").Single(s => s.Code == "KA");
        var karnataka = await Places.Resolve(t.Db, TestDb.Locations.CheckArea("IN", "KA", "")!);
        Assert.Equal((PlaceKind.State, "IN-KA", state.Name), (karnataka.Kind, karnataka.Code, karnataka.Name));
        Assert.Equal(t.City("bengaluru"), (await Places.Resolve(t.Db, TestDb.Locations.CheckArea("IN", "KA", "Bengaluru")!)).Id);

        Assert.Null(TestDb.Locations.CheckArea("IN", null, "Pune"));
        Assert.Null(TestDb.Locations.CheckArea("IN", "XX", null));
        Assert.Null(TestDb.Locations.CheckArea("ZZ", null, null));
    }

    [Fact]
    public async Task Following_a_limited_group_needs_a_home_inside_it()
    {
        using var t = new TestDb();
        var group = await Limited(t, "pune");
        t.User("local", "pune");
        t.User("away", "mumbai");
        t.User("nocity");

        Assert.Equal(FollowResult.OutsidePlace, await Following.FollowGroup(t.Db, VisitorFor("d-away", "away"), group, null));
        Assert.Equal(FollowResult.OutsidePlace, await Following.FollowGroup(t.Db, VisitorFor("d-nocity", "nocity"), group, null));
        Assert.Equal(FollowResult.OutsidePlace, await Following.FollowGroup(t.Db, VisitorFor("d-guest", null), group, null));
        Assert.Equal(FollowResult.Followed, await Following.FollowGroup(t.Db, VisitorFor("d-local", "local"), group, null));
        Assert.Equal(1, await t.Db.Members.CountAsync(m => m.GroupId == group.Id));
    }

    [Fact]
    public async Task Invitations_to_a_limited_group_only_reach_people_who_live_there_and_look_sent_either_way()
    {
        using var t = new TestDb();
        var group = await Limited(t, "maharashtra");
        var stat = group.Stats[0];
        t.User("sender", "pune");
        t.User("away", "bengaluru");
        t.User("local", "mumbai");
        var sender = t.Follow(group, "sender");
        var visitor = VisitorFor(sender.DeviceId, "sender");

        var away = await Invites.Send(t.Db, group, sender, visitor, "away", stat.Id, DateTime.UtcNow);
        Assert.Equal(InviteResult.OutsidePlace, away);
        Assert.True(Invites.ShowsAsSent(away));
        Assert.Equal(InviteResult.Sent, await Invites.Send(t.Db, group, sender, visitor, "local", stat.Id, DateTime.UtcNow));
        Assert.Equal(["local"], t.Db.Invitations.Select(i => i.ToUserId).ToList());
    }
}
