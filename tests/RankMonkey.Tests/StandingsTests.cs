using RankMonkey.Web.Data;
using RankMonkey.Web.Domain;
using RankMonkey.Web.Services;

namespace RankMonkey.Tests;

public class StandingsTests
{
    private static readonly Stat Plank = new() { Id = 7, Name = "Longest plank", Kind = ValueKind.Duration, Direction = Direction.HigherIsBetter };

    private static Answer A(int member, double value, int stat = 7) => new() { MemberId = member, StatId = stat, Value = value };

    private static readonly Dictionary<int, string> Names = new() { [1] = "Meera", [2] = "Priya", [3] = "You", [4] = "Arjun" };

    [Fact]
    public void Builds_rows_in_rank_order_and_finds_the_rival()
    {
        var r = Standings.For(Plank, [A(1, 240), A(2, 190), A(3, 150), A(4, 105), A(2, 999, stat: 8)], Names, myMemberId: 3);

        Assert.Equal(["Meera", "Priya", "You", "Arjun"], r.Rows.Select(x => x.Nickname));
        Assert.Equal("2:30", r.Rows[2].Value);
        Assert.True(r.Rows[2].IsMe);
        Assert.Equal(3, r.Mine!.Rank);
        Assert.Equal("Priya", r.Rival!.Nickname);
        Assert.Equal(1.0 / 3, r.BeatenShare, 3);
    }

    [Fact]
    public void Answers_from_removed_members_are_ignored()
    {
        var r = Standings.For(Plank, [A(1, 240), A(99, 500)], Names, myMemberId: 1);
        Assert.Single(r.Rows);
        Assert.Equal(1, r.Mine!.Rank);
        Assert.Equal(1, r.BeatenShare);
    }

    [Fact]
    public void Someone_who_has_not_answered_has_no_standing()
    {
        var r = Standings.For(Plank, [A(1, 240)], Names, myMemberId: 2);
        Assert.Null(r.Mine);
        Assert.Null(r.Rival);
        Assert.Equal(0, r.BeatenShare);
    }

    [Fact]
    public void Categories_follow_the_library_order_with_custom_last()
    {
        Stat S(string cat, int pos) => new() { Category = cat, Position = pos };
        var order = Standings.ByCategory([S("Your own", 0), S("Vegan life", 1), S("Fitness", 2), S("Activism", 3)]).Select(g => g.Key);
        Assert.Equal(["Fitness", "Activism", "Vegan life", "Your own"], order);
    }

    [Theory]
    [InlineData("Pune Vegans", "PV")]
    [InlineData("priya", "P")]
    [InlineData("  ", "?")]
    public void Initials(string name, string expected) => Assert.Equal(expected, Avatar.Initials(name));
}
