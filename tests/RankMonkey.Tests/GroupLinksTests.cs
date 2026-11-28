using RankMonkey.Web.Services;

namespace RankMonkey.Tests;

public class GroupLinksTests
{
    [Theory]
    [InlineData("https://rankmonkey.app/g/mkrnu8h7", "mkrnu8h7")]
    [InlineData("http://localhost:5198/g/mkrnu8h7/s/2?via=abc123", "mkrnu8h7")]
    [InlineData("rankmonkey.app/g/r9aark5c?via=ytsmun", "r9aark5c")]
    [InlineData("  r9aark5c  ", "r9aark5c")]
    [InlineData("https://rankmonkey.app/g/mkrnu8h7#links", "mkrnu8h7")]
    public void Reads_the_slug_from_links_and_bare_slugs(string input, string expected) =>
        Assert.Equal(expected, GroupLinks.ParseSlug(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Pune Vegans")]
    [InlineData("https://example.com/")]
    [InlineData("https://rankmonkey.app/g/short")]
    public void Rejects_anything_without_a_group_slug(string? input) =>
        Assert.Null(GroupLinks.ParseSlug(input));
}
