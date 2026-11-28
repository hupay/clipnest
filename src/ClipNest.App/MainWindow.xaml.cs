using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ClipNest.App.Services;
using ClipNest.Capture;
using ClipNest.Core.Abstractions;
using ClipNest.Core.Diagnostics;
using ClipNest.Core.Exceptions;
using ClipNest.Core.Models;
using ClipNest.Core.Services;
using ClipNest.Ocr;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using DataFormats = System.Windows.DataFormats;
using DragDropEffects = System.Windows.DragDropEffects;
using DragEventArgs = System.Windows.DragEventArgs;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using TextBoxBase = System.Windows.Controls.Primitives.TextBoxBase;

namespace ClipNest.App;

public partial class MainWindow : Window
{
    private readonly IClipRepository _repository;
    private readonly IBlobStore _blobStore;
    private readonly OcrService _ocrService;
    private readonly ObservableCollection<ClipItem> _items = new();
    private readonly ObservableCollection<FilterItem> _filterItems = new();
    private readonly ICollectionView _filterView;
    private readonly DispatcherTimer _searchDebounce;
    private readonly DispatcherTimer _refreshDebounce;
    private readonly CancellationTokenSource _lifetimeCts = new();
    private readonly DataTemplate? _listTemplate;
    private readonly ItemsPanelTemplate? _listPanel;
    private readonly Style? _listItemStyle;

    private readonly ClipIngestionService _ingestion;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _previewCts;
    private ClipItem? _selected;
    private string _activeFilter = "all";
    private bool _syncingFilters;
    private bool _isGridView;
    private bool _closingForExit;

    public event EventHandler? SettingsRequested;
    public event EventHandler? CaptureRequested;

