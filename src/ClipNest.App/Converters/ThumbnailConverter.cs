using System.Windows.Data;
using ClipNest.App.Services;

namespace ClipNest.App.Converters;

/// <summary>把缩略图路径转成小尺寸 BitmapImage；命中缓存时不重复解码。</summary>
public sealed class ThumbnailConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
        if (value is not string path || string.IsNullOrWhiteSpace(path))
            return null;

        return ImageCache.Thumbnails.GetOrAdd(path, ImageCache.ThumbnailWidth);
    }

    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        throw new NotSupportedException();
}
