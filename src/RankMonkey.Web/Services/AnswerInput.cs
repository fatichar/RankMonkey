using RankMonkey.Web.Domain;

namespace RankMonkey.Web.Services;

/// <summary>Reads and checks a typed answer against a stat's kind and bounds.</summary>
public static class AnswerInput
{
    public record Check(double Value, string? Error, bool NeedsConfirm);

    public static Check Read(string input, ValueKind kind, string? libraryKey, bool confirmed)
    {
        if (!ValueFormat.TryParse(input, kind, out var value))
        {
            return new Check(0, kind == ValueKind.Duration
                ? "Enter minutes and seconds, like 2:30."
                : kind == ValueKind.Whole ? "Enter a whole number." : "Enter a number.", false);
        }

        var (hardMin, hardMax, softMin, softMax) = MetricLibrary.BoundsFor(libraryKey);
        if (value < hardMin || value > hardMax)
            return new Check(value, "That number doesn't look right. Check it and try again.", false);
        if ((value < softMin || value > softMax) && !confirmed)
            return new Check(value, null, true);
        return new Check(value, null, false);
    }
}
