using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace ClipNest.App;

public partial class ImagePreviewWindow : Window
{
    public ImagePreviewWindow(string imagePath, string title, string meta)
    {
        InitializeComponent();
        TitleText.Text = title;
        MetaText.Text = meta;

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.UriSource = new Uri(imagePath, UriKind.Absolute);
            image.EndInit();
            if (image.CanFreeze) image.Freeze();
            PreviewImage.Source = image;
        }
        catch
        {
            MetaText.Text = "图片加载失败";
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }

    private void OnBackgroundClick(object sender, MouseButtonEventArgs e) => Close();

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        Close();
    }
}
