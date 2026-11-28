using ClipNest.Core.Services;

namespace ClipNest.Tests;

public sealed class TagNameTests
{
    [Theory]
    [InlineData("  #工作  ", "工作")]
    [InlineData("设计 规范", "设计-规范")]
    [InlineData("#", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void Normalize_Works(string? input, string? expected)
    {
        Assert.Equal(expected, TagName.Normalize(input));
    }

    [Fact]
    public void Palette_IsStable_AndReturnsHexColor()
    {
        var first = TagPalette.ColorFor("工作");
        var second = TagPalette.ColorFor("工作");

        Assert.Equal(first, second);
        Assert.Matches("^#[0-9A-F]{6}$", first);
    }
}
