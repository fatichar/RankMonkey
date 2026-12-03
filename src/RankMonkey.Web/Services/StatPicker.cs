using RankMonkey.Web.Data;
using RankMonkey.Web.Domain;

namespace RankMonkey.Web.Services;

public record StatPickerModel(
    IReadOnlyCollection<string> Selected,
    IReadOnlyCollection<string> Existing,
    string? CustomName,
    string? CustomMeasure,
    string? CustomUnit,
    Direction CustomDirection);

/// <summary>Turns what was picked in the stat picker into new stats for a group.</summary>
public static class StatPicker
{
    /// <returns>The new stats, or an error message for the person.</returns>
    public static (List<Stat> Stats, string? Error) Build(
        IEnumerable<string> keys,
        string? customName,
        string? customMeasure,
        string? customUnit,
        Direction customDirection,
        IReadOnlyCollection<string> existingKeys,
        int existingCount,
        int firstPosition,
        DateTime now)
    {
        var stats = new List<Stat>();
        foreach (var def in keys.Distinct().Where(k => !existingKeys.Contains(k)).Select(MetricLibrary.Find).OfType<MetricDef>())
        {
            stats.Add(new Stat
            {
                LibraryKey = def.Key, Category = def.Category, Name = def.Name, Question = def.Question,
                Kind = def.Kind, Unit = def.Unit, Direction = def.Direction, CreatedAt = now,
            });
        }

        var custom = (customName ?? "").Trim();
        if (custom.Length > 0)
        {
            if (custom.Length > 60) return ([], "Keep your own stat under 60 characters.");
            if (Measures.Find(customMeasure ?? Measures.DefaultMeasure, customUnit ?? Measures.DefaultUnit) is not { } unit)
                return ([], "Pick what your stat measures and its unit from the lists.");
            stats.Add(new Stat
            {
                Category = MetricLibrary.CustomCategory, Name = custom, Question = custom,
                Kind = unit.Kind, Unit = unit.Unit,
                Direction = Enum.IsDefined(customDirection) ? customDirection : Direction.HigherIsBetter,
                CreatedAt = now,
            });
        }

        if (stats.Count == 0) return ([], "Pick at least one stat.");
        if (existingCount + stats.Count > MetricLibrary.MaxStatsPerGroup)
            return ([], $"A group can have up to {MetricLibrary.MaxStatsPerGroup} stats. Pick fewer.");

        for (var i = 0; i < stats.Count; i++) stats[i].Position = firstPosition + i;
        return (stats, null);
    }
}
