using AutoSeatingChart.Interop;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Threading;

namespace AutoSeatingChart.Views;

internal sealed partial class SeatingWindow
{
    private readonly DispatcherTimer _dismiss = new() { Interval=TimeSpan.FromMilliseconds(16) };
    private PixelRect _origin;
    private bool _fromTop, _suppressClick, _escapeDown, _leftDown, _requestGlass, _glassUnavailable;
    private IPointer? _pointer;
    private PixelPoint _down;
    private Point _hold;

    private void SetupInteraction()
    {
        _button.AddHandler(PointerPressedEvent, StartDrag, RoutingStrategies.Tunnel, true);
        _button.AddHandler(PointerMovedEvent, Drag, RoutingStrategies.Tunnel, true);
        _button.AddHandler(PointerReleasedEvent, EndDrag, RoutingStrategies.Tunnel, true);
        _button.PointerCaptureLost += (_, _) => _pointer = null;
        _view.HideChart.Click += (_, _) => _store.Appearance.Update(_store.Appearance.Value with { Hidden = true });
        _dismiss.Tick += DismissTick;
        _store.Appearance.Changed += ApplyAppearance;
        Screens.Changed += ScreensChanged;
        Opened += (_, _) =>
        {
            if (_store.Appearance.Value.Hidden) Dispatcher.UIThread.Post(ApplyAppearance);
        };
        PropertyChanged += (_, e) =>
        {
            if (e.Property == ActualTransparencyLevelProperty) RefreshMaterial();
        };
    }

    private void RemoveInteraction()
    {
        _dismiss.Stop();
        _store.Appearance.Changed -= ApplyAppearance;
        Screens.Changed -= ScreensChanged;
    }

    private void ScreensChanged(object? sender, EventArgs e) => RefreshLayout();

    private Screen? PreferredScreen()
    {
        var opt = _store.Appearance.Value;
        if (opt.Screen != null)
            return Screens.All.FirstOrDefault(s => s.DisplayName == opt.Screen) ?? Screens.Primary;
        return Screens.ScreenFromWindow(this) ?? Screens.Primary;
    }

    private static PixelPoint ClampButton(PixelPoint p, PixelRect area, PixelSize size) => new(
        Math.Clamp(p.X, area.X, Math.Max(area.X,area.Right-size.Width)),
        Math.Clamp(p.Y, area.Y, Math.Max(area.Y,area.Bottom-size.Height)));

    private void StartDrag(object? sender, PointerPressedEventArgs e)
    {
        if (_expanded || _animating || _pointer != null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _suppressClick = false;
        _pointer = e.Pointer;
        _hold = e.GetPosition(this);
        _down = this.PointToScreen(_hold);
    }

    private void Drag(object? sender, PointerEventArgs e)
    {
        if (e.Pointer != _pointer || _animating || _expanded) return;
        var now = this.PointToScreen(e.GetPosition(this));
        var screen = Screens.ScreenFromPoint(now) ?? PreferredScreen();
        if (screen == null) return;
        if (!_suppressClick && Math.Max(Math.Abs(now.X-_down.X),Math.Abs(now.Y-_down.Y)) < 7 * _scale) return;
        _suppressClick = true;
        double factor = screen.Scaling;
        int pixels = (int)Math.Round(Small*factor);
        var desired = new PixelPoint(now.X-(int)Math.Round(_hold.X*factor),now.Y-(int)Math.Round(_hold.Y*factor));
        var size = new PixelSize(pixels,pixels);
        var p = ClampButton(desired,screen.WorkingArea,size);
        if (PlaceNative(p,size)) _collapsedPosition = p;
    }

    private void EndDrag(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer != _pointer) return;
        _pointer = null;
        if (!_suppressClick) return;
        RememberPosition(_collapsedPosition);
    }

    private void RememberPosition(PixelPoint position)
    {
        var screen = Screens.ScreenFromPoint(position) ?? PreferredScreen();
        if (screen == null) return;
        var area = screen.WorkingArea;
        var options = _store.Appearance.Value with
        {
            Screen = screen.DisplayName, X = (position.X-area.X)/screen.Scaling, Y = (position.Y-area.Y)/screen.Scaling
        };
        _store.Appearance.Update(options, false);
        if (area != _workArea || screen.Scaling != _scale) RefreshLayout();
        else PlaceNative(_collapsedPosition=ClampButton(position,area,_small),_small);
        _log.Write($"[1.0] button moved {_collapsedPosition}");
    }

