using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace ClipNest.App.Services;

public static class AppIcon
{
    /// <summary>把 exe 内嵌图标应用到窗口（主窗口与设置页共用）。</summary>
    public static void Apply(Window window)
    {
        try
        {
            var path = AppExecutable.Resolve();
            if (string.IsNullOrWhiteSpace(path)) return;

            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon is null) return;

            window.Icon = Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
        }
        catch
        {
            // 图标加载失败不影响主流程
        }
    }
}
