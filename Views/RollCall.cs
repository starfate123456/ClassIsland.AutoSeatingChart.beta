using AutoSeatingChart.Seating;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ClassIsland.Shared;

namespace AutoSeatingChart.Views;

internal sealed partial class SeatingWindow
{
    private readonly DispatcherTimer _rollTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private IDisposable? _rollEvents;
    private bool _rollOpened;
    private int _pickGeneration;

    private void AttachRollCall()
    {
        _rollTimer.Tick += (_, _) => EndRollCall();
        _rollEvents = MenuItem.ClickEvent.AddClassHandler<MenuItem>(OnPickerClick, handledEventsToo: true);
        Closed += (_, _) =>
        {
            _rollEvents?.Dispose();
            _rollEvents = null;
            EndRollCall(false);
        };
    }

    // 只响应这个插件自己的两个菜单项。通过实际窗口所在的加载上下文定位服务，
    // 不加载第二份程序集，不读配置，不修改点名结果，不订阅启动时的历史姓名。
    private void OnPickerClick(MenuItem item, RoutedEventArgs args)
    {
        if (!IsVisible || !_store.Appearance.Value.LinkPicker || _store.Appearance.Value.Hidden ||
            args.Source != item || item.Header is not ("抽一人" or "抽两人")) return;
        try
        {
            if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime app) return;
            var window = app.Windows.FirstOrDefault(w => w.IsVisible &&
                w.GetType().FullName == "EntertainingIsland.Views.LuckyPickerWindow" &&
                w.GetType().Assembly.GetName().Name == "EntertainingIsland");
            if (window == null || !window.GetVisualDescendants().OfType<Button>().Any(b =>
                    b.Name == "PickButton" && b.ContextFlyout is MenuFlyout menu && menu.Items.Contains(item))) return;

            EndRollCall();
            var serviceType = window.GetType().Assembly.GetType("EntertainingIsland.Services.LuckyPickerService");
            if (serviceType == null || IAppHost.Host?.Services.GetService(serviceType) is not { } service) return;
            int number = item.Header as string == "抽一人" ? 1 : 2;
            int current = _pickGeneration;
            // 类事件先于点名器自己的 Click 处理器。因此推迟到本次同步抽取结束再读取。
            Dispatcher.UIThread.Post(() =>
            {
                if (_rollEvents == null || current != _pickGeneration) return;
                try
                {
                    if (serviceType.GetProperty("Names")?.GetValue(service) is not IEnumerable<string> source ||
                        serviceType.GetProperty("LastPicked")?.GetValue(service) is not string result) return;
                    if (RollCallMatcher.TryMatch(source, result, number, out var names))
                        ShowPick(names);
                }
                catch (Exception) { EndRollCall(); }
            });
        }
        catch (Exception) { /* 第三方接口变更时不干扰原点名器。 */ }
    }

    private void ShowPick(string[] names)
    {
        if (!_nativeApplied || !IsVisible || _animating || _shuffling || _pointer != null ||
            !_store.Appearance.Value.LinkPicker || _store.Appearance.Value.Hidden ||
            _pendingRefresh || !_view.HasSeats || _store.Current.Rotation?.Pending != null) return;
        // 已校验的当前方案中每位学生恰好占一个座位，直接查找目标，避免重建两张字典。
        if (_store.Current.CurrentPlan is not { } plan) return;
        var targets = new List<SeatId>(names.Length);
        foreach (var name in names)
        {
            Guid studentId = Guid.Empty;
            foreach (var student in _store.Current.Students)
            {
                if (student.Name.Trim() != name) continue;
                if (studentId != Guid.Empty) return;
                studentId = student.Id;
            }
            if (studentId == Guid.Empty ||
                plan.Assignments.Find(a => a.StudentId == studentId) is not { } match) return;
            targets.Add(match.Seat);
        }

        if (!_expanded)
        {
            _expandedPosition = CenteredPosition;
            Finish(true);
            if (!_expanded) return;
            _rollOpened = true;
        }
        if (!_view.Highlight(targets)) { EndRollCall(); return; }
        _rollTimer.Start();
    }

    private void EndRollCall(bool restore = true)
    {
        _pickGeneration++;
        _rollTimer.Stop();
        _view.ClearHighlight();
        bool close = _rollOpened && restore && _expanded && !_animating;
        _rollOpened = false;
        if (close) Finish(false);
    }
}

internal sealed partial class SeatingPanel
{
    private static readonly IBrush PickBrush = Brush.Parse("#1556C9");
    private static readonly BoxShadows PickShadow = BoxShadows.Parse("0 4 12 0 #55235CB9");
    private readonly List<(Border Tile, double Opacity)> _dimmed = [];
    private Action? _restoreRoll;
    public bool Highlight(IReadOnlyList<SeatId> targets)
    {
        ClearHighlight();
        if (targets.Count == 0 || targets.Any(id => !_tiles.TryGetValue(id, out var b) ||
            b.Child is not TextBlock)) return false;

        var originalNote = _note.Text;
        _restoreRoll = () => _note.Text = originalNote;
        var labels = new List<string>();
        foreach (var (seat, tile) in _tiles)
        {
            var opacity = tile.Opacity;
            if (!targets.Contains(seat))
            {
                _dimmed.Add((tile, opacity));
                tile.Opacity = .46;
                continue;
            }
            var text = (TextBlock)tile.Child!;
            var bg = tile.Background;
            var fg = text.Foreground;
            var weight = text.FontWeight;
            var shadow = tile.BoxShadow;
            _restoreRoll += () =>
            {
                text.Foreground = fg;
                tile.Background = bg;
                text.FontWeight = weight;
                tile.BoxShadow = shadow;
            };
            tile.Background = PickBrush;
            tile.BoxShadow = PickShadow;
            text.Foreground = Brushes.White;
            text.FontWeight = FontWeight.Bold;
            labels.Add($"{text.Text}  第 {seat.Row + 1} 排  第 {seat.Col + 1} 列");
        }
        _note.Text = string.Join("    ·    ", labels);
        return true;
    }

    public void ClearHighlight()
    {
        foreach (var (tile, opacity) in _dimmed) tile.Opacity = opacity;
        _dimmed.Clear();
        _restoreRoll?.Invoke();
        _restoreRoll = null;
    }
}
