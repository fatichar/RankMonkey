using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;

namespace RankMonkey.Web.Services;

/// <summary>Where to find a person's profile photo and which part of it to keep in the circle.</summary>
public record PhotoRef(string Url, int X, int Y)
{
    public static PhotoRef? Of(User? user) =>
        user?.PhotoKey is { } key ? new PhotoRef(Url: $"/photo/{key}", X: user.PhotoX ?? 50, Y: user.PhotoY ?? 50) : null;

    /// <summary>Keeps the chosen point in view when the photo is cropped to a circle.</summary>
    public string Style => $"object-position:{X}% {Y}%";
}

public static class Photos
{
    public const int MaxBytes = 2 * 1024 * 1024;
    public const int KeyLength = 20;

    /// <summary>The image type by its first bytes, or null when it is not a JPEG, PNG or WebP. The browser's own claim is never trusted.</summary>
    public static string? DetectType(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 && b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A) return "image/png";
        if (b.Length >= 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return "image/webp";
        return null;
    }

    public static int Clamp(int percent) => Math.Clamp(percent, 0, 100);

    /// <summary>Stores a new photo for the person, centred. Every upload gets a new key, so browsers never show an old copy.</summary>
    public static async Task Save(AppDb db, User user, byte[] data, string contentType, DateTime now, CancellationToken cancellationToken = default)
    {
        var photo = await db.UserPhotos.FirstOrDefaultAsync(p => p.UserId == user.Id, cancellationToken);
        if (photo is null)
        {
            photo = new UserPhoto { UserId = user.Id };
            db.UserPhotos.Add(photo);
        }
        photo.Data = data;
        photo.ContentType = contentType;
        photo.UpdatedAt = now;
        user.PhotoKey = Visitor.NewCode(KeyLength);
        user.PhotoX = null;
        user.PhotoY = null;
    }

    public static async Task Remove(AppDb db, User user, CancellationToken cancellationToken = default)
    {
        await db.UserPhotos.Where(p => p.UserId == user.Id).ExecuteDeleteAsync(cancellationToken);
        user.PhotoKey = null;
        user.PhotoX = null;
        user.PhotoY = null;
    }

    /// <summary>Photos for a set of people, by user id. People without one are left out.</summary>
    public static async Task<Dictionary<string, PhotoRef>> For(AppDb db, IReadOnlyCollection<string> userIds, CancellationToken cancellationToken = default)
    {
        if (userIds.Count == 0) return [];
        var users = await db.Users.Where(u => userIds.Contains(u.Id) && u.PhotoKey != null).ToListAsync(cancellationToken);
        return users.ToDictionary(u => u.Id, u => PhotoRef.Of(u)!);
    }
}

/// <summary>What the avatar partial draws: the photo in a circle, or the initials when there is none.</summary>
public record AvatarView(string Name, PhotoRef? Photo, int Size = 32, string? Class = null);
