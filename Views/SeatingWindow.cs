using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using AutoSeatingChart.Diagnostics;
using AutoSeatingChart.Interop;
using AutoSeatingChart.Seating;

namespace AutoSeatingChart.Views;

/// <summary>
/// 只读悬浮窗，设置页保存后重新计算面板尺寸与预览。
/// </summary>
internal sealed partial class SeatingWindow : Window
{
    private readonly ProbeLog _log;
    private readonly List<string> _samples = new(40);
    private readonly Button _button;
    private readonly Border _panel;
    private readonly ClassroomStore _store;
    private readonly SeatingPanel _view = new();
    private bool _pendingRefresh;
    private bool _shuffling;
    private int _playback;
    private readonly Stopwatch _showClock = new();
    private PixelPoint _expandedPosition;
    private PixelPoint _collapsedPosition;
    private PixelRect _workArea;
    private double _scale;
    private readonly SolidColorBrush _surface = new(Color.FromRgb(37, 91, 177));
    private readonly Stopwatch _clock = new();
    private const double OpenMs = 370, CloseMs = 275;
    private double _duration, _motionMs, _lastFrameMs;
    private readonly MatrixTransform _shape = new();
    private readonly Border _backdrop;
    private readonly IslandSurface _island = new();
    private readonly PanelPreview _preview = new() { Opacity = 0 };
    private int _layoutVersion;
    private PixelSize _stage;
    private int _nativeResizes;
    private const int Small = 48;
    private bool _expanded;
    private bool _animating;
    private int _frames;
    private PixelSize _small, _large;

    // 必须保活：委托被 GC 回收后，窗口过程会指向已释放的 thunk，下一次消息就会崩。
    private Win32.WndProcDelegate? _wndProc;
    private IntPtr _originalWndProc;
    private IntPtr _hwnd;
    private bool _nativeApplied;
    private bool _inEnsure;
    private bool _shellRefreshed;
    private int _openedCount;
    private int _clickCount;
    private int _mouseActivateCount;
    private long _lastStyleLogged = -1;

    public SeatingWindow(ProbeLog log, ClassroomStore store)
    {
        _log = log;
        _store = store;

        Title = "AutoSeatingChart · 座位表";
        Width = Height = Small;
        CanResize = false;
        SystemDecorations = SystemDecorations.None;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];

        _button = new Button
        {
            Content = CreateIcon(),
            Width = Small, Height = Small, Focusable = false,
            Padding = new Thickness(0),
            MinWidth = 0,
            MinHeight = 0,
            FontSize = 18,
            Foreground = Brushes.White,
            Background = _surface,
            Opacity = 0.90,
            CornerRadius = new CornerRadius(13),
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        _button.Click += OnButtonClick;
        _button.AddHandler(PointerPressedEvent, OnButtonPointerPressed, RoutingStrategies.Tunnel);

        Avalonia.Automation.AutomationProperties.SetName(_button, "展开座位表");
        _view.Collapse.Click += OnButtonClick;
        _view.Collapse.AddHandler(PointerPressedEvent, OnButtonPointerPressed, RoutingStrategies.Tunnel);
        _view.Collapse.Focusable = false;
        SetupInteraction();
        AttachRollCall();
        _backdrop = new Border
        {
            Child = _preview,
            Background = SeatingPanel.CreatePaper(false),
            RenderTransformOrigin = RelativePoint.TopLeft,
            RenderTransform = _shape, IsHitTestVisible = false, Opacity = 0
        };
        _panel = new Border
        {
            Child = _view, RenderTransform = _shape, RenderTransformOrigin = RelativePoint.TopLeft,
            Opacity = 0, IsHitTestVisible = false
        };
        // 固定最终布局。收起时由真正的 48 DIP 窗口裁切，绝不留下透明全屏窗口挡住课件。
        Content = new Canvas { ClipToBounds = true, Children = { _backdrop, _panel, _island, _button } };
        Opened += OnWindowOpened;
        _store.Changed += RefreshLayout;
        Closed += (_, _) =>
        {
            RemoveInteraction();
            _island.Reset();
            _playback++;
            _view.Shuffle.Dispose();
            _layoutVersion++;
            _preview.Dispose();
            _animating = false;
            _store.Changed -= RefreshLayout;
        };
    }

