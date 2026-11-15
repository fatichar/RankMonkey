using RankMonkey.Web.Domain;

namespace RankMonkey.Tests;

public class RankingTests
{
    private static (int, double)[] Values(params double[] v) => v.Select((x, i) => (i + 1, x)).ToArray();

    [Fact]
    public void Higher_is_better_puts_the_largest_first()
    {
        var r = Ranking.Rank(Values(10, 30, 20), Direction.HigherIsBetter);
        Assert.Equal(3, r[1].Rank);
        Assert.Equal(1, r[2].Rank);
        Assert.Equal(2, r[3].Rank);
        Assert.All(r.Values, s => Assert.Equal(3, s.Total));
    }

    [Fact]
    public void Lower_is_better_puts_the_smallest_first()
    {
        var r = Ranking.Rank(Values(1500, 1320, 1410), Direction.LowerIsBetter);
        Assert.Equal(3, r[1].Rank);
        Assert.Equal(1, r[2].Rank);
        Assert.Equal(2, r[3].Rank);
    }

    [Fact]
    public void Ties_share_a_rank_and_the_next_rank_is_skipped()
    {
        var r = Ranking.Rank(Values(50, 40, 40, 30), Direction.HigherIsBetter);
        Assert.Equal(1, r[1].Rank);
        Assert.Equal(2, r[2].Rank);
        Assert.Equal(2, r[3].Rank);
        Assert.Equal(4, r[4].Rank);
        Assert.Equal(1, r[2].TiedWith);
        Assert.Equal(0, r[1].TiedWith);
    }

    [Fact]
    public void Next_is_the_closest_entry_ahead_with_its_gap()
    {
        var r = Ranking.Rank(Values(1450, 1320, 1442), Direction.LowerIsBetter);
        Assert.Equal(3, r[1].NextEntryId);
        Assert.Equal(8, r[1].GapToNext);
        Assert.Null(r[2].NextEntryId);
        Assert.Null(r[2].GapToNext);
    }

    [Fact]
    public void A_tied_entry_is_not_treated_as_ahead()
    {
        var r = Ranking.Rank(Values(40, 40, 60), Direction.HigherIsBetter);
        Assert.Equal(3, r[1].NextEntryId);
        Assert.Equal(20, r[1].GapToNext);
    }

    [Fact]
    public void Beaten_count_excludes_ties_and_respects_direction()
    {
        var higher = Ranking.Rank(Values(50, 40, 40, 30), Direction.HigherIsBetter);
        Assert.Equal(3, higher[1].BeatenCount);
        Assert.Equal(1, higher[2].BeatenCount);
        Assert.Equal(0, higher[4].BeatenCount);

        var lower = Ranking.Rank(Values(1500, 1320, 1410), Direction.LowerIsBetter);
        Assert.Equal(2, lower[2].BeatenCount);
        Assert.Equal(0, lower[1].BeatenCount);
    }

    [Fact]
    public void A_single_entry_is_first_of_one()
    {
        var s = Ranking.Rank(Values(7), Direction.HigherIsBetter)[1];
        Assert.Equal((1, 1, 0, 0, 0), (s.Rank, s.Total, s.TiedWith, s.LowerCount, s.BeatenCount));
        Assert.Null(s.NextEntryId);
    }

    [Fact]
    public void Neutral_metrics_report_how_many_are_lower()
    {
        var r = Ranking.Rank(Values(2, 5, 5, 9), Direction.Neutral);
        Assert.Equal(0, r[1].LowerCount);
        Assert.Equal(1, r[2].LowerCount);
        Assert.Equal(3, r[4].LowerCount);
        Assert.Equal(1, r[3].TiedWith);
    }
}

public class ValueFormatTests
{
    [Theory]
    [InlineData("2:30", 150)]
    [InlineData("1:02:03", 3723)]
    [InlineData("25", 1500)]
    [InlineData("1.5", 90)]
    [InlineData(" 0:45 ", 45)]
    public void Durations_parse_to_seconds(string raw, double expected)
    {
        Assert.True(ValueFormat.TryParse(raw, ValueKind.Duration, out var v));
        Assert.Equal(expected, v);
    }

    [Theory]
    [InlineData("2:75")]
    [InlineData("1:2:3:4")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("-5")]
    [InlineData("2:-3")]
    public void Bad_durations_are_rejected(string raw) =>
        Assert.False(ValueFormat.TryParse(raw, ValueKind.Duration, out _));

    [Theory]
    [InlineData("42", true, 42)]
    [InlineData("1,200", true, 1200)]
    [InlineData("4.5", false, 0)]
    [InlineData("-3", false, 0)]
    [InlineData("NaN", false, 0)]
    public void Whole_numbers(string raw, bool ok, double expected)
    {
        Assert.Equal(ok, ValueFormat.TryParse(raw, ValueKind.Whole, out var v));
        if (ok) Assert.Equal(expected, v);
    }

    [Fact]
    public void Decimals_keep_two_places()
    {
        Assert.True(ValueFormat.TryParse("3.14159", ValueKind.Decimal, out var v));
        Assert.Equal(3.14, v);
    }

    [Theory]
    [InlineData(150, ValueKind.Duration, "", "2:30")]
    [InlineData(3723, ValueKind.Duration, "", "1:02:03")]
    [InlineData(1200, ValueKind.Whole, "steps", "1,200 steps")]
    [InlineData(4.5, ValueKind.Decimal, "years", "4.5 years")]
    [InlineData(7, ValueKind.Decimal, "", "7")]
    public void Display(double value, ValueKind kind, string unit, string expected) =>
        Assert.Equal(expected, ValueFormat.Display(value, kind, unit));

    [Theory]
    [InlineData(8, "8 sec")]
    [InlineData(95, "1:35")]
    public void Duration_gaps(double gap, string expected) =>
        Assert.Equal(expected, ValueFormat.Gap(gap, ValueKind.Duration, ""));

    [Theory]
    [InlineData(1, "1st")]
    [InlineData(2, "2nd")]
    [InlineData(3, "3rd")]
    [InlineData(4, "4th")]
    [InlineData(11, "11th")]
    [InlineData(12, "12th")]
    [InlineData(13, "13th")]
    [InlineData(21, "21st")]
    [InlineData(112, "112th")]
    public void Ordinals(int n, string expected) => Assert.Equal(expected, ValueFormat.Ordinal(n));

    [Fact]
    public void Every_library_metric_has_a_unique_key_and_sane_bounds()
    {
        Assert.Equal(MetricLibrary.All.Count, MetricLibrary.All.Select(m => m.Key).Distinct().Count());
        Assert.All(MetricLibrary.All, m =>
        {
            Assert.True(m.HardMin < m.HardMax);
            Assert.True(m.SoftMin is null || m.SoftMin >= m.HardMin);
            Assert.True(m.SoftMax is null || m.SoftMax <= m.HardMax);
        });
    }
}
