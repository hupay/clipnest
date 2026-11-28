namespace ClipNest.Core.Services;

public static class TextNormalizer
{
    /// <summary>
    /// 统一换行符并去掉尾部空白。保留行首缩进，避免把代码片段误合并。
    /// </summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var value = text.Replace("\r\n", "\n").Replace('\r', '\n');
        return value.TrimEnd();
    }

    public static bool IsEmpty(string? text) => string.IsNullOrWhiteSpace(text);
}
