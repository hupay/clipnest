using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ClipNest.App.Services;
using ClipNest.Core.Diagnostics;
using ClipNest.Core.Models;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace ClipNest.App;

public partial class QuickPanelWindow : Window
{
    private const string DefaultHint = "↑↓ 选择 · Enter 复制 · Esc 关闭";

    private readonly AppStateService _state;
    private readonly ObservableCollection<ClipItem> _items = new();
    private readonly DispatcherTimer _searchDebounce;
    private readonly DispatcherTimer _statusTimer;

    private CancellationTokenSource? _loadCts;
    private bool _suppressSearch;

    public QuickPanelWindow(AppStateService state)
    {
        InitializeComponent();

        _state = state;
        ResultsList.ItemsSource = _items;

        _searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        _searchDebounce.Tick += async (_, _) =>
        {
            _searchDebounce.Stop();
            await LoadAsync(SearchBox.Text.Trim());
        };

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer.Stop();
            FooterHint.Text = DefaultHint;
        };

        Closed += (_, _) =>
        {
            _searchDebounce.Stop();
            _statusTimer.Stop();
            _loadCts?.Cancel();
        };
    }

    public void ShowPanel()
    {
        _suppressSearch = true;
        SearchBox.Text = string.Empty;
        _suppressSearch = false;
        SearchWatermark.Visibility = Visibility.Visible;
        FooterHint.Text = DefaultHint;
        _statusTimer.Stop();
        _items.Clear();

        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + Math.Max(60, (area.Height - Height) * 0.18);

        Show();
        Activate();
        _ = LoadAsync(string.Empty);
        Dispatcher.InvokeAsync(() => SearchBox.Focus(), DispatcherPriority.Input);
    }

    private async Task LoadAsync(string query)
    {
        _loadCts?.Cancel();
        var cts = new CancellationTokenSource();
        _loadCts = cts;

        try
        {
            var results = await _state.Repository.SearchAsync(
                new ClipQuery(string.IsNullOrWhiteSpace(query) ? null : query, null, false, 12),
                cts.Token);

            if (cts.IsCancellationRequested) return;

            _items.Clear();
            foreach (var item in results) _items.Add(item);

            EmptyState.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ResultsList.Visibility = _items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            ResultsList.SelectedIndex = _items.Count > 0 ? 0 : -1;
            if (ResultsList.SelectedItem is not null)
                ResultsList.ScrollIntoView(ResultsList.SelectedItem);
        }
        catch (OperationCanceledException)
        {
            // 新的搜索已经发起
        }
        catch (Exception exception)
        {
            AppLog.Error("快速面板加载失败", exception);
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchWatermark.Visibility = string.IsNullOrEmpty(SearchBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (_suppressSearch) return;

        _searchDebounce.Stop();
        _searchDebounce.Start();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Hide();
                e.Handled = true;
                break;

            case Key.Up:
                MoveSelection(-1);
                e.Handled = true;
                break;

            case Key.Down:
                MoveSelection(1);
                e.Handled = true;
                break;

            case Key.Enter:
                CopySelected();
                e.Handled = true;
                break;
        }
    }

    private void MoveSelection(int delta)
    {
        if (_items.Count == 0) return;

        var index = ResultsList.SelectedIndex;
        index = index < 0 ? 0 : Math.Clamp(index + delta, 0, _items.Count - 1);
        ResultsList.SelectedIndex = index;

        if (ResultsList.SelectedItem is not null)
            ResultsList.ScrollIntoView(ResultsList.SelectedItem);
    }

    private void CopySelected()
    {
        if (ResultsList.SelectedItem is ClipItem item)
            CopyItem(item);
    }

    private void CopyItem(ClipItem item)
    {
        if (ClipItemClipboard.TryCopy(item, out var error))
        {
            Hide();
            return;
        }

        FooterHint.Text = error ?? "复制失败";
        _statusTimer.Stop();
        _statusTimer.Start();
    }

    private void ResultsList_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source) return;

        if (ItemsControl.ContainerFromElement(ResultsList, source) is ListBoxItem { DataContext: ClipItem item })
            CopyItem(item);
    }

    private void OnDeactivated(object? sender, EventArgs e) => Hide();
}
