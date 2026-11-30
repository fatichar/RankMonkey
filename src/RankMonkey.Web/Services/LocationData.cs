using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace RankMonkey.Web.Services;

/// <summary>
/// The worldwide country → state → city list in wwwroot/data/locations (ODbL, see the README there).
/// The browser reads the same files for its pickers; the server reads them to check a choice before saving it.
/// Each country's file is read once, when first needed.
/// </summary>
public class LocationData(string directory)
{
    public record Country(string Code, string Name);
    public record State(string Code, string Name, List<string> Cities);
    /// <summary>A checked choice, with the names spelled as the list spells them.</summary>
    public record Choice(Country Country, State State, string City);

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private readonly Lazy<Dictionary<string, Country>> countries = new(() =>
        JsonSerializer.Deserialize<List<Country>>(File.ReadAllText(Path.Combine(directory, "countries.json")), Json)!
            .ToDictionary(c => c.Code, StringComparer.Ordinal));
    private readonly ConcurrentDictionary<string, List<State>> states = new(StringComparer.Ordinal);

    public static LocationData ForWebRoot(string webRoot) => new(Path.Combine(webRoot, "data", "locations"));

    public IReadOnlyCollection<Country> Countries => countries.Value.Values;

    public Country? FindCountry(string? code) =>
        code is { Length: 2 } && countries.Value.TryGetValue(code.ToUpperInvariant(), out var c) ? c : null;

    public IReadOnlyList<State> StatesOf(string countryCode) =>
        FindCountry(countryCode) is { } c
            ? states.GetOrAdd(c.Code, code =>
            {
                var file = Path.Combine(directory, $"{code}.json");
                return File.Exists(file) ? JsonSerializer.Deserialize<List<State>>(File.ReadAllText(file), Json) ?? [] : [];
            })
            : [];

    /// <summary>Checks a country code, state code and city name against the list. Null when any part isn't in it.</summary>
    public Choice? Check(string? countryCode, string? stateCode, string? city)
    {
        if (FindCountry(countryCode) is not { } country || string.IsNullOrWhiteSpace(stateCode) || string.IsNullOrWhiteSpace(city))
            return null;
        var state = StatesOf(country.Code).FirstOrDefault(s => s.Code == stateCode.Trim());
        var wanted = Normalize(city);
        var name = state?.Cities.FirstOrDefault(c => Normalize(c) == wanted);
        return state is null || name is null ? null : new Choice(country, state, name);
    }

    /// <summary>A checked place at any level: a country, a state in it, or a city in that state.</summary>
    public record Area(Country Country, State? State, string? City);

    /// <summary>
    /// Checks a country code with an optional state code and an optional city name. An empty state means the
    /// whole country and an empty city the whole state. Null when a given part isn't in the list.
    /// </summary>
    public Area? CheckArea(string? countryCode, string? stateCode, string? city)
    {
        if (FindCountry(countryCode) is not { } country) return null;
        if (string.IsNullOrWhiteSpace(stateCode)) return string.IsNullOrWhiteSpace(city) ? new Area(country, null, null) : null;
        if (string.IsNullOrWhiteSpace(city))
            return StatesOf(country.Code).FirstOrDefault(s => s.Code == stateCode.Trim()) is { } state ? new Area(country, state, null) : null;
        return Check(countryCode, stateCode, city) is { } c ? new Area(c.Country, c.State, c.City) : null;
    }

    /// <summary>Case, accents, spaces and punctuation don't matter when matching names.</summary>
    public static string Normalize(string? name)
    {
        var text = (name ?? "").Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
            if (char.IsLetterOrDigit(ch) && CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToLowerInvariant(ch));
        return sb.ToString();
    }
}
