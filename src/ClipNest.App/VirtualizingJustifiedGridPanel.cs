using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace ClipNest.App;

/// <summary>
/// 自适应列宽的虚拟化网格：按可用宽度计算列数，每行（含最后一行）拉伸填满整行；
/// 只实例化视口附近的行，行高固定为 <see cref="RowHeight"/>。
/// 自行维护“条目索引 → 容器”的对应关系，不依赖生成器位置与子元素下标一致。
/// </summary>
public sealed class VirtualizingJustifiedGridPanel : VirtualizingPanel, IScrollInfo
{
    private const int CacheRows = 2;

    public static readonly DependencyProperty MinItemWidthProperty =
        DependencyProperty.Register(
            nameof(MinItemWidth),
            typeof(double),
            typeof(VirtualizingJustifiedGridPanel),
            new FrameworkPropertyMetadata(220.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty GapProperty =
        DependencyProperty.Register(
            nameof(Gap),
            typeof(double),
            typeof(VirtualizingJustifiedGridPanel),
            new FrameworkPropertyMetadata(10.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty RowHeightProperty =
        DependencyProperty.Register(
            nameof(RowHeight),
            typeof(double),
            typeof(VirtualizingJustifiedGridPanel),
            new FrameworkPropertyMetadata(240.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>与 InternalChildren 一一对应的数据索引，按升序维护。</summary>
    private readonly List<int> _childItems = new();

    private Size _extent;
    private Size _viewport;
    private Point _offset;
    private int _itemCount;
    private double _layoutWidth = 1;

    public double MinItemWidth
    {
        get => (double)GetValue(MinItemWidthProperty);
        set => SetValue(MinItemWidthProperty, value);
    }

    public double Gap
    {
        get => (double)GetValue(GapProperty);
        set => SetValue(GapProperty, value);
    }

    public double RowHeight
    {
        get => (double)GetValue(RowHeightProperty);
        set => SetValue(RowHeightProperty, value);
    }

    /// <summary>当前已实例化的条目数（虚拟化生效时应远小于总数）。</summary>
    public int RealizedItemCount => InternalChildren.Count;

    /// <summary>第一个已实例化条目的数据索引，未实例化任何条目时为 -1。</summary>
    public int FirstRealizedIndex => _childItems.Count == 0 ? -1 : _childItems[0];

    private IItemContainerGenerator? Generator => ItemsControl.GetItemsOwner(this)?.ItemContainerGenerator;

    protected override Size MeasureOverride(Size availableSize)
    {
        var itemsControl = ItemsControl.GetItemsOwner(this);
        _itemCount = itemsControl?.Items.Count ?? 0;

        var width = double.IsInfinity(availableSize.Width) || availableSize.Width <= 0
            ? Math.Max(1, MinItemWidth)
            : availableSize.Width;
        var viewportHeight = double.IsInfinity(availableSize.Height) || availableSize.Height <= 0
            ? Math.Max(1, RowHeight)
            : availableSize.Height;

        _layoutWidth = width;

        var gap = Math.Max(0, Gap);
        var rowHeight = Math.Max(1, RowHeight);
        var columns = JustifiedGridLayout.ColumnsFor(width, MinItemWidth, gap);
        var rowCount = JustifiedGridLayout.RowCount(_itemCount, columns);
        var contentHeight = JustifiedGridLayout.ContentHeight(rowCount, rowHeight, gap);

        // 内容变短时把滚动位置收回可视范围
        var maxOffset = Math.Max(0, contentHeight - viewportHeight);
        if (_offset.Y > maxOffset) _offset.Y = maxOffset;

        UpdateScrollInfo(width, contentHeight, viewportHeight);

        var generator = Generator;
        if (generator is null) return new Size(width, viewportHeight);

        if (_itemCount == 0)
        {
            ClearChildren();
            return new Size(width, viewportHeight);
        }

        var stride = rowHeight + gap;
        var firstVisibleRow = (int)Math.Floor(_offset.Y / stride);
        var lastVisibleRow = (int)Math.Ceiling((_offset.Y + viewportHeight) / stride) - 1;
        var firstRow = Math.Max(0, firstVisibleRow - CacheRows);
        var lastRow = Math.Min(rowCount - 1, Math.Max(firstRow, lastVisibleRow + CacheRows));

        var startIndex = firstRow * columns;
        var endIndex = Math.Min(_itemCount, (lastRow + 1) * columns);

        RealizeItems(generator, startIndex, endIndex, columns, width, rowHeight);
        CleanupItems(generator, startIndex, endIndex);

        return new Size(width, viewportHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = double.IsInfinity(finalSize.Width) || finalSize.Width <= 0 ? _layoutWidth : finalSize.Width;
        var gap = Math.Max(0, Gap);
        var rowHeight = Math.Max(1, RowHeight);
        var columns = JustifiedGridLayout.ColumnsFor(width, MinItemWidth, gap);
        var offset = VerticalOffset;

        for (var i = 0; i < InternalChildren.Count && i < _childItems.Count; i++)
        {
            var child = InternalChildren[i];
            var itemIndex = _childItems[i];
            var row = itemIndex / columns;
            var column = itemIndex % columns;
            var itemWidth = JustifiedGridLayout.ItemWidth(width, _itemCount, row, columns, gap);
            var x = column * (itemWidth + gap);
            var y = row * (rowHeight + gap) - offset;
            child.Arrange(new Rect(x, y, itemWidth, rowHeight));
        }

        return finalSize;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        switch (args.Action)
        {
            case NotifyCollectionChangedAction.Remove:
            case NotifyCollectionChangedAction.Replace:
            case NotifyCollectionChangedAction.Move:
            case NotifyCollectionChangedAction.Reset:
                // 容器与数据索引的对应关系已失效，统一重建
                ClearChildren();
                if (args.Action == NotifyCollectionChangedAction.Reset)
                {
                    _offset.Y = 0;
                    ScrollOwner?.InvalidateScrollInfo();
                }
                break;
        }

        InvalidateMeasure();
    }

    protected override void BringIndexIntoView(int index)
    {
        var columns = JustifiedGridLayout.ColumnsFor(_layoutWidth, MinItemWidth, Math.Max(0, Gap));
        var row = Math.Max(0, index / columns);
        var stride = Math.Max(1, RowHeight) + Math.Max(0, Gap);
        var top = row * stride;
        var bottom = top + Math.Max(1, RowHeight);

        if (top < VerticalOffset)
            SetVerticalOffset(top);
        else if (bottom > VerticalOffset + ViewportHeight)
            SetVerticalOffset(bottom - ViewportHeight);
    }

    private void RealizeItems(
        IItemContainerGenerator generator,
        int startIndex,
        int endIndex,
        int columns,
        double width,
        double rowHeight)
    {
        if (endIndex <= startIndex) return;

        var gap = Math.Max(0, Gap);
        var startPosition = generator.GeneratorPositionFromIndex(startIndex);

        using (generator.StartAt(startPosition, GeneratorDirection.Forward, true))
        {
            for (var itemIndex = startIndex; itemIndex < endIndex; itemIndex++)
            {
                if (generator.GenerateNext(out var newlyRealized) is not UIElement child) break;

                if (InternalChildren.Contains(child))
                {
                    if (newlyRealized) generator.PrepareItemContainer(child);
                }
                else if (_childItems.IndexOf(itemIndex) is var existing && existing >= 0)
                {
                    // 生成器为该索引换了一个新容器（例如宿主重置后重新生成）：替换掉旧容器
                    RemoveInternalChildRange(existing, 1);
                    InsertInternalChild(existing, child);
                    generator.PrepareItemContainer(child);
                }
                else
                {
                    var insertAt = InsertionIndex(itemIndex);
                    if (insertAt >= InternalChildren.Count)
                        AddInternalChild(child);
                    else
                        InsertInternalChild(insertAt, child);

                    _childItems.Insert(insertAt, itemIndex);
                    generator.PrepareItemContainer(child);
                }

                var row = itemIndex / columns;
                var itemWidth = JustifiedGridLayout.ItemWidth(width, _itemCount, row, columns, gap);
                child.Measure(new Size(itemWidth, rowHeight));
            }
        }
    }

    private void CleanupItems(IItemContainerGenerator generator, int minIndex, int maxIndex)
    {
        for (var i = InternalChildren.Count - 1; i >= 0; i--)
        {
            var itemIndex = _childItems[i];
            if (itemIndex >= minIndex && itemIndex < maxIndex) continue;

            if (itemIndex >= 0 && itemIndex < _itemCount) RemoveFromGenerator(generator, itemIndex);
            RemoveInternalChildRange(i, 1);
            _childItems.RemoveAt(i);
        }
    }

    private static void RemoveFromGenerator(IItemContainerGenerator generator, int itemIndex)
    {
        var position = generator.GeneratorPositionFromIndex(itemIndex);
        if (position.Offset != 0) return;
        if (generator.IndexFromGeneratorPosition(position) != itemIndex) return;

        generator.Remove(position, 1);
    }

    private void ClearChildren()
    {
        if (InternalChildren.Count > 0) RemoveInternalChildRange(0, InternalChildren.Count);
        _childItems.Clear();
    }

    /// <summary>在 _childItems 中找到第一个大于 itemIndex 的位置，保持升序。</summary>
    private int InsertionIndex(int itemIndex)
    {
        var low = 0;
        var high = _childItems.Count;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (_childItems[middle] < itemIndex) low = middle + 1;
            else high = middle;
        }

        return low;
    }

    private void UpdateScrollInfo(double width, double contentHeight, double viewportHeight)
    {
        var extent = new Size(width, contentHeight);
        var viewport = new Size(width, viewportHeight);
        if (extent == _extent && viewport == _viewport) return;

        _extent = extent;
        _viewport = viewport;
        ScrollOwner?.InvalidateScrollInfo();
    }

    // ---- IScrollInfo ----

    public bool CanHorizontallyScroll { get; set; }

    public bool CanVerticallyScroll { get; set; } = true;

    public double ExtentWidth => _extent.Width;

    public double ExtentHeight => _extent.Height;

    public double ViewportWidth => _viewport.Width;

    public double ViewportHeight => _viewport.Height;

    public double HorizontalOffset => _offset.X;

    public double VerticalOffset => _offset.Y;

    public ScrollViewer? ScrollOwner { get; set; }

    public void LineUp() => SetVerticalOffset(VerticalOffset - Math.Max(1, RowHeight));

    public void LineDown() => SetVerticalOffset(VerticalOffset + Math.Max(1, RowHeight));

    public void LineLeft()
    {
    }

    public void LineRight()
    {
    }

    public void PageUp() => SetVerticalOffset(VerticalOffset - ViewportHeight);

    public void PageDown() => SetVerticalOffset(VerticalOffset + ViewportHeight);

    public void PageLeft()
    {
    }

    public void PageRight()
    {
    }

    public void MouseWheelUp() => SetVerticalOffset(VerticalOffset - WheelDelta());

    public void MouseWheelDown() => SetVerticalOffset(VerticalOffset + WheelDelta());

    public void MouseWheelLeft()
    {
    }

    public void MouseWheelRight()
    {
    }

    public void SetHorizontalOffset(double offset)
    {
    }

    public void SetVerticalOffset(double offset)
    {
        var max = Math.Max(0, ExtentHeight - ViewportHeight);
        var clamped = Math.Max(0, Math.Min(offset, max));
        if (Math.Abs(clamped - _offset.Y) < 0.01) return;

        _offset.Y = clamped;
        ScrollOwner?.InvalidateScrollInfo();
        InvalidateMeasure();
    }

    public Rect MakeVisible(Visual visual, Rect rectangle)
    {
        if (visual is not UIElement child) return Rect.Empty;

        var childIndex = InternalChildren.IndexOf(child);
        if (childIndex < 0 || childIndex >= _childItems.Count) return Rect.Empty;

        var itemIndex = _childItems[childIndex];
        var columns = JustifiedGridLayout.ColumnsFor(_layoutWidth, MinItemWidth, Math.Max(0, Gap));
        var row = itemIndex / columns;
        var stride = Math.Max(1, RowHeight) + Math.Max(0, Gap);
        var top = row * stride;
        var bottom = top + Math.Max(1, RowHeight);

        if (top < VerticalOffset)
            SetVerticalOffset(top);
        else if (bottom > VerticalOffset + ViewportHeight)
            SetVerticalOffset(bottom - ViewportHeight);

        return new Rect(0, top, _viewport.Width, Math.Max(1, RowHeight));
    }

    private double WheelDelta()
    {
        var lines = SystemParameters.WheelScrollLines;
        if (lines <= 0) lines = 3;
        return Math.Max(1, RowHeight) * lines;
    }
}

/// <summary>虚拟化网格的行列与行宽计算，独立出来便于单测。</summary>
internal static class JustifiedGridLayout
{
    public static int ColumnsFor(double width, double minItemWidth, double gap)
    {
        var spacing = Math.Max(0, gap);
        var minimum = Math.Max(1, minItemWidth);
        var available = double.IsNaN(width) || double.IsInfinity(width) || width <= 0 ? minimum : width;
        return Math.Max(1, (int)Math.Floor((available + spacing) / (minimum + spacing)));
    }

    public static int RowCount(int itemCount, int columns)
    {
        if (itemCount <= 0 || columns <= 0) return 0;
        return (itemCount + columns - 1) / columns;
    }

    /// <summary>某一行里每个卡片的宽度：行内卡片等宽，并拉伸填满整行。</summary>
    public static double ItemWidth(double width, int itemCount, int row, int columns, double gap)
    {
        var spacing = Math.Max(0, gap);
        columns = Math.Max(1, columns);
        var available = double.IsNaN(width) || double.IsInfinity(width) || width <= 0 ? 1 : width;
        var rowItemCount = Math.Min(columns, Math.Max(0, itemCount - row * columns));
        if (rowItemCount <= 0) return Math.Max(1, available);

        var itemWidth = (available - (rowItemCount - 1) * spacing) / rowItemCount;
        return Math.Max(1, itemWidth);
    }

    public static double ContentHeight(int rowCount, double rowHeight, double gap)
    {
        if (rowCount <= 0) return 0;
        return rowCount * Math.Max(1, rowHeight) + (rowCount - 1) * Math.Max(0, gap);
    }
}
