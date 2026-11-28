using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;

var path = args.Length > 0
    ? args[0]
    : throw new ArgumentException("image path required");

Exception? error = null;
var thread = new Thread(() =>
{
    try
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.UriSource = new Uri(path, UriKind.Absolute);
        bitmap.EndInit();
        bitmap.Freeze();
        Clipboard.SetImage(bitmap);
    }
    catch (Exception exception)
    {
        error = exception;
    }
});

thread.SetApartmentState(ApartmentState.STA);
thread.Start();
thread.Join();

if (error is not null) throw error;

Console.WriteLine($"Clipboard image set: {path}");
