using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Domain;
using RankMonkey.Web.Services;

namespace RankMonkey.Tests;

public class PlaceTests
{
    [Fact]
    public void A_city_belongs_to_a_state_and_a_country()
    {
        using var t = new TestDb();
        var places = t.Db.Places.ToList();
        var chain = Places.Chain(places, t.City("pune"));
        Assert.Equal(["Pune", "Maharashtra", "India"], chain.Select(p => p.Name));
        Assert.Equal([PlaceKind.City, PlaceKind.State, PlaceKind.Country], chain.Select(p => p.Kind));
        Assert.Equal("Pune, Maharashtra and India", Places.Say(chain));
        Assert.Empty(Places.Chain(places, null));
    }

    [Fact]
    public async Task Picking_a_city_again_reuses_its_places()
    {
        using var t = new TestDb();
        var before = t.Db.Places.Count();
        var again = await Places.Resolve(t.Db, TestDb.Locations.Check("IN", "MH", "pune")!);
        Assert.Equal(t.City("pune"), again.Id);
        Assert.Equal("IN-MH/Pune", again.Code);
        Assert.Equal(before, t.Db.Places.Count());
        Assert.Equal(1, t.Db.Places.Count(p => p.Kind == PlaceKind.Country));
    }

    [Fact]
    public async Task Places_outside_India_work_and_clashing_names_get_distinct_slugs()
    {
        using var t = new TestDb();
        // Aurangabad is in both Maharashtra and Bihar.
        var mh = await Places.Resolve(t.Db, TestDb.Locations.Check("IN", "MH", "Aurangabad")!);
        var br = await Places.Resolve(t.Db, TestDb.Locations.Check("IN", "BR", "Aurangabad")!);
        Assert.NotEqual(mh.Id, br.Id);
        Assert.Equal("aurangabad", mh.Slug);
        Assert.Equal("aurangabad-bihar", br.Slug);

        var state = TestDb.Locations.StatesOf("FR").First(s => s.Cities.Count > 0);
        var paris = await Places.Resolve(t.Db, TestDb.Locations.Check("fr", state.Code, state.Cities[0])!);
        var chain = Places.Chain(t.Db.Places.ToList(), paris.Id);
        Assert.Equal("France", chain[^1].Name);
        Assert.Equal(new HomePick("FR", state.Code, state.Cities[0]), HomePick.From(chain));
    }

    [Fact]
    public void Choices_not_in_the_list_are_refused()
    {
        Assert.Null(TestDb.Locations.Check("IN", "MH", "Atlantis"));
        Assert.Null(TestDb.Locations.Check("IN", "KA", "Pune"));
        Assert.Null(TestDb.Locations.Check("ZZ", "MH", "Pune"));
        Assert.Null(TestDb.Locations.Check("IN", null, "Pune"));
        Assert.Equal("Pune", TestDb.Locations.Check("in", "MH", " PUNE ")?.City);
    }

    [Fact]
    public async Task Choosing_a_home_city_respects_the_change_limit()
    {
        using var t = new TestDb();
        var user = t.User("mover");
        var now = DateTime.UtcNow;
        Assert.Equal(Places.HomeChoice.NotInList, await Places.ChooseHome(t.Db, TestDb.Locations, user, "IN", "MH", "Nowhere", now));
        Assert.Equal(Places.HomeChoice.Saved, await Places.ChooseHome(t.Db, TestDb.Locations, user, "IN", "MH", "Pune", now));
        Assert.Equal(t.City("pune"), user.HomeCityId);
        Assert.Equal(Places.HomeChoice.Unchanged, await Places.ChooseHome(t.Db, TestDb.Locations, user, "IN", "MH", "Pune", now));
        Assert.Equal(Places.HomeChoice.Saved, await Places.ChooseHome(t.Db, TestDb.Locations, user, "IN", "MH", "Mumbai", now));
        Assert.Equal(Places.HomeChoice.TooSoon, await Places.ChooseHome(t.Db, TestDb.Locations, user, "IN", "KA", "Bengaluru", now.AddDays(10)));
        Assert.Equal(t.City("mumbai"), user.HomeCityId);
        Assert.Equal(Places.HomeChoice.Saved, await Places.ChooseHome(t.Db, TestDb.Locations, user, "IN", "KA", "Bengaluru", now.AddDays(31)));
    }

    [Fact]
    public void People_can_follow_only_their_own_city_state_and_country()
    {
        using var t = new TestDb();
        var places = t.Db.Places.ToList();
        int Slug(string s) => places.Single(p => p.Slug == s).Id;
        var pune = t.City("pune");
        Assert.True(Places.CanFollow(places, pune, pune));
        Assert.True(Places.CanFollow(places, pune, Slug("maharashtra")));
        Assert.True(Places.CanFollow(places, pune, Slug("india")));
        Assert.False(Places.CanFollow(places, pune, t.City("mumbai")));
        Assert.False(Places.CanFollow(places, pune, Slug("karnataka")));
        Assert.False(Places.CanFollow(places, null, Slug("india")));
    }

    [Fact]
    public async Task Moving_drops_follows_outside_the_new_home_but_keeps_the_ones_inside_it()
    {
        using var t = new TestDb();
        var user = t.User("mover", "pune");
        var places = t.Db.Places.ToList();
        foreach (var slug in new[] { "pune", "maharashtra", "india" })
            t.Db.PlaceFollows.Add(new PlaceFollow { UserId = "mover", PlaceId = places.Single(p => p.Slug == slug).Id, CreatedAt = DateTime.UtcNow });
        await t.Db.SaveChangesAsync();

        Assert.Equal(Places.HomeChoice.Saved, await Places.ChooseHome(t.Db, TestDb.Locations, user, "IN", "KA", "Bengaluru", DateTime.UtcNow.AddDays(40)));
        var left = t.Db.PlaceFollows.Where(f => f.UserId == "mover").Join(t.Db.Places, f => f.PlaceId, p => p.Id, (f, p) => p.Slug).ToList();
        Assert.Equal(["india"], left);
    }

