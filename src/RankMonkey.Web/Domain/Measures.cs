namespace RankMonkey.Web.Domain;

/// <summary>A unit a custom stat can be measured in. <see cref="Unit"/> is what boards show after the number.</summary>
public record UnitDef(string Key, string Label, ValueKind Kind, string Unit);

/// <summary>What kind of thing a custom stat measures, and the units it can be given in.</summary>
public record MeasureDef(string Key, string Label, IReadOnlyList<UnitDef> Units);

/// <summary>The fixed choices for custom stats, so people pick a unit instead of typing one.</summary>
public static class Measures
{
    public static readonly IReadOnlyList<MeasureDef> All =
    [
        new("count", "Count", [
            new("count", "Just a number", ValueKind.Whole, ""),
            new("count:times", "times", ValueKind.Whole, "times"),
            new("count:people", "people", ValueKind.Whole, "people"),
            new("count:items", "items", ValueKind.Whole, "items"),
            new("count:steps", "steps", ValueKind.Whole, "steps"),
            new("count:pages", "pages", ValueKind.Whole, "pages"),
            new("count:sessions", "sessions", ValueKind.Whole, "sessions"),
        ]),
        new("time", "Time", [
            new("time:clock", "min:sec (stopwatch)", ValueKind.Duration, ""),
            new("time:sec", "seconds", ValueKind.Decimal, "sec"),
            new("time:min", "minutes", ValueKind.Decimal, "min"),
            new("time:hours", "hours", ValueKind.Decimal, "hours"),
            new("time:days", "days", ValueKind.Decimal, "days"),
            new("time:years", "years", ValueKind.Decimal, "years"),
        ]),
        new("distance", "Distance", [
            new("distance:m", "metres", ValueKind.Decimal, "m"),
            new("distance:km", "kilometres", ValueKind.Decimal, "km"),
            new("distance:mi", "miles", ValueKind.Decimal, "mi"),
        ]),
        new("length", "Length", [
            new("length:cm", "centimetres", ValueKind.Decimal, "cm"),
            new("length:m", "metres", ValueKind.Decimal, "m"),
            new("length:in", "inches", ValueKind.Decimal, "in"),
            new("length:ft", "feet", ValueKind.Decimal, "ft"),
        ]),
        new("weight", "Weight", [
            new("weight:kg", "kilograms", ValueKind.Decimal, "kg"),
            new("weight:lb", "pounds", ValueKind.Decimal, "lb"),
        ]),
        new("score", "Score", [
            new("score:points", "points", ValueKind.Decimal, "points"),
            new("score:percent", "percent", ValueKind.Decimal, "%"),
            new("score:rating", "rating out of 10", ValueKind.Decimal, "/10"),
        ]),
    ];

    public const string DefaultMeasure = "count";
    public const string DefaultUnit = "count";

    /// <summary>Whether a stored stat's unit is one of the catalog's, so it needs no attention.</summary>
    public static bool IsCatalogUnit(string unit) => All.Any(m => m.Units.Any(u => u.Unit == unit));

    /// <summary>The unit, only if it belongs to the measure.</summary>
    public static UnitDef? Find(string? measureKey, string? unitKey) =>
        All.FirstOrDefault(m => m.Key == measureKey)?.Units.FirstOrDefault(u => u.Key == unitKey);
}
