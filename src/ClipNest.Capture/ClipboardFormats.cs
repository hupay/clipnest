namespace ClipNest.Capture;

public static class ClipboardFormats
{
    /// <summary>写回剪贴板时附加的标记，监听器看到它就跳过，避免自我回环。</summary>
    public const string SelfMarker = "ClipNest.Internal";
}
