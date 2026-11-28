namespace ClipNest.Core.Models;

public enum ClipType
{
    Text = 0,
    Link = 1,
    Image = 2,
    File = 3,
    Video = 4
}

public static class ClipTypeExtensions
{
    public static string ToStorageValue(this ClipType type) => type switch
    {
        ClipType.Link => "link",
        ClipType.Image => "image",
        ClipType.File => "file",
        ClipType.Video => "video",
        _ => "text"
    };

    public static ClipType FromStorageValue(string? value) => value switch
    {
        "link" => ClipType.Link,
        "image" => ClipType.Image,
        "file" => ClipType.File,
        "video" => ClipType.Video,
        _ => ClipType.Text
    };

    public static string ToDisplayName(this ClipType type) => type switch
    {
        ClipType.Link => "链接",
        ClipType.Image => "图片",
        ClipType.File => "文件",
        ClipType.Video => "视频",
        _ => "文本"
    };

    public static string ToBadgeGlyph(this ClipType type) => type switch
    {
        ClipType.Link => "链",
        ClipType.Image => "图",
        ClipType.File => "件",
        ClipType.Video => "▶",
        _ => "文"
    };
}