    public MainWindow(IClipRepository repository, IBlobStore blobStore, OcrService ocrService, ClipIngestionService ingestion)
    {
        InitializeComponent();
        AppIcon.Apply(this);

        _listTemplate = ItemsList.ItemTemplate;
        _listPanel = ItemsList.ItemsPanel;
        _listItemStyle = ItemsList.ItemContainerStyle;

        _repository = repository;
        _blobStore = blobStore;
        _ocrService = ocrService;
        _ingestion = ingestion;
        ItemsList.ItemsSource = _items;

        _filterView = CollectionViewSource.GetDefaultView(_filterItems);
        _filterView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(FilterItem.Group)));
        FilterList.ItemsSource = _filterView;

        _searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _searchDebounce.Tick += async (_, _) =>
        {
            _searchDebounce.Stop();
            await ReloadAsync();
        };

        _refreshDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _refreshDebounce.Tick += async (_, _) =>
        {
            _refreshDebounce.Stop();
            await ReloadAsync(refreshFilters: true);
        };

        Loaded += async (_, _) => await ReloadAsync(refreshFilters: true);
        Closing += OnClosing;
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized) Hide();
        };

        ApplyViewMode();
    }

    private void ApplyViewMode()
    {
        if (_isGridView)
        {
            ItemsList.ItemTemplate = (DataTemplate)FindResource("GridCardTemplate");
            ItemsList.ItemsPanel = (ItemsPanelTemplate)FindResource("GridItemsPanel");
            ItemsList.ItemContainerStyle = (Style)FindResource("GridItemStyle");
            ItemsList.Padding = new Thickness(12, 0, 12, 12);
        }
        else
        {
            ItemsList.ItemTemplate = _listTemplate;
            ItemsList.ItemsPanel = _listPanel;
            ItemsList.ItemContainerStyle = _listItemStyle;
            ItemsList.Padding = new Thickness(0);
        }

        GridViewButton.Style = (Style)FindResource(_isGridView ? "PrimaryButton" : "ToolButton");
        ListViewButton.Style = (Style)FindResource(_isGridView ? "ToolButton" : "PrimaryButton");
    }

    private void ViewMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string mode }) return;

        _isGridView = string.Equals(mode, "grid", StringComparison.OrdinalIgnoreCase);
        ApplyViewMode();
    }

    /// <summary>采集线程调用，切回 UI 线程刷新状态。</summary>
    public void NotifyIngested(IngestResult result)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(() => NotifyIngested(result));
            return;
        }

        StatusText.Text = result.IsDuplicate
            ? $"已存在 · 未重复保存（命中 {result.Item.HitCount} 次）"
            : $"已捕获 {result.Item.Type.ToDisplayName()} · {result.Item.Title}";

        _refreshDebounce.Stop();
        _refreshDebounce.Start();
    }

    public void SetPaused(bool paused)
    {
        StatusDot.Fill = (Brush)FindResource(paused ? "MutedBrush" : "AccentBrush");
        ListenState.Text = paused ? "● 已暂停" : "● 监听中";
        ListenState.Foreground = (Brush)FindResource(paused ? "MutedBrush" : "AccentBrush");
        StatusText.Text = paused ? "监听已暂停" : "监听中";
    }

    public void SetRealtime(bool realtime)
    {
        if (!realtime)
        {
            ListenState.Text = "● 手动捕获";
            ListenState.Foreground = (Brush)FindResource("MutedBrush");
            StatusText.Text = "手动捕获：Ctrl+Alt+C 保存剪贴板";
        }
        else
        {
            ListenState.Text = "● 监听中";
            ListenState.Foreground = (Brush)FindResource("AccentBrush");
            StatusText.Text = "监听中";
        }
    }

    public void RefreshAfterDataChange() => _ = ReloadAsync(refreshFilters: true);

    public void CloseForExit()
    {
        _closingForExit = true;
        Close();
    }

    private async Task ReloadAsync(bool refreshFilters = false)
    {
        _loadCts?.Cancel();
        var cts = new CancellationTokenSource();
        _loadCts = cts;

        try
        {
            if (refreshFilters)
                await RefreshFiltersAsync(cts.Token);
            if (cts.IsCancellationRequested) return;

            var query = BuildQuery(_activeFilter, SearchBox.Text.Trim());
            var items = await _repository.SearchAsync(query, cts.Token);
            if (cts.IsCancellationRequested) return;

            _items.Clear();
            foreach (var item in items) _items.Add(item);

            // 缩略图在后台预解码，滚动和切换筛选时直接命中缓存
            ImageCache.Thumbnails.Preload(
                _items.Select(item => item.ThumbPath).OfType<string>(),
                ImageCache.ThumbnailWidth,
                cts.Token);

            CountText.Text = $"{items.Count} 条";
            var active = _filterItems.FirstOrDefault(filter => filter.Id == _activeFilter);
            ListTitle.Text = active?.Label ?? "全部内容";
            ListSub.Text = string.IsNullOrWhiteSpace(query.Text)
                ? "按最近使用排序"
                : $"搜索 “{query.Text}”";

            EmptyState.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ItemsList.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

            if (_selected is not null)
            {
                var current = _items.FirstOrDefault(item => item.Id == _selected.Id);
                if (current is not null) ItemsList.SelectedItem = current;
                else if (_items.Count > 0) ItemsList.SelectedIndex = 0;
                else ShowPreview(null);
            }
            else if (_items.Count > 0)
            {
                ItemsList.SelectedIndex = 0;
            }
            else
            {
                ShowPreview(null);
            }

            var stats = await _repository.GetStatsAsync(cts.Token);
            if (cts.IsCancellationRequested) return;

            StatsText.Text = $"{stats.ItemCount:N0} 条 · 去重命中 {stats.DuplicateHits:N0} 次 · {ByteSize.Format(stats.DatabaseBytes)}";
            SidebarStore.Text = $"{stats.ItemCount:N0} 条记录\n去重命中 {stats.DuplicateHits:N0} 次";
            StorageSizeText.Text = ByteSize.Format(stats.DatabaseBytes);
        }
        catch (OperationCanceledException)
        {
            // 新的搜索已经发起，忽略这一次
        }
        catch (Exception exception)
        {
            AppLog.Error("加载列表失败", exception);
            StatusText.Text = "加载失败，请查看日志";
        }
    }

    private async Task RefreshFiltersAsync(CancellationToken cancellationToken)
    {
        var summary = await _repository.GetFilterSummaryAsync(cancellationToken);
        if (cancellationToken.IsCancellationRequested) return;

        var selectedId = _activeFilter;
        _syncingFilters = true;
        _filterItems.Clear();

        _filterItems.Add(new FilterItem("all", "全部内容", "内容", summary.TotalCount, "全", null));
        _filterItems.Add(new FilterItem("favorite", "收藏", "内容", summary.FavoriteCount, "★", null));

        AddTypeFilter("type:image", "图片", "图", ClipType.Image, summary);
        AddTypeFilter("type:video", "视频", "▶", ClipType.Video, summary);
        AddTypeFilter("type:link", "链接", "链", ClipType.Link, summary);
        AddTypeFilter("type:text", "文本", "文", ClipType.Text, summary);
        AddTypeFilter("type:file", "文件", "件", ClipType.File, summary);

        foreach (var tag in summary.Tags)
        {
            _filterItems.Add(new FilterItem(
                $"tag:{tag.Name}",
                $"# {tag.Name}",
                "标签",
                tag.Count,
                string.Empty,
                BrushFor(tag.Color ?? TagPalette.ColorFor(tag.Name))));
        }

        foreach (var project in summary.Projects)
        {
            _filterItems.Add(new FilterItem(
                $"project:{project.Name}",
                project.Name,
                "项目",
                project.Count,
                "项",
                null));
        }

        foreach (var source in summary.Sources)
        {
            _filterItems.Add(new FilterItem(
                $"source:{source.Name}",
                source.Name,
                "来源",
                source.Count,
                string.Empty,
                BrushFor(TagPalette.ColorFor(source.Name))));
        }

        _filterItems.Add(new FilterItem("time:today", "今天", "时间", summary.TodayCount, "今", null));
        _filterItems.Add(new FilterItem("time:yesterday", "昨天", "时间", summary.YesterdayCount, "昨", null));
        _filterItems.Add(new FilterItem("time:earlier", "更早", "时间", summary.EarlierCount, "早", null));

        var selected = _filterItems.FirstOrDefault(filter => filter.Id == selectedId) ?? _filterItems[0];
        _activeFilter = selected.Id;

        FilterList.SelectedItem = selected;
        _syncingFilters = false;
    }

    private void AddTypeFilter(string id, string label, string glyph, ClipType type, FilterSummary summary)
    {
        summary.TypeCounts.TryGetValue(type, out var count);
        _filterItems.Add(new FilterItem(id, label, "类型", count, glyph, null));
    }

    private static ClipQuery BuildQuery(string filter, string text)
    {
        ClipType? type = null;
        var favorite = false;
        string? source = null;
        string? tag = null;
        string? project = null;
        DateTimeOffset? since = null;
        DateTimeOffset? until = null;

        if (filter == "favorite")
        {
            favorite = true;
        }
        else if (filter.StartsWith("type:", StringComparison.Ordinal) &&
                 Enum.TryParse<ClipType>(filter[5..], ignoreCase: true, out var parsedType))
        {
            type = parsedType;
        }
        else if (filter.StartsWith("source:", StringComparison.Ordinal))
        {
            source = filter[7..];
        }
        else if (filter.StartsWith("tag:", StringComparison.Ordinal))
        {
            tag = filter[4..];
        }
        else if (filter.StartsWith("project:", StringComparison.Ordinal))
        {
            project = filter[8..];
        }
        else if (filter == "time:today")
        {
            since = new DateTimeOffset(DateTime.Today);
        }
        else if (filter == "time:yesterday")
        {
            since = new DateTimeOffset(DateTime.Today.AddDays(-1));
            until = new DateTimeOffset(DateTime.Today);
        }
        else if (filter == "time:earlier")
        {
            until = new DateTimeOffset(DateTime.Today.AddDays(-1));
        }

        return new ClipQuery(
            Text: string.IsNullOrWhiteSpace(text) ? null : text,
            Type: type,
            FavoriteOnly: favorite,
            Limit: 300,
            SourceApp: source,
            Tag: tag,
            Since: since,
            Until: until,
            Project: project);
    }

    private static Brush? BrushFor(string? color)
    {
        if (string.IsNullOrWhiteSpace(color)) return null;

        try
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)!);
            brush.Freeze();
            return brush;
        }
        catch
        {
            return null;
        }
    }

    private void ShowPreview(ClipItem? item)
    {
        _selected = item;
        _previewCts?.Cancel();
        _previewCts = null;

        if (item is null)
        {
            PreviewContent.Visibility = Visibility.Collapsed;
            PreviewEmpty.Visibility = Visibility.Visible;
            return;
        }

        PreviewContent.Visibility = Visibility.Visible;
        PreviewEmpty.Visibility = Visibility.Collapsed;

        PreviewTitle.Text = item.Title;
        PreviewMeta.Text = $"{item.Type.ToDisplayName()} · {item.SourceLabel} · {item.CreatedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss}";
        PreviewHash.Text = $"SHA-256 {ShortHash(item.ContentHash)} · 命中 {item.HitCount} 次 · {item.SizeLabel}";

        var isImage = item.Type == ClipType.Image;
        var isText = item.Type == ClipType.Text;
        var isLink = item.Type == ClipType.Link;
        var isFile = item.Type == ClipType.File;
        var isVideo = item.Type == ClipType.Video;

        PreviewImageBorder.Visibility = isImage || isVideo ? Visibility.Visible : Visibility.Collapsed;
        PreviewText.Visibility = isText ? Visibility.Visible : Visibility.Collapsed;
        PreviewLinkPanel.Visibility = isLink ? Visibility.Visible : Visibility.Collapsed;
        PreviewFiles.Visibility = isFile ? Visibility.Visible : Visibility.Collapsed;

        PreviewImage.Source = null;
        if ((isImage || isVideo) && item.BlobPath is { } imagePath && File.Exists(imagePath))
        {
            var previewCts = new CancellationTokenSource();
            _previewCts = previewCts;
            _ = LoadPreviewImageAsync(item, imagePath, previewCts);
        }

        if (isText)
            PreviewText.Text = item.TextContent ?? string.Empty;

        if (isLink)
            PreviewLink.Text = item.TextContent ?? string.Empty;

        if (isFile)
            PreviewFiles.ItemsSource = item.Metadata?.Files ?? new List<ClipFileRef>();

        var canReclassify = isFile
            && item.Metadata?.Files is { Count: 1 }
            && ImageFile.IsImagePath(item.Metadata.Files[0].Path)
            && File.Exists(item.Metadata.Files[0].Path);
        ReclassifyImageButton.Visibility = canReclassify ? Visibility.Visible : Visibility.Collapsed;

        var canReclassifyVideo = isFile
            && item.Metadata?.Files is { Count: 1 }
            && VideoFile.IsVideoPath(item.Metadata.Files[0].Path)
            && File.Exists(item.Metadata.Files[0].Path);
        ReclassifyVideoButton.Visibility = canReclassifyVideo ? Visibility.Visible : Visibility.Collapsed;

        VideoSection.Visibility = isVideo ? Visibility.Visible : Visibility.Collapsed;
        if (isVideo)
        {
            var videoFile = item.Metadata?.Files?.FirstOrDefault(reference => File.Exists(reference.Path));
            var duration = item.Metadata?.DurationMs is > 0
                ? TimeSpan.FromMilliseconds(item.Metadata.DurationMs.Value).ToString(@"mm\:ss")
                : "--:--";
            VideoStatus.Text = $"{duration} · {videoFile?.Path ?? "视频文件已不存在"}";
            GenerateCoverButton.Visibility = string.IsNullOrWhiteSpace(item.BlobId)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        OcrSection.Visibility = isImage ? Visibility.Visible : Visibility.Collapsed;
        if (isImage)
        {
            var ocrText = item.TextContent;
            var hasOcr = !string.IsNullOrWhiteSpace(ocrText);
            OcrText.Text = ocrText ?? string.Empty;
            OcrText.Visibility = hasOcr ? Visibility.Visible : Visibility.Collapsed;
            OcrButton.Content = hasOcr ? "重新识别" : "识别文字";
            OcrStatus.Text = hasOcr
                ? $"已识别 {ocrText!.Length:N0} 字"
                : "识别后可搜索图片中的文字";
        }

        FavoriteButton.Content = item.Favorite ? "★ 已收藏" : "☆ 收藏";
        OpenButton.IsEnabled = isImage || isVideo || isLink || isFile;
        CopyButton.IsEnabled = !isFile || (item.Metadata?.Files?.Count ?? 0) > 0;

        RebuildTags(item);
        TagInput.Clear();

        var project = item.Project;
        ProjectCurrent.Text = project ?? string.Empty;
        ProjectCurrentPanel.Visibility = string.IsNullOrWhiteSpace(project)
            ? Visibility.Collapsed
            : Visibility.Visible;
        ProjectInput.Clear();
    }

    private async void FilterList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingFilters) return;
        if (FilterList.SelectedItem is not FilterItem item) return;

        _activeFilter = item.Id;
        await ReloadAsync();
    }

    private void ItemsList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ShowPreview(ItemsList.SelectedItem as ClipItem);

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchWatermark.Visibility = string.IsNullOrEmpty(SearchBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

        _searchDebounce.Stop();
        _searchDebounce.Start();
    }

    private void TagInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        TagWatermark.Visibility = string.IsNullOrEmpty(TagInput.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void TagInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;

        e.Handled = true;
        _ = AddTagAsync();
    }

    private void AddTag_Click(object sender, RoutedEventArgs e) => _ = AddTagAsync();

    private async Task AddTagAsync()
    {
        if (_selected is null) return;

        var tag = TagName.Normalize(TagInput.Text);
        if (tag is null) return;

        try
        {
            await _repository.AddTagAsync(_selected.Id, tag, _lifetimeCts.Token);
            TagInput.Clear();
            await ReloadAsync(refreshFilters: true);
        }
        catch (OperationCanceledException)
        {
            // 窗口关闭
        }
        catch (Exception exception)
        {
            AppLog.Error("添加标签失败", exception);
            StatusText.Text = "添加标签失败";
        }
    }

    private async Task RemoveTagAsync(long clipId, string tag)
    {
        try
        {
            await _repository.RemoveTagAsync(clipId, tag, _lifetimeCts.Token);
            await ReloadAsync(refreshFilters: true);
        }
        catch (OperationCanceledException)
        {
            // 窗口关闭
        }
        catch (Exception exception)
        {
            AppLog.Error("移除标签失败", exception);
            StatusText.Text = "移除标签失败";
        }
    }

    private void RebuildTags(ClipItem item)
    {
        TagsPanel.Children.Clear();

        foreach (var tag in item.Tags.OrderBy(value => value, StringComparer.Ordinal))
        {
            var tagName = tag;
            var chip = new Button
            {
                Content = $"#{tagName}  ×",
                Style = (Style)FindResource("TagChip"),
                ToolTip = "点击移除标签"
            };
            chip.Click += async (_, _) => await RemoveTagAsync(item.Id, tagName);
            TagsPanel.Children.Add(chip);
        }
    }

    private void ProjectInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        ProjectWatermark.Visibility = string.IsNullOrEmpty(ProjectInput.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void ProjectInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;

        e.Handled = true;
        _ = ArchiveProjectAsync();
    }

    private void ArchiveProject_Click(object sender, RoutedEventArgs e) => _ = ArchiveProjectAsync();

    private async Task ArchiveProjectAsync()
    {
        if (_selected is null) return;

        var project = ProjectName.Normalize(ProjectInput.Text);
        if (project is null) return;

        try
        {
            await _repository.SetProjectAsync(_selected.Id, project, _lifetimeCts.Token);
            ProjectInput.Clear();
            await ReloadAsync(refreshFilters: true);
        }
        catch (OperationCanceledException)
        {
            // 窗口关闭
        }
        catch (Exception exception)
        {
            AppLog.Error("归档项目失败", exception);
            StatusText.Text = "归档失败";
        }
    }

    private async void RemoveProject_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null) return;

        try
        {
            await _repository.SetProjectAsync(_selected.Id, null, _lifetimeCts.Token);
            await ReloadAsync(refreshFilters: true);
        }
        catch (OperationCanceledException)
        {
            // 窗口关闭
        }
        catch (Exception exception)
        {
            AppLog.Error("移出项目失败", exception);
            StatusText.Text = "移出失败";
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null) return;

        StatusText.Text = ClipItemClipboard.TryCopy(_selected, out var error)
            ? "已复制到剪贴板"
            : error ?? "复制失败";
    }

    private async void Ocr_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is not { Type: ClipType.Image } item) return;

        if (item.BlobPath is not { } imagePath || !File.Exists(imagePath))
        {
            OcrStatus.Text = "图片文件不存在";
            return;
        }

        OcrButton.IsEnabled = false;
        OcrStatus.Text = "识别中…";

        try
        {
            var bitmap = LoadBitmapFull(imagePath);
            if (bitmap is null)
            {
                OcrStatus.Text = "图片读取失败";
                return;
            }

            var result = await _ocrService.RecognizeAsync(bitmap, _lifetimeCts.Token);
            if (string.IsNullOrWhiteSpace(result.Text))
            {
                OcrStatus.Text = "没有识别到文字";
                return;
            }

            await _repository.UpdateOcrTextAsync(item.Id, result.Text, _lifetimeCts.Token);
            await ReloadAsync();

            StatusText.Text = $"OCR 完成 · {result.LineCount} 行 · {result.Duration.TotalMilliseconds:0} ms · {result.Width}×{result.Height}";
        }
        catch (OperationCanceledException)
        {
            // 窗口关闭
        }
        catch (Exception exception)
        {
            AppLog.Error("OCR 识别失败", exception);
            OcrStatus.Text = "识别失败，请查看日志";
        }
        finally
        {
            OcrButton.IsEnabled = true;
        }
    }

    private async void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null) return;

        try
        {
            await _repository.SetFavoriteAsync(_selected.Id, !_selected.Favorite, _lifetimeCts.Token);
            await ReloadAsync(refreshFilters: true);
        }
        catch (OperationCanceledException)
        {
            // 窗口关闭
        }
        catch (Exception exception)
        {
            AppLog.Error("收藏失败", exception);
            StatusText.Text = "收藏失败";
        }
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null) return;

        try
        {
            if (_selected.Type == ClipType.Link && !string.IsNullOrWhiteSpace(_selected.TextContent))
            {
                Process.Start(new ProcessStartInfo(_selected.TextContent!) { UseShellExecute = true });
            }
            else if (_selected.Type == ClipType.Image && _selected.BlobPath is { } imagePath && File.Exists(imagePath))
            {
                Process.Start(new ProcessStartInfo(imagePath) { UseShellExecute = true });
            }
            else if (_selected.Type == ClipType.Video)
            {
                var video = _selected.Metadata?.Files?.FirstOrDefault(file => File.Exists(file.Path));
                if (video is null)
                {
                    StatusText.Text = "视频文件已不存在";
                    return;
                }

                Process.Start(new ProcessStartInfo(video.Path) { UseShellExecute = true });
            }
            else if (_selected.Type == ClipType.File)
            {
                var files = _selected.Metadata?.Files?
                    .Where(file => File.Exists(file.Path) || Directory.Exists(file.Path))
                    .ToList() ?? new List<ClipFileRef>();

                if (files.Count == 0)
                {
                    StatusText.Text = "文件已不存在";
                    return;
                }

                if (files.Count == 1 && File.Exists(files[0].Path))
                {
                    // 单个普通文件：交给系统默认程序（PDF/Word/Excel/txt/md…）
                    Process.Start(new ProcessStartInfo(files[0].Path) { UseShellExecute = true });
                }
                else
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{files[0].Path}\"")
                    {
                        UseShellExecute = true
                    });
                }
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("打开失败", exception);
            StatusText.Text = "打开失败";
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null) return;

        var item = _selected;

        try
        {
            var deleted = await _repository.DeleteAsync(item.Id, _lifetimeCts.Token);
            if (deleted)
            {
                if (item.BlobId is { } blobId)
                    await _repository.DeleteBlobAsync(blobId, _lifetimeCts.Token);

                await _blobStore.DeleteAsync(item.BlobRelativePath, _lifetimeCts.Token);
                await _blobStore.DeleteAsync(item.ThumbRelativePath, _lifetimeCts.Token);
            }

            _selected = null;
            await ReloadAsync(refreshFilters: true);
            StatusText.Text = "已删除 1 条内容";
        }
        catch (OperationCanceledException)
        {
            // 窗口关闭
        }
        catch (Exception exception)
        {
            AppLog.Error("删除失败", exception);
            StatusText.Text = "删除失败";
        }
    }

    private void PreviewImage_Click(object sender, MouseButtonEventArgs e)
    {
        if (_selected is { Type: ClipType.Video })
        {
            PlayVideo(_selected);
            return;
        }

        OpenImagePreview(_selected);
    }

    private void OpenImage_Click(object sender, RoutedEventArgs e) => OpenImagePreview(_selected);

    private void ItemsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_selected is null) return;

        if (_selected.Type == ClipType.Video)
        {
            PlayVideo(_selected);
            return;
        }

        if (_selected.Type == ClipType.Image)
        {
            OpenImagePreview(_selected);
            return;
        }

        if (_selected.Type is ClipType.Link or ClipType.File)
            Open_Click(sender, e);
    }

    private void PlayVideo(ClipItem item)
    {
        var video = item.Metadata?.Files?.FirstOrDefault(file => File.Exists(file.Path));
        if (video is null)
        {
            StatusText.Text = "视频文件已不存在";
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(video.Path) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            AppLog.Error("播放视频失败", exception);
            StatusText.Text = "播放失败";
        }
    }

    private void OpenImagePreview(ClipItem? item)
    {
        if (item is not { Type: ClipType.Image }) return;

        if (string.IsNullOrWhiteSpace(item.BlobPath) || !File.Exists(item.BlobPath))
        {
            StatusText.Text = "图片文件不存在";
            return;
        }

        var window = new ImagePreviewWindow(item.BlobPath, item.Title, item.SizeLabel ?? string.Empty);
        if (IsLoaded) window.Owner = this;
        window.ShowDialog();
    }

    private void OnDragEnter(object sender, DragEventArgs e) => HandleDrag(e);

    private void OnDragOver(object sender, DragEventArgs e) => HandleDrag(e);

    private void OnDragLeave(object sender, DragEventArgs e) =>
        DropOverlay.Visibility = Visibility.Collapsed;

    private void HandleDrag(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.None;
            DropOverlay.Visibility = Visibility.Collapsed;
        }
        else
        {
            e.Effects = DragDropEffects.Copy;
            DropOverlay.Visibility = Visibility.Visible;
        }

        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        e.Handled = true;

        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return;

        await HandleDropAsync(paths);
    }

    private async Task HandleDropAsync(IReadOnlyList<string> paths)
    {
        try
        {
            var raw = await DropFileClipBuilder.BuildAsync(
                paths,
                DateTimeOffset.UtcNow,
                path => Task.FromResult(LoadDropImage(path)),
                LoadDropVideoAsync,
                _lifetimeCts.Token);
            if (raw is null)
            {
                StatusText.Text = "没有可保存的文件";
                return;
            }

            var normalized = ClipNormalizer.Normalize(raw);
            if (normalized is null)
            {
                StatusText.Text = "没有可保存的文件";
                return;
            }

            var result = await _ingestion.IngestAsync(normalized, _lifetimeCts.Token);
            NotifyIngested(result);
        }
        catch (OperationCanceledException)
        {
            // 窗口关闭
        }
        catch (Exception exception)
        {
            AppLog.Error("拖入文件失败", exception);
            StatusText.Text = "拖入文件失败";
        }
    }

    private DropImagePayload? LoadDropImage(string path)
    {
        var bitmap = LoadBitmapFull(path);
        if (bitmap is null) return null;

        return new DropImagePayload(
            ImageEncoder.EncodePng(bitmap),
            ImageEncoder.CreateThumbnail(bitmap),
            bitmap.PixelWidth,
            bitmap.PixelHeight);
    }

    private async Task<DropImagePayload?> LoadDropVideoAsync(string path)
    {
        var frame = await VideoFrameExtractor.ExtractAsync(path, _lifetimeCts.Token);
        return frame is null
            ? null
            : new DropImagePayload(frame.Png, frame.Thumbnail, frame.Width, frame.Height, frame.DurationMs);
    }

    private void OpenVideo_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is not { Type: ClipType.Video }) return;
        PlayVideo(_selected);
    }

    private async void GenerateCover_Click(object sender, RoutedEventArgs e) =>
        await UpdateVideoCoverAsync(_selected, reclassify: false);

    private async void ReclassifyVideo_Click(object sender, RoutedEventArgs e) =>
        await UpdateVideoCoverAsync(_selected, reclassify: true);

    private async Task UpdateVideoCoverAsync(ClipItem? item, bool reclassify)
    {
        if (item is null) return;
        if (reclassify && item.Type != ClipType.File) return;
        if (!reclassify && item.Type != ClipType.Video) return;

        var file = item.Metadata?.Files?
            .FirstOrDefault(reference => File.Exists(reference.Path) && VideoFile.IsVideoPath(reference.Path));
        if (file is null)
        {
            StatusText.Text = "找不到视频文件";
            return;
        }

        try
        {
            StatusText.Text = "正在提取视频封面…";
            var frame = await VideoFrameExtractor.ExtractAsync(file.Path, _lifetimeCts.Token);
            if (frame is null)
            {
                StatusText.Text = "这个视频无法提取封面";
                return;
            }

            var hash = ContentHasher.Compute(frame.Png);
            var existing = await _repository.GetByHashAsync(hash, _lifetimeCts.Token);
            if (existing is not null && existing.Id != item.Id)
            {
                StatusText.Text = "已存在相同封面的视频";
                return;
            }

            var relativePath = await _blobStore
                .SaveOriginalAsync(hash, frame.Png, ".png", _lifetimeCts.Token);
            var thumbnailPath = await _blobStore
                .SaveThumbnailAsync(hash, frame.Thumbnail ?? frame.Png, _lifetimeCts.Token);

            await _repository.UpsertBlobAsync(new BlobRecord
            {
                Id = hash,
                Mime = "image/png",
                RelativePath = relativePath,
                Bytes = frame.Png.Length,
                Width = frame.Width,
                Height = frame.Height,
                ThumbRelativePath = thumbnailPath
            }, _lifetimeCts.Token);

            var metaJson = ClipMetadata.ToJson(new ClipMetadata
            {
                Width = frame.Width,
                Height = frame.Height,
                Bytes = file.Bytes,
                DurationMs = frame.DurationMs,
                Files = item.Metadata?.Files
            });
            var sizeLabel = frame.DurationMs > 0
                ? TimeSpan.FromMilliseconds(frame.DurationMs).ToString(@"mm\:ss")
                : item.SizeLabel ?? string.Empty;
            var title = System.IO.Path.GetFileName(file.Path);

            await _repository.UpdateAsVideoAsync(
                item.Id,
                hash,
                hash,
                title,
                file.Path,
                metaJson,
                sizeLabel,
                _lifetimeCts.Token);

            await ReloadAsync(refreshFilters: true);
            StatusText.Text = reclassify ? "已作为视频入库" : "封面已生成";
        }
        catch (ClipAlreadyExistsException)
        {
            StatusText.Text = "已存在相同封面";
        }
        catch (OperationCanceledException)
        {
            // 窗口关闭
        }
        catch (Exception exception)
        {
            AppLog.Error("视频封面失败", exception);
            StatusText.Text = "视频封面失败";
        }
    }

    private void Settings_Click(object sender, RoutedEventArgs e) =>
        SettingsRequested?.Invoke(this, EventArgs.Empty);

    private void Capture_Click(object sender, RoutedEventArgs e) =>
        CaptureRequested?.Invoke(this, EventArgs.Empty);

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.V || Keyboard.Modifiers != ModifierKeys.Control) return;

        // 搜索、标签、项目输入框里的 Ctrl+V 继续按粘贴处理
        if (Keyboard.FocusedElement is TextBoxBase) return;

        e.Handled = true;
        CaptureRequested?.Invoke(this, EventArgs.Empty);
    }

    private async void ReclassifyImage_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is not { Type: ClipType.File } item) return;

        var file = item.Metadata?.Files?
            .FirstOrDefault(reference => File.Exists(reference.Path) && ImageFile.IsImagePath(reference.Path));
        if (file is null)
        {
            StatusText.Text = "找不到图片文件";
            return;
        }

        try
        {
            var bitmap = LoadBitmapFull(file.Path);
            if (bitmap is null)
            {
                StatusText.Text = "图片读取失败";
                return;
            }

            var png = ImageEncoder.EncodePng(bitmap);
            var thumbnail = ImageEncoder.CreateThumbnail(bitmap) ?? png;
            var hash = ContentHasher.Compute(png);

            var existing = await _repository.GetByHashAsync(hash, _lifetimeCts.Token);
            if (existing is not null)
            {
                StatusText.Text = "已存在相同图片，可删除当前文件条目";
                return;
            }

            var relativePath = await _blobStore
                .SaveOriginalAsync(hash, png, ".png", _lifetimeCts.Token);
            var thumbnailPath = await _blobStore
                .SaveThumbnailAsync(hash, thumbnail, _lifetimeCts.Token);

            await _repository.UpsertBlobAsync(new BlobRecord
            {
                Id = hash,
                Mime = "image/png",
                RelativePath = relativePath,
                Bytes = png.Length,
                Width = bitmap.PixelWidth,
                Height = bitmap.PixelHeight,
                ThumbRelativePath = thumbnailPath
            }, _lifetimeCts.Token);

            var metaJson = ClipMetadata.ToJson(new ClipMetadata
            {
                Width = bitmap.PixelWidth,
                Height = bitmap.PixelHeight,
                Bytes = png.Length,
                Files = item.Metadata?.Files
            });
            var sizeLabel = $"{bitmap.PixelWidth}×{bitmap.PixelHeight}";
            var title = System.IO.Path.GetFileName(file.Path);

            await _repository.UpdateAsImageAsync(
                item.Id,
                hash,
                hash,
                title,
                metaJson,
                sizeLabel,
                _lifetimeCts.Token);

            await ReloadAsync(refreshFilters: true);
            StatusText.Text = "已转为图片预览";
        }
        catch (ClipAlreadyExistsException)
        {
            StatusText.Text = "已存在相同图片";
        }
        catch (OperationCanceledException)
        {
            // 窗口关闭
        }
        catch (Exception exception)
        {
            AppLog.Error("转为图片失败", exception);
            StatusText.Text = "转为图片失败";
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_closingForExit) return;

        e.Cancel = true;
        Hide();
        StatusText.Text = "已最小化到托盘，按 Ctrl+Alt+Space 打开快速面板";
    }

    protected override void OnClosed(EventArgs e)
    {
        _searchDebounce.Stop();
        _refreshDebounce.Stop();
        _lifetimeCts.Cancel();
        _loadCts?.Cancel();
        _previewCts?.Cancel();
        base.OnClosed(e);
    }

    /// <summary>预览大图在后台解码并缓存，避免切换选中项时卡住 UI 线程。</summary>
    private async Task LoadPreviewImageAsync(ClipItem item, string path, CancellationTokenSource cts)
    {
        try
        {
            var bitmap = ImageCache.Previews.TryGet(path, ImageCache.PreviewWidth);
            if (bitmap is null)
            {
                var decoded = await Task.Run(() => ImageCache.Decode(path, ImageCache.PreviewWidth), cts.Token);
                if (decoded is not null)
                {
                    ImageCache.Previews.Add(path, ImageCache.PreviewWidth, decoded);
                    bitmap = decoded;
                }
            }

            if (cts.IsCancellationRequested || !ReferenceEquals(_selected, item)) return;
            PreviewImage.Source = bitmap;
        }
        catch (OperationCanceledException)
        {
            // 选择已切换，忽略这次结果
        }
        catch (Exception exception)
        {
            AppLog.Error("预览图片加载失败", exception);
        }
    }

    private static BitmapSource? LoadBitmapFull(string path)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    private static string ShortHash(string hash) =>
        hash.Length <= 12 ? hash : hash[..12] + "…";
}
