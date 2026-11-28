using System.Security.Cryptography;
using System.Text;
using ClipNest.Core.Models;

namespace ClipNest.Core.Services;

public static class ContentHasher
{
    public static string Compute(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexStringLower(SHA256.HashData(bytes));

    public static string ComputeText(string normalizedText) =>
        Compute(Encoding.UTF8.GetBytes(normalizedText));

    /// <summary>
    /// 文件列表按「规范化路径 + 大小 + 修改时间」组合哈希。
    /// 不读取文件内容，避免大文件拖慢采集；同一路径、同一状态的重复复制会被判重。
    /// </summary>
    public static string ComputeFileSet(IEnumerable<ClipFileRef> files)
    {
        var canonical = string.Join("\n", files
            .Select(file => $"{NormalizePath(file.Path)}|{file.Bytes}|{file.ModifiedUnixMs}")
            .OrderBy(line => line, StringComparer.Ordinal));

        return ComputeText(canonical);
    }

    private static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path).Replace('\\', '/').ToLowerInvariant();
        }
        catch
        {
            return path.Replace('\\', '/').ToLowerInvariant();
        }
    }
}
