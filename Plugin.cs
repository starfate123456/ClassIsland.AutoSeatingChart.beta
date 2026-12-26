using AutoSeatingChart.Seating;
using AutoSeatingChart.Diagnostics;
using AutoSeatingChart.Views;
using Avalonia.Threading;
using ClassIsland.Core;
using ClassIsland.Core.Abstractions;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Extensions.Registry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AutoSeatingChart;

[PluginEntrance]
public class Plugin : PluginBase
{
    private SeatingWindow? _window;
    private ProbeLog _log = null!;
    private ClassroomStore _store = null!;

    public override void Initialize(HostBuilderContext context, IServiceCollection services)
    {
        _store = new ClassroomStore(PluginConfigFolder);
        services.AddSingleton(_store);
        services.AddSettingsPage<ClassroomSettingsPage>();

        var log = new ProbeLog(PluginConfigFolder);
        _log = log;
        log.Write($"=== AutoSeatingChart {typeof(Plugin).Assembly.GetName().Version} start ===");
        if (_store.Notice != null) log.Write(_store.Notice);

        var app = AppBase.Current;
        if (app is null)
        {
            log.Write("[1.0][FAIL] AppBase.Current 为 null，无法订阅 AppStarted");
            return;
        }

        app.AppStarted += OnAppStarted;
        log.Write("已订阅 AppBase.AppStarted");
    }

    private void OnAppStarted(object? sender, EventArgs e)
    {
        // AppStarted 由宿主在 UI 线程触发，这里再确认一次，避免将来宿主改实现后踩坑。
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnAppStarted(sender, e));
            return;
        }

        try
        {
            if (_window != null) return;
            void CheckRotation()
            {
                if (_store.CheckDate(RotationClock.Today) is { } issue) _log.Write("[1.0] " + issue);
            }
            CheckRotation();
            _window = new SeatingWindow(_log, _store);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            timer.Tick += (_, _) => CheckRotation();
            _window.Closed += (_, _) => timer.Stop();
            if (!_store.Appearance.Value.Hidden) _window.Show();
            timer.Start();
            _log.Write(_window.IsVisible ? "[1.0] 座位表窗口已显示" : "[1.0] 按偏好保持隐藏");
        }
        catch (Exception ex)
        {
            _log.Write("[1.0][FAIL] 创建/显示窗口失败：" + ex);
        }
    }
}
