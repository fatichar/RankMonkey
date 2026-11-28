using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using Group = RankMonkey.Web.Data.Group;

namespace RankMonkey.Web.Services;

/// <summary>
/// Parent links between groups (Baner Vegans is part of Pune Vegans, which is part of
/// Maharashtra Vegans). A link only promotes the bigger group; joining it is always a
/// separate choice by each person.
/// </summary>
public static partial class GroupLinks
{
    public const int MaxDepth = 10;

    [GeneratedRegex(@"(?:/g/)?([a-z0-9]{8})(?:[/?#].*)?$")]
    private static partial Regex SlugPattern();

    /// <summary>Reads a group slug from a pasted group link, stat link or bare slug.</summary>
    public static string? ParseSlug(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var text = input.Trim();
        var at = text.IndexOf("/g/", StringComparison.Ordinal);
        if (at >= 0) text = text[at..];
        var match = SlugPattern().Match(text);
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <returns>Null when <paramref name="parent"/> can become the parent of <paramref name="child"/>, else why not.</returns>
    public static async Task<string?> CheckLink(AppDb db, Group child, Group parent)
    {
        if (parent.Id == child.Id) return "A group can't be part of itself.";
        int? cursor = parent.Id;
        for (var depth = 0; cursor is { } id && depth <= MaxDepth; depth++)
        {
            if (id == child.Id) return $"{parent.Name} is already part of {child.Name}, so it can't also contain it.";
            cursor = await db.Groups.Where(g => g.Id == id).Select(g => g.ParentGroupId).FirstOrDefaultAsync();
            if (depth == MaxDepth) return "That chain of groups is too long.";
        }
        return null;
    }

    public record Suggestion(Group Group, int Members, Group Via);

    /// <summary>
    /// The nearest bigger group above <paramref name="group"/> that this visitor hasn't joined,
    /// so Baner members are offered Pune, and once in Pune, Maharashtra.
    /// </summary>
    public static async Task<Suggestion?> NextParentToJoin(AppDb db, Group group, Visitor visitor)
    {
        var device = visitor.DeviceId;
        var user = visitor.UserId;
        var child = group;
        var seen = new HashSet<int> { group.Id };

        for (var depth = 0; child.ParentGroupId is { } parentId && depth < MaxDepth; depth++)
        {
            if (!seen.Add(parentId)) return null;
            var parent = await db.Groups.FirstOrDefaultAsync(g => g.Id == parentId);
            if (parent is null) return null;

            var isMember = await db.Members.AnyAsync(m => m.GroupId == parent.Id
                && ((user != null && m.UserId == user) || (m.DeviceId == device && (m.UserId == null || m.UserId == user))));
            if (!isMember)
                return new Suggestion(parent, await db.Members.CountAsync(m => m.GroupId == parent.Id), child);
            child = parent;
        }
        return null;
    }
}
