using RankMonkey.Web.Data;
using RankMonkey.Web.Domain;
using RankMonkey.Web.Services;

namespace RankMonkey.Tests;

/// <summary>How a parent group's ranking is built from the people who follow it and its approved child groups.</summary>
public class RollupTests
{
    [Fact]
    public async Task Approved_descendants_count_at_every_level_but_unapproved_links_and_what_hangs_off_them_do_not()
    {
        using var t = new TestDb();
        var (india, indiaStat) = t.Group("India");
        var (maha, _) = t.Group("Maharashtra", india);
        var (pune, _) = t.Group("Pune", maha);
        var (pending, _) = t.Group("Pending", pune, approved: false);
        var (underPending, _) = t.Group("Under pending", pending);
        var (other, _) = t.Group("Other root");

        Assert.Equal(new[] { india.Id, maha.Id, pune.Id }.Order(), (await Boards.SubtreeIds(t.Db, india.Id)).Order());
        Assert.Equal([pune.Id], await Boards.SubtreeIds(t.Db, pune.Id));
        Assert.Equal([pending.Id, underPending.Id], (await Boards.SubtreeIds(t.Db, pending.Id)).Order());
        Assert.DoesNotContain(pending.Id, await Boards.SubtreeIds(t.Db, india.Id));
        Assert.DoesNotContain(underPending.Id, await Boards.SubtreeIds(t.Db, india.Id));
        Assert.DoesNotContain(other.Id, await Boards.SubtreeIds(t.Db, india.Id));

        foreach (var (name, group, value) in new[] { ("a", pune, 100.0), ("b", maha, 110), ("c", india, 120), ("d", pending, 999), ("e", underPending, 998), ("f", other, 997) })
        {
            t.Follow(group, name);
            t.Value(name, value);
        }

        var board = await t.Board(india, indiaStat);
        Assert.Equal(3, board.Result.Answered);
        Assert.Equal(["2:00", "1:50", "1:40"], board.Result.Rows.Select(r => r.Value));
    }

    [Fact]
    public async Task A_person_counts_once_even_when_in_several_groups_of_the_tree()
    {
        using var t = new TestDb();
        var (root, rootStat) = t.Group("Root");
        var (left, _) = t.Group("Left", root);
        var (right, _) = t.Group("Right", root);
        t.Follow(root, "asha");
        t.Follow(left, "asha");
        t.Follow(right, "asha");
        t.Follow(left, "ben");
        t.Value("asha", 200);
        t.Value("ben", 100);

        var board = await t.Board(root, rootStat, viewerUser: "asha");
        Assert.Equal(2, board.Result.Answered);
        Assert.Equal(2, board.Result.Rows.Count);
        Assert.Equal(1, board.Result.Mine!.Rank);
    }

