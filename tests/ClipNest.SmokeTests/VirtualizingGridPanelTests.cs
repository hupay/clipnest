using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using ClipNest.App;

namespace ClipNest.SmokeTests;

public sealed class VirtualizingGridPanelTests
{
    [Fact]
    public void ColumnsFor_FillsAvailableWidth()
    {
        Assert.Equal(1, JustifiedGridLayout.ColumnsFor(219, 220, 10));
        Assert.Equal(2, JustifiedGridLayout.ColumnsFor(660, 220, 10));
        Assert.Equal(3, JustifiedGridLayout.ColumnsFor(700, 220, 10));
        Assert.Equal(1, JustifiedGridLayout.ColumnsFor(double.PositiveInfinity, 220, 10));
    }

    [Fact]
    public void ItemWidth_StretchesEveryRowToFullWidth()
    {
        // 3 列 5 条：第一行 3 张，第二行 2 张拉伸填满
        var firstRow = JustifiedGridLayout.ItemWidth(700, 5, row: 0, columns: 3, gap: 10);
        var lastRow = JustifiedGridLayout.ItemWidth(700, 5, row: 1, columns: 3, gap: 10);

        Assert.Equal((700 - 2 * 10) / 3.0, firstRow, 3);
        Assert.Equal((700 - 1 * 10) / 2.0, lastRow, 3);
    }

    [Fact]
    public void ContentHeight_AddsGapsBetweenRows()
    {
        Assert.Equal(0, JustifiedGridLayout.ContentHeight(0, 240, 10));
        Assert.Equal(240, JustifiedGridLayout.ContentHeight(1, 240, 10));
        Assert.Equal(3 * 240 + 2 * 10, JustifiedGridLayout.ContentHeight(3, 240, 10));
        Assert.Equal(2, JustifiedGridLayout.RowCount(5, 3));
        Assert.Equal(0, JustifiedGridLayout.RowCount(0, 3));
    }

    [Fact]
    public void GridPanel_RealizesOnlyVisibleRows_AndScrollsWindow()
    {
        if (!OperatingSystem.IsWindows()) return;
        if (!Environment.UserInteractive) return;

        StaTest.Run(() =>
        {
            var items = Enumerable.Range(0, 500).Select(index => $"条目 {index}").ToList();
            var panelTemplate = (ItemsPanelTemplate)XamlReader.Parse(
                "<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:local='clr-namespace:ClipNest.App;assembly=ClipNest'>" +
                "<local:VirtualizingJustifiedGridPanel MinItemWidth='200' Gap='10' RowHeight='100'/>" +
                "</ItemsPanelTemplate>");

            var list = new ListBox
            {
                Width = 800,
                Height = 600,
                ItemsSource = items,
                ItemsPanel = panelTemplate
            };
            ScrollViewer.SetCanContentScroll(list, true);

            var window = new Window
            {
                Width = 800,
                Height = 600,
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -32000,
                Top = -32000,
                Content = list
            };

            try
            {
                window.Show();
                window.UpdateLayout();
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
                window.UpdateLayout();

                var panel = FindChild<VirtualizingJustifiedGridPanel>(list);
                Assert.NotNull(panel);
                Assert.True(panel!.RealizedItemCount > 0, "没有实例化任何卡片");
                Assert.True(panel.RealizedItemCount < 100, $"实例化过多：{panel.RealizedItemCount}");
                Assert.True(panel.ExtentHeight > panel.ViewportHeight, "滚动范围未计算");
                Assert.Equal(0, panel.FirstRealizedIndex);

                // 首屏第一张卡片必须绑定到第 0 条数据（生成器换容器后不能留空卡片）
                var firstChild = VisualTreeHelper.GetChild(panel, 0) as FrameworkElement;
                Assert.NotNull(firstChild);
                Assert.Equal("条目 0", firstChild!.DataContext);

                panel.SetVerticalOffset(panel.ExtentHeight - panel.ViewportHeight);
                window.UpdateLayout();
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
                window.UpdateLayout();

                Assert.InRange(panel.RealizedItemCount, 1, 99);
                Assert.True(panel.FirstRealizedIndex > 100, $"滚动后起始索引异常：{panel.FirstRealizedIndex}");
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            if (FindChild<T>(child) is { } nested) return nested;
        }

        return null;
    }
}
