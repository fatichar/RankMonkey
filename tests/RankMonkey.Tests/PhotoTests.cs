using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;
using RankMonkey.Web.Services;

namespace RankMonkey.Tests;

public class PhotoTests
{
    [Fact]
    public void Only_jpeg_png_and_webp_are_accepted_by_their_first_bytes()
    {
        Assert.Equal("image/jpeg", Photos.DetectType([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.Equal("image/png", Photos.DetectType([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0]));
        Assert.Equal("image/webp", Photos.DetectType("RIFF\0\0\0\0WEBPVP8 "u8.ToArray()));
        Assert.Null(Photos.DetectType("GIF89a"u8.ToArray()));
        Assert.Null(Photos.DetectType("<svg></svg>"u8.ToArray()));
        Assert.Null(Photos.DetectType([]));
    }

    [Fact]
    public void Focus_is_kept_between_0_and_100()
    {
        Assert.Equal(0, Photos.Clamp(-5));
        Assert.Equal(100, Photos.Clamp(250));
        Assert.Equal(37, Photos.Clamp(37));
    }

    [Fact]
    public async Task A_new_photo_gets_a_new_key_and_is_centred_and_removing_it_clears_everything()
    {
        using var t = new TestDb();
        var user = new User { Id = "asha", Name = "Asha", CreatedAt = DateTime.UtcNow };
        t.Db.Users.Add(user);

        await Photos.Save(t.Db, user, [0xFF, 0xD8, 0xFF, 1], "image/jpeg", DateTime.UtcNow);
        await t.Db.SaveChangesAsync();
        var first = user.PhotoKey;
        Assert.Equal(Photos.KeyLength, first!.Length);
        Assert.Equal(new PhotoRef($"/photo/{first}", 50, 50), PhotoRef.Of(user));

        user.PhotoX = 20; user.PhotoY = 80;
        await Photos.Save(t.Db, user, [0xFF, 0xD8, 0xFF, 2], "image/jpeg", DateTime.UtcNow);
        await t.Db.SaveChangesAsync();
        Assert.NotEqual(first, user.PhotoKey);
        Assert.Null(user.PhotoX);
        Assert.Equal(1, await t.Db.UserPhotos.CountAsync());
        Assert.Equal(2, (await t.Db.UserPhotos.SingleAsync()).Data[3]);

        var found = await Photos.For(t.Db, ["asha", "nobody"]);
        Assert.Equal(["asha"], found.Keys);

        await Photos.Remove(t.Db, user);
        await t.Db.SaveChangesAsync();
        Assert.Null(PhotoRef.Of(user));
        Assert.Equal(0, await t.Db.UserPhotos.CountAsync());
    }
}
