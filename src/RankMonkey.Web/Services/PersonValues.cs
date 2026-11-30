using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;

namespace RankMonkey.Web.Services;

/// <summary>
/// The per-person value shared by every ranking that uses a library stat. Only signed-in people have
/// one (it is keyed by account). Guests and custom stats keep per-group answers.
/// </summary>
public static class PersonValues
{
    /// <summary>
    /// Library stats whose question is specific to one group ("the puzzle your group chose"), so a
    /// number for it means nothing in another group.
    /// </summary>
    private static readonly HashSet<string> GroupSpecific = ["puzzlebest"];

    public static bool IsShareable(Stat stat) => IsShareable(stat.LibraryKey);

    public static bool IsShareable(string? libraryKey) => libraryKey is not null && !GroupSpecific.Contains(libraryKey);

    /// <summary>Whether this person's answer to the stat is their shared value rather than a per-group answer.</summary>
    public static bool UsesShared(Stat stat, bool signedIn) => signedIn && IsShareable(stat);

    public static async Task<PersonValue?> Find(AppDb db, string userId, string key, CancellationToken cancellationToken = default) =>
        await db.PersonValues.FirstOrDefaultAsync(v => v.UserId == userId && v.LibraryKey == key, cancellationToken);

    /// <summary>
    /// Stores a value and appends it to the history. A stored value with a different kind or unit
    /// (the library changed) is replaced, since the old number no longer compares.
    /// </summary>
    public static async Task Save(AppDb db, string userId, Stat stat, PersonValue? existing, double value, DateTime now,
        CancellationToken cancellationToken = default)
    {
        if (existing is null)
        {
            db.PersonValues.Add(new PersonValue
            {
                UserId = userId, LibraryKey = stat.LibraryKey!, Kind = stat.Kind, Unit = stat.Unit, Value = value, UpdatedAt = now,
            });
        }
        else
        {
            existing.Kind = stat.Kind;
            existing.Unit = stat.Unit;
            existing.Value = value;
            existing.UpdatedAt = now;
        }
        db.PersonValueHistory.Add(new PersonValueHistory { UserId = userId, LibraryKey = stat.LibraryKey!, Value = value, At = now });
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Removes a person's shared value, its history, and any older per-group copies of it.</summary>
    public static async Task Remove(AppDb db, string userId, string key, CancellationToken cancellationToken = default)
    {
        await db.PersonValues.Where(v => v.UserId == userId && v.LibraryKey == key).ExecuteDeleteAsync(cancellationToken);
        await db.PersonValueHistory.Where(h => h.UserId == userId && h.LibraryKey == key).ExecuteDeleteAsync(cancellationToken);

        var memberIds = db.Members.Where(m => m.UserId == userId).Select(m => m.Id);
        var statIds = db.Stats.Where(s => s.LibraryKey == key).Select(s => s.Id);
        await db.Answers.Where(a => memberIds.Contains(a.MemberId) && statIds.Contains(a.StatId)).ExecuteDeleteAsync(cancellationToken);
        await db.ValueHistory.Where(h => memberIds.Contains(h.MemberId) && statIds.Contains(h.StatId)).ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>
    /// After someone signs in, turn what they answered as a guest into shared values: for each library stat,
    /// the latest per-group answer wins over an older shared value.
    /// </summary>
    public static async Task Absorb(AppDb db, string userId, CancellationToken cancellationToken = default)
    {
        var answers = await (
            from a in db.Answers
            join m in db.Members on a.MemberId equals m.Id
            join s in db.Stats on a.StatId equals s.Id
            where m.UserId == userId && s.LibraryKey != null
            select new { s.LibraryKey, s.Kind, s.Unit, a.Value, a.UpdatedAt }).ToListAsync(cancellationToken);
        if (answers.Count == 0) return;

        var existing = await db.PersonValues.Where(v => v.UserId == userId).ToDictionaryAsync(v => v.LibraryKey, cancellationToken);
        foreach (var latest in answers.Where(a => IsShareable(a.LibraryKey)).GroupBy(a => a.LibraryKey!)
                     .Select(g => g.OrderByDescending(a => a.UpdatedAt).First()))
        {
            if (!existing.TryGetValue(latest.LibraryKey!, out var current))
            {
                db.PersonValues.Add(new PersonValue
                {
                    UserId = userId, LibraryKey = latest.LibraryKey!, Kind = latest.Kind, Unit = latest.Unit,
                    Value = latest.Value, UpdatedAt = latest.UpdatedAt,
                });
                db.PersonValueHistory.Add(new PersonValueHistory { UserId = userId, LibraryKey = latest.LibraryKey!, Value = latest.Value, At = latest.UpdatedAt });
            }
            else if (latest.UpdatedAt > current.UpdatedAt && current.Kind == latest.Kind && current.Unit == latest.Unit)
            {
                current.Value = latest.Value;
                current.UpdatedAt = latest.UpdatedAt;
                db.PersonValueHistory.Add(new PersonValueHistory { UserId = userId, LibraryKey = latest.LibraryKey!, Value = latest.Value, At = latest.UpdatedAt });
            }
        }
        await db.SaveChangesAsync(cancellationToken);
    }
}
