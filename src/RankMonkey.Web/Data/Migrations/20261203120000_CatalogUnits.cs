using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RankMonkey.Web.Data.Migrations
{
    /// <summary>
    /// Moves custom stats' typed units onto the catalog in Domain/Measures.cs (as it was when this ran).
    /// Common spellings become the catalog unit; counts become whole numbers when every saved value already is one.
    /// Nothing becomes a stopwatch time, since that would change stored values. Unknown units are left as typed.
    /// </summary>
    public partial class CatalogUnits : Migration
    {
        // Catalog unit, then the spellings (lower case, trimmed) that mean it.
        private static readonly (string Unit, string[] Spellings)[] Map =
        [
            ("", ["", "-", "no", "none", "number", "count", "#", "nos", "no."]),
            ("times", ["times", "time", "x"]),
            ("people", ["people", "person", "persons", "ppl"]),
            ("items", ["items", "item"]),
            ("steps", ["steps", "step"]),
            ("pages", ["pages", "page", "pgs", "pg"]),
            ("sessions", ["sessions", "session"]),
            ("sec", ["sec", "secs", "second", "seconds", "s"]),
            ("min", ["min", "mins", "minute", "minutes"]),
            ("hours", ["hours", "hour", "hr", "hrs", "h"]),
            ("days", ["days", "day"]),
            ("years", ["years", "year", "yr", "yrs"]),
            ("m", ["m", "meter", "meters", "metre", "metres", "mtr", "mtrs"]),
            ("km", ["km", "kms", "kilometer", "kilometers", "kilometre", "kilometres"]),
            ("mi", ["mi", "mile", "miles"]),
            ("cm", ["cm", "cms", "centimeter", "centimeters", "centimetre", "centimetres"]),
            ("in", ["in", "inch", "inches"]),
            ("ft", ["ft", "foot", "feet"]),
            ("kg", ["kg", "kgs", "kilo", "kilos", "kilogram", "kilograms"]),
            ("lb", ["lb", "lbs", "pound", "pounds"]),
            ("points", ["points", "point", "pts", "pt"]),
            ("%", ["%", "percent", "percentage", "pct"]),
            ("/10", ["/10", "out of 10"]),
        ];

        private static readonly string[] CountUnits = ["", "times", "people", "items", "steps", "pages", "sessions"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            static string Quote(string s) => "'" + s.Replace("'", "''") + "'";

            foreach (var (unit, spellings) in Map)
            {
                migrationBuilder.Sql(
                    $"UPDATE Stats SET Unit = {Quote(unit)} WHERE LibraryKey IS NULL " +
                    $"AND lower(trim(Unit)) IN ({string.Join(", ", spellings.Select(Quote))});");
            }

            // Decimal (1) → Whole (0) for counts whose saved values are all whole numbers.
            migrationBuilder.Sql(
                $"UPDATE Stats SET Kind = 0 WHERE LibraryKey IS NULL AND Kind = 1 " +
                $"AND Unit IN ({string.Join(", ", CountUnits.Select(Quote))}) " +
                "AND NOT EXISTS (SELECT 1 FROM Answers a WHERE a.StatId = Stats.Id AND a.Value <> CAST(a.Value AS INTEGER)) " +
                "AND NOT EXISTS (SELECT 1 FROM ValueHistory h WHERE h.StatId = Stats.Id AND h.Value <> CAST(h.Value AS INTEGER));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The typed spellings aren't kept, so this can't be undone. The deploy keeps a database backup.
        }
    }
}
