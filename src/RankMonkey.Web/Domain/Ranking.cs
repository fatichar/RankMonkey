namespace RankMonkey.Web.Domain;

/// <summary>
/// One entry's position on one metric.
/// Rank uses competition ranking (1, 2, 2, 4). For a neutral metric the rank is
/// only a display order (highest first); use <see cref="LowerCount"/> instead.
/// BeatenCount is how many entries this one is strictly better than.
/// </summary>
public record Standing(
    int EntryId,
    double Value,
    int Rank,
    int Total,
    int TiedWith,
    int LowerCount,
    int BeatenCount,
    int? NextEntryId,
    double? GapToNext);

public static class Ranking
{
    public static IReadOnlyDictionary<int, Standing> Rank(
        IReadOnlyCollection<(int EntryId, double Value)> values, Direction direction)
    {
        var lowerWins = direction == Direction.LowerIsBetter;
        bool Beats(double a, double b) => lowerWins ? a < b : a > b;

        var result = new Dictionary<int, Standing>(values.Count);
        foreach (var (id, value) in values)
        {
            var better = 0;
            var tied = -1; // do not count the entry itself
            var lower = 0;
            var beaten = 0;
            int? nextId = null;
            double? gap = null;

            foreach (var (otherId, other) in values)
            {
                if (other < value) lower++;
                if (other == value) tied++;
                if (Beats(value, other)) beaten++;
                if (!Beats(other, value)) continue;

                better++;
                var diff = Math.Abs(other - value);
                if (gap is null || diff < gap || (diff == gap && otherId < nextId))
                {
                    gap = diff;
                    nextId = otherId;
                }
            }

            result[id] = new Standing(id, value, better + 1, values.Count, tied, lower, beaten, nextId, gap);
        }
        return result;
    }
}
