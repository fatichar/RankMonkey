namespace RankMonkey.Web.Domain;

public enum Direction { HigherIsBetter, LowerIsBetter, Neutral }

public enum ValueKind { Whole, Decimal, Duration }

/// <summary>
/// A metric people can be ranked on. Values are stored in a canonical form:
/// durations in seconds, everything else as the plain number.
/// Hard bounds reject an answer; soft bounds ask the person to confirm it.
/// </summary>
public record MetricDef(
    string Key,
    string Category,
    string Name,
    string Question,
    ValueKind Kind,
    string Unit,
    Direction Direction,
    double HardMin,
    double HardMax,
    double? SoftMin = null,
    double? SoftMax = null);

public static class MetricLibrary
{
    public const int MaxStatsPerGroup = 20;
    public const string CustomCategory = "Your own";

    public static readonly IReadOnlyList<string> Categories =
        ["Fitness", "Learning", "Hobbies", "Everyday", "Community", "Activism", "Vegan life", CustomCategory];

    public static readonly IReadOnlyList<MetricDef> Suggestions =
    [
        // Fitness
        new("pushups", "Fitness", "Push-ups in one go", "Most push-ups you can do without stopping?",
            ValueKind.Whole, "push-ups", Direction.HigherIsBetter, 0, 10_000, SoftMax: 120),
        new("squats", "Fitness", "Squats in one go", "Most bodyweight squats without stopping?",
            ValueKind.Whole, "squats", Direction.HigherIsBetter, 0, 20_000, SoftMax: 300),
        new("pullups", "Fitness", "Pull-ups in one go", "Most pull-ups you can do without stopping?",
            ValueKind.Whole, "pull-ups", Direction.HigherIsBetter, 0, 1_000, SoftMax: 40),
        new("plank", "Fitness", "Longest plank", "Longest plank you've held?",
            ValueKind.Duration, "", Direction.HigherIsBetter, 1, 36_000, SoftMax: 900),
        new("run5k", "Fitness", "5K best time", "Your fastest 5K?",
            ValueKind.Duration, "", Direction.LowerIsBetter, 12 * 60, 2 * 3600, SoftMin: 16 * 60),
        new("longestrun", "Fitness", "Longest run", "Longest distance you've run in one go?",
            ValueKind.Decimal, "km", Direction.HigherIsBetter, 0, 500, SoftMax: 60),
        new("steps", "Fitness", "Steps yesterday", "How many steps did you take yesterday?",
            ValueKind.Whole, "steps", Direction.HigherIsBetter, 0, 150_000, SoftMax: 40_000),
        new("workouts", "Fitness", "Workouts per week", "How many times do you work out in a typical week?",
            ValueKind.Whole, "a week", Direction.HigherIsBetter, 0, 21, SoftMax: 10),

        // Learning
        new("booksreadmonth", "Learning", "Books read this month", "How many books have you finished this month?",
            ValueKind.Whole, "books", Direction.HigherIsBetter, 0, 1_000, SoftMax: 40),
        new("studysessionsweek", "Learning", "Study sessions this week", "How many study sessions have you completed this week?",
            ValueKind.Whole, "sessions", Direction.HigherIsBetter, 0, 168, SoftMax: 28),
        new("practiceweek", "Learning", "Practice minutes this week", "How many minutes have you spent practicing a skill this week?",
            ValueKind.Whole, "min", Direction.HigherIsBetter, 0, 10_080, SoftMax: 2_100),

        // Hobbies
        new("recipesmonth", "Hobbies", "New recipes tried this month", "How many new recipes have you tried this month?",
            ValueKind.Whole, "recipes", Direction.HigherIsBetter, 0, 1_000, SoftMax: 60),
        new("puzzlebest", "Hobbies", "Fastest puzzle time", "What's your fastest time for the puzzle your group chose?",
            ValueKind.Duration, "", Direction.LowerIsBetter, 1, 86_400),
        new("creativeprojectsmonth", "Hobbies", "Creative projects finished this month", "How many creative projects have you finished this month?",
            ValueKind.Whole, "projects", Direction.HigherIsBetter, 0, 1_000, SoftMax: 50),

        // Everyday
        new("homemealsweek", "Everyday", "Meals cooked at home this week", "How many meals have you cooked at home this week?",
            ValueKind.Whole, "meals", Direction.HigherIsBetter, 0, 100, SoftMax: 28),
        new("outdoordaysweek", "Everyday", "Days spent outdoors this week", "On how many days this week have you spent time outdoors?",
            ValueKind.Whole, "days", Direction.HigherIsBetter, 0, 7),
        new("commuteminutes", "Everyday", "Usual commute time", "How many minutes does your usual one-way commute take?",
            ValueKind.Whole, "min", Direction.Neutral, 0, 1_440, SoftMax: 180),

        // Community
        new("volunteer", "Community", "Volunteer hours this month", "How many hours have you volunteered this month?",
            ValueKind.Decimal, "hours", Direction.HigherIsBetter, 0, 744, SoftMax: 120),
        new("communityeventsmonth", "Community", "Community events attended this month", "How many community events have you attended this month?",
            ValueKind.Whole, "events", Direction.HigherIsBetter, 0, 500, SoftMax: 30),
    ];

