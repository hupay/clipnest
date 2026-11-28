using System.IO;
using ClipNest.Capture;
using ClipNest.Core.Diagnostics;
using ClipNest.Core.Models;

namespace ClipNest.App.Services;

/// <summary>把一条记录写回剪贴板，主窗口和快速面板共用。</summary>
public static class ClipItemClipboard
{
    public static bool TryCopy(ClipItem item, out string? error)
    {
        error = null;

        try
        {
            switch (item.Type)
            {
                case ClipType.Text:
                case ClipType.Link:
                    var text = item.TextContent ?? item.Title;
                    if (string.IsNullOrEmpty(text))
                    {
                        error = "没有可复制的文本";
                        return false;
                    }

                    ClipboardWriter.SetText(text);
                    return true;

                case ClipType.Image:
                    if (item.BlobPath is { } imagePath && File.Exists(imagePath))
                    {
                        ClipboardWriter.SetImage(File.ReadAllBytes(imagePath));
                        return true;
                    }

                    error = "图片文件不存在";
                    return false;

                case ClipType.File:
                case ClipType.Video:
                    var files = item.Metadata?.Files?
                        .Select(file => file.Path)
                        .Where(path => File.Exists(path) || Directory.Exists(path))
                        .ToList() ?? new List<string>();

                    if (files.Count == 0)
                    {
                        error = "文件已不存在";
                        return false;
                    }

                    ClipboardWriter.SetFileDrop(files);
                    return true;

                default:
                    error = "不支持的内容类型";
                    return false;
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("复制到剪贴板失败", exception);
            error = "复制失败";
            return false;
        }
    }
}