    private static Control CreateIcon()
    {
        var icon = new StackPanel { Spacing = 3 };
        icon.Children.Add(new Border
        {
            Width = 17, Height = 4, Background = Brush.Parse("#C9E5FF"),
            CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 0, 2),
            HorizontalAlignment = HorizontalAlignment.Center
        });
        for (int i = 0; i < 2; i++)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
            for (int c = 0; c < 3; c++)
                row.Children.Add(new Border { Width = 7, Height = 6, CornerRadius = new CornerRadius(2), Background = Brushes.White });
            icon.Children.Add(row);
        }
        return icon;
    }

    private void RefreshLayout()
    {
        EndRollCall();
        // 上课时若刚好跨期，已展开的旧表保留到老师收起，不在屏幕上自动播放。
        if (_animating || (_expanded && _store.Current.Rotation is { Pending: not null }))
        {
            _pendingRefresh = true;
            return;
        }
        if (_shuffling) StopReveal(false);
        _pendingRefresh = false;
        if (!_nativeApplied || !PlaceWindow()) return;
        Finish(_expanded);
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        try
        {
            _openedCount++;
            var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;

            _log.Write($"[1.0] Opened #{_openedCount} hwnd=0x{hwnd:X} size={Width}x{Height} " +
                 $"position={Position} actualTransparency={ActualTransparencyLevel} " +
                 $"topmost={Topmost} showInTaskbar={ShowInTaskbar} showActivated={ShowActivated} " +
                 $"isActive={IsActive}");

            if (hwnd == IntPtr.Zero)
            {
                _log.Write("[1.0][FAIL] 无法获取 HWND");
                return;
            }

            if (_hwnd != IntPtr.Zero && _hwnd != hwnd)
            {
                _log.Write($"[1.0][WARN] HWND 发生变化 0x{_hwnd:X} -> 0x{hwnd:X}，重新安装样式与钩子");
                _wndProc = null;
                _originalWndProc = IntPtr.Zero;
                _nativeApplied = false;
            }

            _hwnd = hwnd;

            if (_nativeApplied)
            {
                _log.Write("[1.0] 已初始化过，跳过重复安装");
                return;
            }

            if (!PlaceWindow()) return;
            _nativeApplied = true;
            InstallWndProcHook();
            EnsureNativeStyles("初次安装");
            RefreshShellWindowList();
        }
        catch (Exception ex)
        {
            _log.Write("[1.0][FAIL] OnWindowOpened: " + ex);
        }
    }

    private bool PlaceWindow()
    {
        var screen = PreferredScreen();
        if (screen is null)
        {
            _log.Write("[1.0][FAIL] 取不到显示器，无法确认可用范围");
            return false;
        }

        var area = screen.WorkingArea;
        var scale = screen.Scaling <= 0 ? 1.0 : screen.Scaling;
        var oldArea = _workArea;
        var oldSize = _large;
        _workArea = area;
        _scale = scale;
        int Pixels(double dips) => (int)Math.Round(dips * scale);
        _small = new PixelSize(Math.Min(Pixels(Small), area.Width), Math.Min(Pixels(Small), area.Height));
        double factor = _store.Current.PanelPercent / 100.0;
        _large = new PixelSize((int)Math.Round(area.Width * factor), (int)Math.Round(area.Height * factor));
        if (!_expanded || area != oldArea || oldSize != _large)
            _expandedPosition = CenteredPosition;
        PositionButton(area,scale);
        _stage = _large;
        _island.Width = _panel.Width = _backdrop.Width = _large.Width / scale;
        _island.Height = _panel.Height = _backdrop.Height = _large.Height / scale;
        if (!_nativeApplied) Position = _collapsedPosition;
        _preview.Dispose();
        _view.Prepare(_store.Current, _large.Width / scale, _large.Height / scale, _store.Notice);
        var version = ++_layoutVersion;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (version == _layoutVersion && !_animating) CapturePreview();
        }, Avalonia.Threading.DispatcherPriority.Loaded);
        _log.Write($"[1.0] area={area} scale={scale} position={_expandedPosition} pixels={_small} to {_large}");
        return true;
    }

    /// <summary>
    /// 把 WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE 补回窗口，并重新声明置顶。
    /// Avalonia 只要自己调用一次 Show() 就会整体覆盖扩展样式，所以这个方法必须是幂等、可反复调用的。
    /// </summary>
    private void EnsureNativeStyles(string reason)
    {
        if (_hwnd == IntPtr.Zero || _inEnsure)
        {
            return;
        }

        _inEnsure = true;
        try
        {
            var before = Win32.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE);
            var want = before | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE;

            if (want != before)
            {
                Win32.SetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE, want);
            }

            // 置顶单独声明一次，保证补样式之后仍然在最上层。
            Win32.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0,
                Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_FRAMECHANGED);

            var after = Win32.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE);
            if (after != _lastStyleLogged)
            {
                _lastStyleLogged = after;
                _log.Write($"[1.0] EXSTYLE({reason}) 0x{before:X} -> 0x{after:X} " +
                     $"toolwindow={(after & Win32.WS_EX_TOOLWINDOW) != 0} " +
                     $"noactivate={(after & Win32.WS_EX_NOACTIVATE) != 0}");
            }
        }
        catch (Exception ex)
        {
            _log.Write("[1.0][WARN] EnsureNativeStyles: " + ex.Message);
        }
        finally
        {
            _inEnsure = false;
        }
    }

    /// <summary>
    /// 扩展样式是在窗口创建之后才加上的，shell 只有在窗口隐藏/显示时才会重新决定任务栏按钮去留。
    /// 这里用原生 ShowWindow 触发，不经过 Avalonia 的 Show()，避免它覆盖样式。
    /// </summary>
    private void RefreshShellWindowList()
    {
        if (_shellRefreshed || _hwnd == IntPtr.Zero)
        {
            return;
        }

        _shellRefreshed = true;
        EnsureNativeStyles("刷新前");
        Win32.ShowWindow(_hwnd, Win32.SW_HIDE);
        Win32.ShowWindow(_hwnd, Win32.SW_SHOWNOACTIVATE);
        EnsureNativeStyles("刷新后");

        var ex = Win32.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE);
        _log.Write($"[1.0] 任务栏刷新完成 EXSTYLE=0x{ex:X} isActive={IsActive} foreground=0x{Win32.GetForegroundWindow():X}");
    }

    private void InstallWndProcHook()
    {
        try
        {
            _wndProc = WndProcHook;
            var pointer = Marshal.GetFunctionPointerForDelegate(_wndProc);
            _originalWndProc = Win32.SetWindowProc(_hwnd, pointer);
            _log.Write($"[1.0] WndProc 子类化完成 original=0x{_originalWndProc:X}");
        }
        catch (Exception ex)
        {
            _log.Write("[1.0][FAIL] WndProc 子类化失败: " + ex);
        }
    }

    private IntPtr WndProcHook(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        // 未处理异常穿过托管/非托管边界会直接结束进程，这里必须兜住。
        try
        {
            if (msg == Win32.WM_POINTERACTIVATE) return new IntPtr(Win32.PA_NOACTIVATE);
            if (msg == Win32.WM_ACTIVATE)
                _log.Write($"[1.0] WM_ACTIVATE state={wParam.ToInt64() & 0xffff} self={Win32.GetForegroundWindow() == hWnd}");
            if (msg == Win32.WM_MOUSEACTIVATE)
            {
                _mouseActivateCount++;
                if (_mouseActivateCount <= 10)
                {
                    _log.Write($"[1.0] WM_MOUSEACTIVATE -> MA_NOACTIVATE (#{_mouseActivateCount})");
                }

                return new IntPtr(Win32.MA_NOACTIVATE);
            }
        }
        catch (Exception ex)
        {
            _log.Write("[1.0][WARN] WndProcHook: " + ex.Message);
        }

        var result = Win32.CallOriginal(_originalWndProc, hWnd, msg, wParam, lParam);

        // 先让 Avalonia 处理完，再补样式：它是在自己的处理流程里覆盖扩展样式的。
        if (msg == Win32.WM_SHOWWINDOW || msg == Win32.WM_STYLECHANGED)
        {
            EnsureNativeStyles($"WM_{msg:X4} 后");
        }

        return result;
    }

    private void CapturePreview()
    {
        if (_preview.Ready || _rollTimer.IsEnabled) return;
        try
        {
            _preview.Capture(_view, _store.Current.Students.Count == 0 ? 0 : _store.Current.Rows);
            _log.Write($"[1.0] preview ready={_preview.Ready}");
        }
        catch (Exception ex)
        {
            _preview.Dispose();
            _log.Write($"[1.0] preview fallback={ex.GetType().Name}");
        }
    }

    private void OnButtonPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_log.TraceMotion) _log.Write($"[1.0][POINTER_DOWN] foreground=0x{Win32.GetForegroundWindow():X} hwnd=0x{_hwnd:X} isActive={IsActive}");
    }

    private void OnButtonClick(object? sender, RoutedEventArgs e)
    {
        if (_animating || !_nativeApplied || _small.Width <= 0) return;
        if (sender == _button && _suppressClick) return;
        EndRollCall(false);
        _dismiss.Stop();
        if (_expanded) SetGlass(false);
        if (!_expanded && _store.CheckDate(RotationClock.Today) is { } issue) _log.Write("[1.0] " + issue);
        if (_shuffling) StopReveal(false);
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen != null && (screen.WorkingArea != _workArea || screen.Scaling != _scale))
            RefreshLayout();
        FindOrigin();
        _clickCount++;
        _frames = 0;
        _animating = true;
        _nativeResizes = 0;
        _samples.Clear();
        Sample("before");
        _duration = _fromTop
            ? (_expanded ? IslandMotion.CloseMs : IslandMotion.OpenMs)
            : (_expanded ? CloseMs : OpenMs);
        _button.IsHitTestVisible = _panel.IsHitTestVisible = false;
        // 移动和调整系统窗口只在边界发生。第一个合成帧之后才计时，避免首帧布局吞掉动画。
        if (!PlaceNative(_expandedPosition, _stage)) { Finish(_expanded); return; }
        Canvas.SetLeft(_button, (_collapsedPosition.X - _expandedPosition.X) / _scale);
        Canvas.SetTop(_button, (_collapsedPosition.Y - _expandedPosition.Y) / _scale);
        _button.IsVisible = true;
        _clock.Restart();
        DrawProgress(_expanded ? 1 : 0);
        RequestAnimationFrame(_ =>
        {
            if (!_animating) return;
            CapturePreview();
            Sample("ready");
            _motionMs = _lastFrameMs = 0;
            _clock.Restart();
            Animate(TimeSpan.Zero);
        });
    }

    private void Animate(TimeSpan _)
    {
        if (!_animating) return;
        double now = _clock.Elapsed.TotalMilliseconds;
        // 如果系统忙了几个刷新周期，允许稍晚到达终点，避免下一帧突然跳过一大截。
        _motionMs += Math.Min(20, now - _lastFrameMs);
        _lastFrameMs = now;
        double t = Math.Min(1, _motionMs / _duration);
        double fraction = _expanded ? 1 - t : t;
        DrawProgress(fraction);
        _frames++;
        if (t < 1)
        {
            Sample("during");
            RequestAnimationFrame(Animate);
            return;
        }

        _clock.Stop();
        Finish(!_expanded);
        Sample("after");
        if (_log.TraceMotion) _log.WriteBlock(string.Join(Environment.NewLine, _samples));
        if (_appearancePending) { _appearancePending=false; ApplyAppearance(); if (!IsVisible) return; }
        if (_pendingRefresh) RefreshLayout();
        else if (_expanded) BeginReveal();
    }

    private void StopReveal(bool finished)
    {
        _playback++;
        _shuffling = false;
        _showClock.Stop();
        _view.EndShuffle(_store.Current.CurrentPlan?.Name, finished);
        if (!finished) _log.Write("[1.0] reveal canceled; still pending");
    }

    private void BeginReveal()
    {
        if (_store.Current.Rotation is not { Pending: int period } state || !_view.HasSeats) return;
        var id = state.Schedule.Id;
        int token = ++_playback;
        try
        {
            if (!_view.BeginShuffle(_store.Current))
            {
                _view.EndShuffle(_store.Current.CurrentPlan?.Name, true);
                _log.Write("[1.0] reveal not ready; retry on next open");
                return;
            }
        }
        catch (Exception ex)
        {
            _view.EndShuffle(_store.Current.CurrentPlan?.Name, true);
            _log.Write("[1.0] reveal fallback " + ex.GetType().Name);
            return;
        }
        _log.Write($"[1.0] reveal begin period={period + 1}");
        _shuffling = true;
        _showClock.Restart();
        void Tick(TimeSpan time)
        {
            if (token != _playback || !_shuffling || !_expanded) return;
            var progress = Math.Min(1, _showClock.Elapsed.TotalMilliseconds / 2000);
            _view.Shuffle.ShowAt(progress);
            if (progress < 1) { RequestAnimationFrame(Tick); return; }
            // 最终画面完整呈现后再提交标记。中断、换期和写盘失败均不能误标。
            RequestAnimationFrame(_ =>
            {
                if (token != _playback || !_shuffling || !_expanded) return;
                StopReveal(true);
                if (_store.Current.Rotation is not { } now || now.Schedule.Id != id || now.Pending != period) return;
                if (_store.Announce(id, period) is { } error)
                    _log.Write("[1.0] 公布记录保存失败 " + error);
                else _log.Write($"[1.0] reveal complete period={period + 1} ms={_showClock.ElapsedMilliseconds}");
            });
        }
        RequestAnimationFrame(Tick);
    }

    private bool PlaceNative(PixelPoint position, PixelSize size)
    {
        if (Win32.GetWindowRect(_hwnd, out var rect) && rect.Left == position.X && rect.Top == position.Y &&
            rect.Right - rect.Left == size.Width && rect.Bottom - rect.Top == size.Height) return true;
        _nativeResizes++;
        if (Win32.SetWindowPos(_hwnd, IntPtr.Zero, position.X, position.Y, size.Width, size.Height,
                Win32.SWP_NOACTIVATE | Win32.SWP_NOZORDER)) return true;
        _log.Write($"[1.0][FAIL] SetWindowPos error={Marshal.GetLastWin32Error()}");
        return false;
    }

    private void Finish(bool expanded)
    {
        _animating = false;
        if (!PlaceNative(expanded ? _expandedPosition : _collapsedPosition, expanded ? _large : _small))
        {
            expanded = false;
            PlaceNative(_collapsedPosition, _small);
        }
        _expanded = expanded;
        DrawProgress(expanded ? 1 : 0);
        _island.Reset();
        Canvas.SetLeft(_button, 0);
        Canvas.SetTop(_button, 0);
        _button.IsHitTestVisible = _button.IsVisible = !expanded;
        _panel.IsHitTestVisible = expanded;
        SetGlass(expanded && _store.Appearance.Value.Glass);
        WatchDismiss(expanded);
    }

    private static double Ease(double value)
    {
        var p = Math.Clamp(value, 0, 1);
        return p * p * (3 - 2 * p);
    }

    // 整体变换绘制层，背景与文字同步。文字始终按最终宽度排版，避免动画期间换行。
    private void DrawProgress(double t)
    {
        double width = Math.Max(1, _large.Width), height = Math.Max(1, _large.Height);
        if (_fromTop)
        {
            _shape.Matrix = Matrix.Identity;
            _backdrop.Opacity = 0;
            _button.Opacity = .90 * (1 - Ease(t / .17));
            _island.ShowAt(t);
            _panel.Opacity = _preview.Ready ? (t >= 1 ? 1 : 0) : Ease((t - .78) / .22);
            if (!_preview.Ready || t >= 1) _view.Reveal(t);
            return;
        }
        var origin = _origin.Width > 0 ? _origin : new PixelRect(_collapsedPosition,_small);
        double kx = 1 - Ease(t), ky = kx;
        double sx = 1 - kx * (1 - origin.Width / width);
        double sy = 1 - ky * (1 - origin.Height / height);
        _shape.Matrix = new Matrix(sx, 0, 0, sy,
            kx * (origin.X - _expandedPosition.X) / _scale,
            ky * (origin.Y - _expandedPosition.Y) / _scale);
        // 反向补偿横纵缩放，起点保持胶囊圆角，不把两端压扁。
        if (t > 0 && t < 1)
        {
            var radius = Math.Min(23 + 4 * ky, Math.Min(width*sx, height*sy) / (2 * _scale));
            _backdrop.Clip = new RectangleGeometry(new Rect(0,0,width/_scale,height/_scale),
                radius/sx, radius/sy);
        }
        _backdrop.Opacity = t >= 1 ? 0 : Ease(t / .13);
        _button.Opacity = .90 * (1 - Ease(t / .19));
        if (_preview.Ready)
        {
            _preview.ShowAt(t);
            _panel.Opacity = t >= 1 ? 1 : 0;
        }
        else
        {
            _panel.Opacity = Ease((t - .34) / .44);
            _view.Reveal(t);
        }
    }

    private void Sample(string phase)
    {
        if (!_log.TraceMotion) return;
        if (!Win32.GetWindowRect(_hwnd, out var r))
        {
            _log.Write($"[1.0][FAIL] GetWindowRect #{_clickCount} {phase}");
            return;
        }
        long style = Win32.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE);
        var foreground = Win32.GetForegroundWindow();
        // 按帧记录现场，结束后只写一次磁盘，避免文件操作阻塞下一帧。
        _samples.Add(ProbeLog.FormatLine($"[1.0] #{_clickCount} {phase} ms={(phase == "before" ? 0 : _clock.ElapsedMilliseconds)} " +
             $"frame={_frames} rect={r.Left},{r.Top},{r.Right},{r.Bottom} ex=0x{style:X} " +
             $"fg=0x{foreground:X} self={foreground == _hwnd} visible={Win32.IsWindowVisible(_hwnd)} " +
             $"transparency={ActualTransparencyLevel} opacity={_panel.Opacity:F3} native={_nativeResizes} sx={(_fromTop ? _island.ScaleX : _shape.Matrix.M11):F4} sy={(_fromTop ? _island.ScaleY : _shape.Matrix.M22):F4}"));
    }
}