    [Fact]
    public void A_state_holds_its_cities_and_the_country_holds_all()
    {
        using var t = new TestDb();
        var places = t.Db.Places.ToList();
        var maharashtra = Places.CitiesIn(places, places.Single(p => p.Slug == "maharashtra").Id);
        Assert.Contains(t.City("pune"), maharashtra);
        Assert.Contains(t.City("mumbai"), maharashtra);
        Assert.DoesNotContain(t.City("bengaluru"), maharashtra);
        Assert.Equal([t.City("pune")], Places.CitiesIn(places, t.City("pune")));
        Assert.Equal(places.Count(p => p.Kind == PlaceKind.City), Places.CitiesIn(places, places.Single(p => p.Kind == PlaceKind.Country).Id).Count);
    }

    [Fact]
    public async Task Place_rankings_use_the_home_city_and_count_each_person_once()
    {
        using var t = new TestDb();
        t.User("a", "pune");
        t.User("b", "mumbai");
        t.User("c", "bengaluru");
        t.User("d", "pune", countInPlaces: false);
        t.User("nocity");
        foreach (var (u, v) in new[] { ("a", 100.0), ("b", 150), ("c", 200), ("d", 400), ("nocity", 500) }) t.Value(u, v);

        var places = t.Db.Places.ToList();
        var def = MetricLibrary.Find("plank")!;
        async Task<BoardResult> Board(string slug, string viewer)
        {
            var place = places.Single(p => p.Slug == slug);
            return await Boards.Build(t.Db, Boards.StatFor(def), BoardScope.ForPlace(def, place, Places.CitiesIn(places, place.Id)), new BoardViewer(viewer, null), null);
        }

        var pune = await Board("pune", "a");
        Assert.Equal(1, pune.Result.Answered);
        Assert.Equal(1, pune.Result.Mine!.Rank);

        var maharashtra = await Board("maharashtra", "a");
        Assert.Equal(2, maharashtra.Result.Answered);
        Assert.Equal(2, maharashtra.Result.Mine!.Rank);
        Assert.Equal(["Member from Mumbai", "Member from Pune"], maharashtra.Result.Rows.Select(r => r.Nickname));

        var india = await Board("india", "c");
        Assert.Equal(3, india.Result.Answered); // not the opt-out, not the person without a city
        Assert.Equal(1, india.Result.Mine!.Rank);

        Assert.Null((await Board("india", "d")).Result.Mine);
        var counts = await Boards.PlaceCounts(t.Db, Places.CitiesIn(places, places.Single(p => p.Slug == "maharashtra").Id));
        Assert.Equal(2, counts["plank"]);
    }

    [Fact]
    public async Task Place_followers_and_people_who_opt_in_are_named()
    {
        using var t = new TestDb();
        t.User("a", "pune");
        t.User("b", "pune", showName: true);
        t.User("c", "pune");
        t.Follow(t.Group("G").Group, "b", "Bee");
        t.Db.PlaceFollows.Add(new PlaceFollow { UserId = "c", PlaceId = t.City("pune"), CreatedAt = DateTime.UtcNow });
        t.Db.SaveChanges();
        foreach (var (u, v) in new[] { ("a", 100.0), ("b", 90), ("c", 80) }) t.Value(u, v);

        var places = t.Db.Places.ToList();
        var def = MetricLibrary.Find("plank")!;
        var pune = places.Single(p => p.Slug == "pune");
        var board = await Boards.Build(t.Db, Boards.StatFor(def), BoardScope.ForPlace(def, pune, [pune.Id]), new BoardViewer("a", null), null);
        Assert.Equal(["Member from Pune", "Bee", "c"], board.Result.Rows.Select(r => r.Nickname));
    }

    [Theory]
    [InlineData(null, null, 5, true)]
    [InlineData(1, null, 5, true)]
    [InlineData(1, 29, 5, false)]
    [InlineData(1, 30, 5, true)]
    [InlineData(1, 31, 5, true)]
    public void Home_city_changes_at_most_once_every_30_days(int? current, int? daysSinceChange, int newCity, bool allowed)
    {
        var now = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        DateTime? last = daysSinceChange is { } d ? now.AddDays(-d) : null;
        var result = Places.CheckCityChange(current, last, newCity, now);
        Assert.Equal(allowed, result == Places.CityChange.Allowed);
        if (!allowed) Assert.Equal(Places.CityChange.TooSoon, result);
    }

    [Fact]
    public void Choosing_the_same_city_is_a_no_op_and_the_first_choice_does_not_start_the_clock()
    {
        var now = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var user = new User { Id = "u" };

        Assert.Equal(Places.CityChange.Allowed, Places.SetHomeCity(user, 1, now));
        Assert.Equal(1, user.HomeCityId);
        Assert.Null(user.HomeCityChangedAt);

        Assert.Equal(Places.CityChange.Unchanged, Places.SetHomeCity(user, 1, now.AddDays(1)));

        Assert.Equal(Places.CityChange.Allowed, Places.SetHomeCity(user, 2, now.AddDays(2)));
        Assert.Equal(now.AddDays(2), user.HomeCityChangedAt);

        Assert.Equal(Places.CityChange.TooSoon, Places.SetHomeCity(user, 3, now.AddDays(20)));
        Assert.Equal(2, user.HomeCityId);
        Assert.Equal(Places.CityChange.Allowed, Places.SetHomeCity(user, 3, now.AddDays(33)));
        Assert.Equal(3, user.HomeCityId);
    }
}