    private void ApplyAppearance()
    {
        EndRollCall();
        if (_animating) { _appearancePending=true; return; }
        if (_store.Appearance.Value.Hidden)
        {
            if (_shuffling) StopReveal(false);
            if (_expanded) Finish(false);
            if (IsVisible) Hide();
            return;
        }
        if (!IsVisible) Show();
        if (!_expanded && PreferredScreen() is { } screen && screen.WorkingArea==_workArea && screen.Scaling==_scale)
        {
            PositionButton(_workArea, _scale);
            PlaceNative(_collapsedPosition, _small);
            if (_pendingRefresh) RefreshLayout();
            return;
        }
        RefreshLayout();
    }

    private void PositionButton(PixelRect area, double scale)
    {
        var inset = (int)Math.Round(36 * scale);
        var pref = _store.Appearance.Value;
        var desired = pref.X is { } x && pref.Y is { } y
            ? new PixelPoint(area.X+(int)Math.Round(x * scale),area.Y+(int)Math.Round(y * scale))
            : new PixelPoint(Math.Max(area.Right-inset,_expandedPosition.X+_large.Width)-_small.Width,
                Math.Max(area.Bottom-inset,_expandedPosition.Y+_large.Height)-_small.Height);
        _collapsedPosition = ClampButton(desired, area, _small);
    }

    private bool _appearancePending;

    private PixelPoint CenteredPosition => new(
        _workArea.X + (_workArea.Width - _large.Width) / 2,
        _workArea.Y + (_workArea.Height - _large.Height) / 2);

    private void FindOrigin()
    {
        _island.Reset();
        _fromTop = _store.Appearance.Value.FromTop;
        if (!_expanded) _expandedPosition = CenteredPosition;
        _origin = new PixelRect(_collapsedPosition, _small);
        if (!_fromTop)
        {
            if (_log.TraceMotion) _log.Write($"[1.0] source=button origin={_origin}");
            return;
        }

        var source = IslandSource.Read(_workArea, new PixelRect(_expandedPosition, _large), _scale);
        _origin = source.Bounds;
        // 先把舞台移至能容纳课表的位置，动画过程中不移动系统窗口。
        if (!_expanded) _expandedPosition = source.Fit(_expandedPosition, _large);
        _island.Begin(source, _expandedPosition, _scale, _preview);
        if (_log.TraceMotion)
            _log.Write($"[1.0] source={source.Kind} origin={_origin} parts={source.Parts.Length} image={source.Image != null}");
    }

    private void RefreshMaterial()
    {
        var active = _requestGlass && ActualTransparencyLevel==WindowTransparencyLevel.AcrylicBlur;
        _view.SetMaterial(active);
    }

    private void SetGlass(bool enabled)
    {
        bool request = enabled && !_glassUnavailable && OperatingSystem.IsWindowsVersionAtLeast(10,0,17134);
        if (_requestGlass == request) return;
        _requestGlass = request;
        try
        {
            TransparencyLevelHint = request
                ? [WindowTransparencyLevel.AcrylicBlur,WindowTransparencyLevel.Transparent]
                : [WindowTransparencyLevel.Transparent];
        }
        catch (Exception ex)
        {
            _glassUnavailable = true;
            _requestGlass = false;
            _log.Write("[1.0] using solid material "+ex.GetType().Name);
        }
        RefreshMaterial();
        _log.Write($"[1.0] acrylic requested={request} actual={ActualTransparencyLevel}");
    }

    // 仅展开时检查两个按键的当前状态，不安装键盘钩子，不截获课件输入。
    private void WatchDismiss(bool expanded)
    {
        _dismiss.Stop();
        if (!expanded) return;
        _leftDown = Win32.LeftDown();
        _escapeDown = Win32.EscapeDown();
        _dismiss.Start();
    }

    private void DismissTick(object? sender, EventArgs e)
    {
        if (!_expanded || _animating || !IsVisible) return;
        bool esc=Win32.EscapeDown(), left=Win32.LeftDown();
        bool outside = _store.Appearance.Value.DismissOutside && left && !_leftDown &&
            Win32.GetCursorPos(out var p) && !new PixelRect(_expandedPosition,_large).Contains(new PixelPoint(p.X,p.Y));
        bool dismiss = (esc && !_escapeDown) || outside;
        _leftDown=left; _escapeDown=esc;
        if (dismiss) OnButtonClick(_view.Collapse,new RoutedEventArgs(Button.ClickEvent));
    }
}
