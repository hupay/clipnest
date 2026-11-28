using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sdcb.SimdPaddleOCR;
using Sdcb.SimdPaddleOCR.Models.ChineseV6Tiny;

var path = args.Length > 0
    ? args[0]
    : @"D:\Company\数据\20261126 文件随手存\main-preview.png";

if (!File.Exists(path))
{
    Console.Error.WriteLine($"Image not found: {path}");
    return 1;
}

Console.WriteLine($"Image: {path}");
Console.WriteLine($"File size: {new FileInfo(path).Length:N0} bytes");

using var process = Process.GetCurrentProcess();
Console.WriteLine($"Working set before: {process.WorkingSet64 / 1024 / 1024} MB");

var sw = Stopwatch.StartNew();
using var ocr = await PaddleOcrAll.LoadAsync(ChineseV6TinyModels.Default);
sw.Stop();
Console.WriteLine($"Model load: {sw.ElapsedMilliseconds} ms");
Console.WriteLine($"Working set after load: {process.WorkingSet64 / 1024 / 1024} MB");

var bitmap = new BitmapImage();
bitmap.BeginInit();
bitmap.CacheOption = BitmapCacheOption.OnLoad;
bitmap.UriSource = new Uri(path, UriKind.Absolute);
bitmap.EndInit();

var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
var width = converted.PixelWidth;
var height = converted.PixelHeight;
var stride = width * 4;
var pixels = new byte[stride * height];
converted.CopyPixels(pixels, stride, 0);
Console.WriteLine($"Pixels: {width}x{height}, stride={stride}");

sw.Restart();
var result = ocr.Run(pixels, width, height, stride, ImagePixelFormat.Bgra32);
sw.Stop();

Console.WriteLine($"OCR time: {sw.ElapsedMilliseconds} ms");
Console.WriteLine($"Working set after OCR: {process.WorkingSet64 / 1024 / 1024} MB");
Console.WriteLine($"Lines: {result.Lines.Length}");
Console.WriteLine($"Text length: {result.Text.Length}");
Console.WriteLine("----- TEXT -----");
Console.WriteLine(result.Text);

return 0;