    [Fact]
    public async Task The_latest_value_wins_when_a_guest_answer_is_newer_than_the_saved_number_at_sign_in()
    {
        using var t = new TestDb();
        var (a, statA) = t.Group("A");
        var (b, statB) = t.Group("B");
        t.Follow(a, "asha");
        var inB = t.Follow(b, "asha");
        t.Value("asha", 100, at: new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        t.Answer(inB, statB, 180, at: new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));

        await PersonValues.Absorb(t.Db, "asha");
        Assert.Equal(180, t.Db.PersonValues.Single(v => v.UserId == "asha").Value);

        // An older answer doesn't replace a newer saved number.
        t.Answer(t.Follow(a, "asha2"), statA, 50, at: new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        await PersonValues.Absorb(t.Db, "asha2");
        Assert.Equal(50, t.Db.PersonValues.Single(v => v.UserId == "asha2").Value);
        Assert.Equal(180, t.Db.PersonValues.Single(v => v.UserId == "asha").Value);
    }

    [Fact]
    public async Task Guests_count_only_in_the_group_they_joined_and_custom_stats_never_count_beyond_their_group()
    {
        using var t = new TestDb();
        var (root, rootStat) = t.Group("Root");
        var (child, childStat) = t.Group("Child", root);
        var guestInRoot = t.Follow(root, null, "Root guest");
        var guestInChild = t.Follow(child, null, "Child guest");
        t.Answer(guestInRoot, rootStat, 60);
        t.Answer(guestInChild, childStat, 70);

        var board = await t.Board(root, rootStat, viewerMember: guestInRoot.Id);
        Assert.Equal(1, board.Result.Answered);
        Assert.Equal("Root guest", board.Result.Rows.Single().Nickname);

        // A custom stat is ranked from per-group answers only, and only inside its own group.
        var custom = new Stat { GroupId = root.Id, Name = "Puzzle night", Category = MetricLibrary.CustomCategory, Kind = ValueKind.Whole, Unit = "wins", Direction = Direction.HigherIsBetter, CreatedAt = DateTime.UtcNow };
        t.Db.Stats.Add(custom);
        t.Db.SaveChanges();
        var user = t.Follow(root, "asha");
        var childUser = t.Follow(child, "ben");
        var childCustom = new Stat { GroupId = child.Id, Name = "Puzzle night", Category = MetricLibrary.CustomCategory, Kind = ValueKind.Whole, Unit = "wins", Direction = Direction.HigherIsBetter, CreatedAt = DateTime.UtcNow };
        t.Db.Stats.Add(childCustom);
        t.Db.SaveChanges();
        t.Answer(user, custom, 3);
        t.Answer(childUser, childCustom, 9);
        t.Value("ben", 9);

        var customBoard = await t.Board(root, custom);
        Assert.Equal(1, customBoard.Result.Answered);
    }

    [Fact]
    public async Task Rank_total_and_neighbours_match_a_full_in_memory_ranking()
    {
        using var t = new TestDb();
        var (root, stat) = t.Group("Root", key: "run5k");
        var rng = new Random(7);
        var values = new Dictionary<string, double>();
        for (var i = 0; i < 60; i++)
        {
            var id = $"u{i}";
            t.Follow(root, id);
            values[id] = 900 + rng.Next(0, 40) * 30; // lots of ties
            t.Value(id, values[id], "run5k");
        }

        var all = Ranking.Rank(values.Keys.Select((id, i) => (i, values[id])).ToList(), stat.Direction);
        foreach (var me in new[] { "u0", "u17", "u59" })
        {
            var index = values.Keys.ToList().IndexOf(me);
            var expected = all[index];
            var actual = (await t.Board(root, stat, viewerUser: me, top: 5)).Result;
            Assert.Equal(60, actual.Answered);
            Assert.Equal(expected.Rank, actual.Mine!.Rank);
            Assert.Equal(expected.TiedWith, actual.Mine.TiedWith);
            Assert.Equal(expected.BeatenCount, actual.Mine.BeatenCount);
            Assert.Equal(expected.GapToNext, actual.Mine.GapToNext);
            Assert.Contains(actual.Rows, r => r.IsMe);
        }
    }

    [Fact]
    public async Task Only_the_top_rows_are_listed_but_the_total_is_true()
    {
        using var t = new TestDb();
        var (root, stat) = t.Group("Root");
        for (var i = 0; i < 30; i++)
        {
            t.Follow(root, $"u{i}");
            t.Value($"u{i}", 100 + i);
        }
        var result = (await t.Board(root, stat, viewerUser: "u0", top: 10)).Result;
        Assert.Equal(30, result.Answered);
        Assert.Equal(11, result.Rows.Count); // the top 10 and the viewer
        Assert.Equal(30, result.Mine!.Rank);
    }

    [Fact]
    public async Task People_who_do_not_follow_are_anonymous_unless_they_opted_in_and_a_child_group_is_never_named()
    {
        using var t = new TestDb();
        t.User("ben", "pune");
        t.User("cara", "mumbai", showName: true);
        t.User("dev");
        t.User("eve", "pune");
        var (root, stat) = t.Group("Root");
        var (child, _) = t.Group("Secret Child Club", root);
        t.Follow(root, "asha", "Asha");
        foreach (var u in new[] { "ben", "cara", "dev", "eve" }) t.Follow(child, u, $"{u}-nick");
        foreach (var (u, v) in new[] { ("asha", 150.0), ("ben", 140), ("cara", 130), ("dev", 120), ("eve", 110) }) t.Value(u, v);

        var result = await t.Board(root, stat, viewerUser: "asha");
        var names = result.Result.Rows.Select(r => r.Nickname).ToList();
        Assert.Equal(["Asha", "Member from Pune", "cara-nick", "Member", "Member from Pune"], names);
        Assert.Equal([false, true, false, true, true], result.Result.Rows.Select(r => r.Anonymous));
        Assert.DoesNotContain(names, n => n.Contains("Secret"));
        // The page learns who can be invited only for anonymous rows other than the viewer.
        Assert.Equal(3, result.AnonymousUsers.Count);
    }

    [Fact]
    public async Task The_location_filter_ranks_only_people_from_that_place()
    {
        using var t = new TestDb();
        t.User("a", "pune");
        t.User("b", "mumbai");
        t.User("c", "bengaluru");
        var (root, stat) = t.Group("Root");
        foreach (var u in new[] { "a", "b", "c" }) t.Follow(root, u);
        t.Value("a", 100);
        t.Value("b", 300);
        t.Value("c", 200);

        var places = t.Db.Places.ToList();
        var maharashtra = places.Single(p => p.Slug == "maharashtra");
        var ids = await Boards.SubtreeIds(t.Db, root.Id);
        var scope = BoardScope.ForGroup(stat, root.Id, ids, Places.CitiesIn(places, maharashtra.Id));
        var board = await Boards.Build(t.Db, stat, scope, new BoardViewer("a", null), root.Id);
        Assert.Equal(2, board.Result.Answered);
        Assert.Equal(2, board.Result.Mine!.Rank);
    }
}
