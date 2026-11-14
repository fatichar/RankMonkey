using System.Globalization;

namespace RankMonkey.Web.Domain;

public static class ValueFormat
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>
    /// Parses what a person typed. Durations accept "m:ss", "h:mm:ss", or a plain
    /// number of minutes, and come back as seconds.
    /// </summary>
    public static bool TryParse(string? raw, ValueKind kind, out double value)
    {
        value = 0;
        raw = raw?.Trim().Replace(",", "");
        if (string.IsNullOrEmpty(raw)) return false;

        switch (kind)
        {
            case ValueKind.Duration:
                var parts = raw.Split(':');
                if (parts.Length == 1)
                {
                    if (!TryNumber(parts[0], out var minutes)) return false;
                    value = Math.Round(minutes * 60);
                    return true;
                }
                if (parts.Length > 3) return false;
                double total = 0;
                for (var i = 0; i < parts.Length; i++)
                {
                    if (!int.TryParse(parts[i], NumberStyles.None, Inv, out var n)) return false;
                    if (i > 0 && n > 59) return false;
                    total = total * 60 + n;
                }
                value = total;
                return true;

            case ValueKind.Whole:
                if (!TryNumber(raw, out var whole) || whole != Math.Floor(whole)) return false;
                value = whole;
                return true;

            default:
                if (!TryNumber(raw, out var dec)) return false;
                value = Math.Round(dec, 2);
                return true;
        }
    }

    private static bool TryNumber(string s, out double n) =>
        double.TryParse(s, NumberStyles.AllowDecimalPoint, Inv, out n) && double.IsFinite(n);

    /// <summary>The value as it goes back into an input box.</summary>
    public static string ForInput(double value, ValueKind kind) => kind switch
    {
        ValueKind.Duration => Clock(value),
        _ => value.ToString("0.##", Inv),
    };

    /// <summary>The value as shown on a board, with its unit.</summary>
    public static string Display(double value, ValueKind kind, string unit) => kind switch
    {
        ValueKind.Duration => Clock(value),
        _ => WithUnit(value.ToString("#,0.##", Inv), unit),
    };

    /// <summary>A difference between two values, e.g. "8 sec" or "3 push-ups".</summary>
    public static string Gap(double gap, ValueKind kind, string unit) => kind switch
    {
        ValueKind.Duration when gap < 60 => $"{Math.Round(gap)} sec",
        ValueKind.Duration => Clock(gap),
        _ => WithUnit(gap.ToString("#,0.##", Inv), unit),
    };

    public static string Ordinal(int n)
    {
        var suffix = (n % 100) is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
        return n + suffix;
    }

    public static string InputHint(ValueKind kind, string unit) => kind switch
    {
        ValueKind.Duration => "min:sec, e.g. 2:30",
        ValueKind.Whole => string.IsNullOrEmpty(unit) ? "a whole number" : unit,
        _ => string.IsNullOrEmpty(unit) ? "a number" : unit,
    };

    private static string Clock(double seconds)
    {
        var s = (long)Math.Round(seconds);
        return s >= 3600 ? $"{s / 3600}:{s % 3600 / 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";
    }

    private static string WithUnit(string number, string unit) =>
        string.IsNullOrEmpty(unit) ? number : $"{number} {unit}";
}
