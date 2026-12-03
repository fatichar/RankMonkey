using RankMonkey.Web.Domain;
using RankMonkey.Web.Services;

namespace RankMonkey.Tests;

public class StatPickerTests
{
    private static (List<RankMonkey.Web.Data.Stat> Stats, string? Error) Custom(string? measure, string? unit) =>
        StatPicker.Build([], "Laps swum", measure, unit, Direction.HigherIsBetter, [], 0, 0, DateTime.UtcNow);

    [Fact]
    public void Custom_stat_takes_kind_and_unit_from_the_picked_unit()
    {
        var (stats, error) = Custom("distance", "distance:km");
        Assert.Null(error);
        var stat = Assert.Single(stats);
        Assert.Equal(ValueKind.Decimal, stat.Kind);
        Assert.Equal("km", stat.Unit);
    }

    [Fact]
    public void Stopwatch_time_is_a_duration()
    {
        var stat = Assert.Single(Custom("time", "time:clock").Stats);
        Assert.Equal(ValueKind.Duration, stat.Kind);
        Assert.Equal("", stat.Unit);
    }

    [Fact]
    public void Missing_choices_default_to_a_plain_count()
    {
        var stat = Assert.Single(Custom(null, null).Stats);
        Assert.Equal(ValueKind.Whole, stat.Kind);
        Assert.Equal("", stat.Unit);
    }

    [Theory]
    [InlineData("count", "books")]
    [InlineData("weight", "distance:km")]
    [InlineData("volume", "count")]
    public void Typed_or_mismatched_units_are_rejected(string measure, string unit)
    {
        var (stats, error) = Custom(measure, unit);
        Assert.Empty(stats);
        Assert.NotNull(error);
    }

    [Fact]
    public void Unit_keys_are_unique_and_fit_the_stored_column()
    {
        var units = Measures.All.SelectMany(m => m.Units).ToList();
        Assert.Equal(units.Count, units.Select(u => u.Key).Distinct().Count());
        Assert.All(units, u => Assert.True(u.Unit.Length <= 16));
    }
}