    // Older templates still resolve when copying groups, validating answers, or seeding development data.
    private static readonly MetricDef[] OlderTemplates =
    [
        // Vegan life
        new("yearsvegan", "Vegan life", "Years vegan", "How many years have you been vegan?",
            ValueKind.Decimal, "years", Direction.HigherIsBetter, 0, 100, SoftMax: 40),
        new("dishes", "Vegan life", "Vegan dishes you can cook", "How many vegan dishes can you cook without a recipe?",
            ValueKind.Whole, "dishes", Direction.HigherIsBetter, 0, 2_000, SoftMax: 150),
        new("restaurants", "Vegan life", "Vegan-friendly places tried", "How many vegan-friendly restaurants have you tried in your city?",
            ValueKind.Whole, "places", Direction.HigherIsBetter, 0, 5_000, SoftMax: 200),
        new("proteinq", "Vegan life", "\"Where do you get your protein?\"", "How many times were you asked about protein this month?",
            ValueKind.Whole, "times", Direction.Neutral, 0, 1_000, SoftMax: 60),
        new("chai", "Vegan life", "Cups of chai or coffee a day", "How many cups of chai or coffee do you drink a day?",
            ValueKind.Whole, "cups", Direction.Neutral, 0, 40, SoftMax: 12),

        // Activism
        new("helped", "Activism", "People you've helped go vegan", "How many people have you helped go vegan?",
            ValueKind.Whole, "people", Direction.HigherIsBetter, 0, 100_000, SoftMax: 50),
        new("outreach", "Activism", "Outreach events this year", "How many outreach events have you joined this year?",
            ValueKind.Whole, "events", Direction.HigherIsBetter, 0, 366, SoftMax: 100),
        new("conversations", "Activism", "Vegan conversations this month", "How many real conversations about veganism have you had this month?",
            ValueKind.Whole, "conversations", Direction.HigherIsBetter, 0, 5_000, SoftMax: 200),
    ];

    public static readonly IReadOnlyList<MetricDef> All = [.. Suggestions, .. OlderTemplates];

    private static readonly Dictionary<string, MetricDef> ByKey = All.ToDictionary(m => m.Key);

    public static MetricDef? Find(string? key) => key != null && ByKey.TryGetValue(key, out var m) ? m : null;

    /// <summary>Bounds for a board metric: the library's, or wide defaults for a custom metric.</summary>
    public static (double HardMin, double HardMax, double? SoftMin, double? SoftMax) BoundsFor(string? libraryKey)
    {
        var def = Find(libraryKey);
        return def is null
            ? (0, 1_000_000_000, null, null)
            : (def.HardMin, def.HardMax, def.SoftMin, def.SoftMax);
    }
}
