using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipNest.Ocr;

namespace ClipNest.SmokeTests;

public sealed class OcrSmokeTests
{
    [Fact]
    public async Task Ocr_RecognizesGeneratedText()
    {
        var bitmap = RenderText("随手存 OCR 2026");

        using var ocr = new OcrService();
        var result = await ocr.RecognizeAsync(bitmap);

        Assert.True(result.LineCount > 0);
        Assert.Contains("2026", result.Text);
        Assert.Contains("随手存", result.Text);
    }

    private static BitmapSource RenderText(string text)
    {
        const int width = 900;
        const int height = 220;

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            var formatted = new FormattedText(
                text,
                CultureInfo.GetCultureInfo("zh-CN"),
                FlowDirection.LeftToRight,
                new Typeface("Microsoft YaHei UI"),
                72,
                Brushes.Black,
                1.0);
            dc.DrawText(formatted, new Point(30, 60));
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}
