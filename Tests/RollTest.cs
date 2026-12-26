using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AutoSeatingChart.Views;
using AutoSeatingChart.Seating;
using ClassIsland.Shared;
using Microsoft.Extensions.Hosting;
using FluentAvalonia.Styling;

sealed class PickerHost : IHost, IServiceProvider
{
    public object Service;
    public IServiceProvider Services => this;
    public object GetService(Type t) => t == Service.GetType() ? Service : null;
    public void Dispose() {}
    public Task StartAsync(CancellationToken ct) => Task.CompletedTask;
    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}

public sealed class RollTest : Application
{
    static string Dir;
    [STAThread] public static int Main(string[] args)
    {
        Dir=args[0];
        return AppBuilder.Configure<RollTest>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    }
    public override void Initialize()=>Styles.Add(new FluentAvaloniaTheme());
    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        Dispatcher.UIThread.Post(Run);
    }
    static void Check(bool ok,string s)
    {
        if(!ok)throw new Exception(s);
        Console.WriteLine("PASS "+s);
    }
    static async void Run()
    {
        try
        {
            var state=Path.Combine(Dir,Guid.NewGuid().ToString());
            Directory.CreateDirectory(state);
            File.Copy(Path.Combine(Dir,"synthetic.json"),Path.Combine(state,"classroom.json"));
            File.WriteAllText(Path.Combine(state,"ui.json"),"{\"Glass\":false,\"FromTop\":true}");
            var store=new ClassroomStore(state);
            Check(store.Appearance.Value.LinkPicker && store.Current.Students.Count==45,"old ui defaults and synthetic roster");
            var saved=File.ReadAllText(Path.Combine(state,"classroom.json"));
            var assembly=typeof(ClassroomSettingsPage).Assembly;
            var log=Activator.CreateInstance(assembly.GetType("AutoSeatingChart.Diagnostics.ProbeLog"),state);
            var chart=(Window)Activator.CreateInstance(assembly.GetType("AutoSeatingChart.Views.SeatingWindow"),log,store);
            chart.Show();
            var lib=System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory,"EntertainingIsland.dll"));
            object Make(string type,params object[] args)=>Activator.CreateInstance(lib.GetType("EntertainingIsland."+type,true),args);
            var prefs=Make("Models.LuckyPickerSettings");
            void SetRoster(string names)=>prefs.GetType().GetProperty("NameListText").SetValue(prefs,names);
            SetRoster("何川");
            var service=Make("Services.LuckyPickerService",prefs);
            IAppHost.Host=new PickerHost{Service=service};
            var picker=(Window)Make("Views.LuckyPickerWindow");
            picker.GetType().GetMethod("Initialize").Invoke(picker,new[]{prefs,service,null});
            picker.Show();
            await Task.Delay(490);
            var trigger=picker.GetVisualDescendants().OfType<Button>().Single(b=>b.Name=="PickButton");
            var menu=(MenuFlyout)trigger.ContextFlyout;
            var single=menu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,"抽一人"));
            var pair=menu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,"抽两人"));
            void Pick(MenuItem m)=>m.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var origin=chart.Position;
            bool ClosedChart()=>Math.Abs(chart.Bounds.Width-48)<1.1;
            string Picks()=>string.Join("、",chart.GetVisualDescendants().OfType<Border>().Where(t=>t.Background is ISolidColorBrush b &&
                b.Color==Color.Parse("#1556C9") && t.Child is TextBlock).Select(t=>((TextBlock)t.Child).Text));
            void SaveImage(string file)
            {
                using var img=new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(chart.Bounds.Width),(int)Math.Ceiling(chart.Bounds.Height)));
                img.Render(chart);img.Save(Path.Combine(Dir,file+".png"));
            }
            Check(ClosedChart(),"no startup flash");
            var clock=System.Diagnostics.Stopwatch.StartNew();
            Pick(single);await Task.Delay(320);
            Check(!ClosedChart() && Picks()=="何川","real single menu, real LuckyPickerService and exact highlight");
            SaveImage("single");
            while(!ClosedChart() && clock.ElapsedMilliseconds<1800)await Task.Delay(15);
            Check(ClosedChart() && chart.Position==origin && Picks()=="" && clock.ElapsedMilliseconds>=980 &&
                clock.ElapsedMilliseconds<1450,"return to button "+clock.ElapsedMilliseconds+"ms");
            Pick(single);await Task.Delay(260);
            Check(Picks()=="何川","same person twice");
            SetRoster("何川\n董璇");Pick(pair);await Task.Delay(330);
            Check(Picks()=="何川、董璇","real double menu and two matching seats");
            SaveImage("pair");
            await Task.Delay(795);
            Check(ClosedChart(),"double automatically dismissed");
            SetRoster("何川");Pick(single);await Task.Delay(220);
            SetRoster("董璇");Pick(single);await Task.Delay(240);
            Check(Picks()=="董璇","rapid repick replaces highlight");
            await Task.Delay(860);
            Check(ClosedChart() && Picks()=="","rapid repick closes cleanly");
            SetRoster("何川");Pick(single);await Task.Delay(210);
            store.Appearance.Update(store.Appearance.Value with{LinkPicker=false});
            await Task.Delay(140);
            Check(ClosedChart() && Picks()=="","disable while highlighted restores chart");
            store.Appearance.Update(store.Appearance.Value with{LinkPicker=true});
            SetRoster("何川");Pick(pair);await Task.Delay(130);
            Check(ClosedChart(),"insufficient roster cannot repeat stale result");
            SetRoster("陌生姓名");Pick(single);await Task.Delay(160);
            Check(ClosedChart(),"unmatched skipped");
            SetRoster("何川");store.Appearance.Update(store.Appearance.Value with{LinkPicker=false});
            Pick(single);await Task.Delay(150);
            Check(ClosedChart() && !new ClassroomStore(state).Appearance.Value.LinkPicker,"off switch persisted");
            store.Appearance.Update(store.Appearance.Value with{LinkPicker=true,Hidden=true});
            Pick(single);await Task.Delay(140);
            Check(!chart.IsVisible,"completely hidden stays hidden");
            store.Appearance.Update(store.Appearance.Value with{Hidden=false});
            await Task.Delay(200);
            var btn=chart.GetVisualDescendants().OfType<Button>().Single(b=>b.Content is StackPanel && b.IsVisible);
            btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(820);
            Pick(single); await Task.Delay(215);
            Check(!ClosedChart() && Picks()=="何川","highlight already open chart");
            await Task.Delay(950);
            Check(Picks()=="" && !ClosedChart(),"manual chart stays open");
            chart.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"收起")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(600);
            Check(File.ReadAllText(Path.Combine(state,"classroom.json"))==saved,"no seating data written on pick");
            var old=store.Current;
            var changed=old.Students.Select((s,i)=>i==0?s with{Name="何川"}:s).ToList();
            Check(store.Save(old with{Students=changed})==null,"create ambiguous names");
            Pick(single);await Task.Delay(200);Check(ClosedChart(),"ambiguous name skipped");
            var today=RotationClock.Today;
            var plan=RotationPlanner.Generate(old,today,1,2,1337);
            Check(store.Save(old)==null && store.Confirm(store.Current,plan,today)==null,"confirm synthetic plan");
            Pick(single);await Task.Delay(300);
            Check(ClosedChart() && store.Current.Rotation.Pending==0,"no unannounced result exposed");
            Check(!File.ReadAllText(Path.Combine(state,"island.log")).Contains("何川"),"no name in diagnostics");
            chart.Close();picker.Close();
            Console.WriteLine("DONE");Environment.Exit(0);
        }
        catch(Exception ex){Console.WriteLine("FAIL "+ex);Environment.Exit(1);}
    }
}
