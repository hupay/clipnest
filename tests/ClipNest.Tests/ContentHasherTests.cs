using ClipNest.Core.Models;
using ClipNest.Core.Services;

namespace ClipNest.Tests;

public sealed class ContentHasherTests
{
    [Fact]
    public void ComputeText_ReturnsLowercaseSha256Hex()
    {
        var hash = ContentHasher.ComputeText("hello");

        Assert.Matches("^[0-9a-f]{64}$", hash);
        Assert.Equal(64, hash.Length);
    }

    [Fact]
    public void ComputeText_IsStable()
    {
        Assert.Equal(ContentHasher.ComputeText("同一段文本"), ContentHasher.ComputeText("同一段文本"));
    }

    [Fact]
    public void ComputeText_DifferentInputs_ProduceDifferentHashes()
    {
        Assert.NotEqual(ContentHasher.ComputeText("hello"), ContentHasher.ComputeText("hello "));
    }

    [Fact]
    public void ComputeFileSet_IsOrderIndependent()
    {
        var a = new ClipFileRef { Path = "C:\\a.txt", Bytes = 10, ModifiedUnixMs = 1000 };
        var b = new ClipFileRef { Path = "C:\\b.txt", Bytes = 20, ModifiedUnixMs = 2000 };

        Assert.Equal(
            ContentHasher.ComputeFileSet(new[] { a, b }),
            ContentHasher.ComputeFileSet(new[] { b, a }));
    }

    [Fact]
    public void ComputeFileSet_ChangesWhenMetadataChanges()
    {
        var file = new ClipFileRef { Path = "C:\\a.txt", Bytes = 10, ModifiedUnixMs = 1000 };
        var changed = file with { ModifiedUnixMs = 2000 };

        Assert.NotEqual(
            ContentHasher.ComputeFileSet(new[] { file }),
            ContentHasher.ComputeFileSet(new[] { changed }));
    }

    [Fact]
    public void TextNormalizer_NormalizesLineEndings_AndTrimsTrailingWhitespace()
    {
        Assert.Equal("a\nb\nc", TextNormalizer.Normalize("a\r\nb\rc  \n"));
    }

    [Fact]
    public void TextNormalizer_PreservesLeadingIndentation()
    {
        Assert.Equal("    indented", TextNormalizer.Normalize("    indented"));
    }
}
