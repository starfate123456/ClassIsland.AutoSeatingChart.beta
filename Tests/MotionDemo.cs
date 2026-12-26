using System; using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AutoSeatingChart.Views;
using AutoSeatingChart.Seating;
using FluentAvalonia.Styling;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Input.Raw;

public sealed class MainWindow: Window { }
public sealed class MotionDemo: Application
{
    static string Dir,Mode,State;
    static string FileOf(string name) => Path.Combine(Dir,Mode+"-"+name);
    static void Log(string line) => Console.WriteLine(line);
    [STAThread] public static int Main(string[] args){
        Dir=args[0];State=args[1];Mode=args[2];
        return AppBuilder.Configure<MotionDemo>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    }
    public override void Initialize()=>Styles.Add(new FluentAvaloniaTheme());
    public override void OnFrameworkInitializationCompleted(){
        base.OnFrameworkInitializationCompleted();
        Dispatcher.UIThread.Post(Run);
    }
    static void Snap(Window win,string name)
    {
        var b = win.Bounds;
        Log(name+" "+b.Width+" x "+b.Height);
        using var img = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(b.Width),(int)Math.Ceiling(b.Height)));
        img.Render(win);
        img.Save(FileOf(name+".png"));
    }
    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static async void Run()
    {
        try
        {
            var store=new ClassroomStore(State);
            store.Appearance.Update(new DisplayOptions(Glass:false));
            if(store.Current.Students.Count!=45)throw new Exception("Expected synthetic examples");
            var assembly=typeof(ClassroomSettingsPage).Assembly;
            var log=Activator.CreateInstance(assembly.GetType("AutoSeatingChart.Diagnostics.ProbeLog"),State);
            log.GetType().GetProperty("TraceMotion").SetValue(log,true);
            var root=new StackPanel{Name="GridRoot", Orientation=Avalonia.Layout.Orientation.Horizontal,
                Spacing=8, Width=676, Height=52};
            Border Pill(double w,string caption,int size)
            {
                var pill = new Border { Width=w, Height=52, CornerRadius=new CornerRadius(26),
                    Background=Brush.Parse("#EAF3FF"),
                    Child=new TextBlock{ Text=caption, Foreground=Brush.Parse("#173956"),
                        VerticalAlignment=Avalonia.Layout.VerticalAlignment.Center,
                        HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Center,
                        FontFamily=new FontFamily("Microsoft YaHei UI"), FontWeight=FontWeight.SemiBold, FontSize=size }};
                pill.Classes.Add("line-background");
                root.Children.Add(pill);
                return pill;
            }
            Pill(136,"08:30",24); Pill(342,"语文     数学     英语     物理",19); Pill(182,"下课  ·  09:10",18);
            var strip=new MainWindow{Width=800,Height=58,ShowActivated=false,Content=root,ShowInTaskbar=false,SystemDecorations=SystemDecorations.None};
            strip.Show();
            var screen=strip.Screens.Primary;
            var desktop=screen.WorkingArea;
            strip.Position=new PixelPoint(desktop.X+(desktop.Width-(int)(800*screen.Scaling))/2,desktop.Y+(int)(17*screen.Scaling));
            var chart=(Window)Activator.CreateInstance(assembly.GetType("AutoSeatingChart.Views.SeatingWindow"),log,store);
            chart.Show();
            await Task.Delay(390);
            // 从正式窗口的图标工厂导出插件清单所用的方形图标，不依赖图形编辑器。
            var factory=chart.GetType().GetMethod("CreateIcon",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
            var appIcon=new Border{Width=48,Height=48,CornerRadius=new CornerRadius(13),
                Background=Brush.Parse("#255BB1"),
                Child=(Control)factory.Invoke(null,null)};
            appIcon.Child.HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Center;
            appIcon.Child.VerticalAlignment=Avalonia.Layout.VerticalAlignment.Center;
            appIcon.Measure(new Size(48,48));
            appIcon.Arrange(new Rect(0,0,48,48));
            using(var iconBitmap=new RenderTargetBitmap(new PixelSize(512,512),new Vector(1024,1024))){
                iconBitmap.Render(appIcon);
                iconBitmap.Save(Path.Combine(Dir,"icon.png"));
            }
            var toggle=chart.GetVisualDescendants().OfType<Button>().First(b=>b.IsVisible && b.Content is StackPanel);
            Click(toggle);await Task.Delay(830);
            var draw=chart.GetType().GetMethod("DrawProgress",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
            var position=chart.Position;
            var area=chart.Screens.Primary.WorkingArea;
            double dpi=chart.Screens.Primary.Scaling;
            double w=area.Width/dpi,h=area.Height/dpi;
            Canvas.SetLeft(toggle,chart.Bounds.Width-48);
            Canvas.SetTop(toggle,chart.Bounds.Height-48);
            toggle.IsVisible=true;
            await Task.Delay(180);
            var bg=new LinearGradientBrush{
                StartPoint=RelativePoint.TopLeft,EndPoint=RelativePoint.BottomRight,
                GradientStops=new GradientStops{
                    new(Color.Parse("#8DB2D1"),0), new(Color.Parse("#ADC8D5"),.65),new(Color.Parse("#94BDB7"),1)
                }
            };
            var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
            void Check(bool value,string what){if(!value)throw new Exception(what);Log("PASS "+what);}
            var locate=chart.GetType().GetMethod("FindOrigin",flags);
            var field=chart.GetType().GetField("_origin",flags);
            var island=chart.GetType().GetField("_island",flags).GetValue(chart);
            var held=island.GetType().GetField("_source",flags);
            Check(held.GetValue(island)==null,"source released after open");
            var origin=root.PointToScreen(default);
            var goal=new PixelRect(origin,new PixelSize((int)Math.Round(676*dpi),(int)Math.Round(52*dpi)));
            Check((PixelRect)field.GetValue(chart)==goal, "uses visible pills, not the 800 DIP window");
            locate.Invoke(chart,null);
            var source=held.GetValue(island);
            Check(((Array)source.GetType().GetProperty("Parts").GetValue(source)).Length==3,"three visible components");
            Check(source.GetType().GetProperty("Image").GetValue(source)!=null,"strip visual retained during morph");
            var place=new Rect((origin.X-area.X)/dpi,(origin.Y-area.Y)/dpi,676,52);
            using var backdrop=new RenderTargetBitmap(new PixelSize(1352,104),new Vector(192,192));
            backdrop.Render(root);
            double zoom=900/w;
            for(int i=0;i<=23;i++)
            {
                double progress=i/23.0;
                draw.Invoke(chart,new object[]{progress});
                using var body=new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(chart.Bounds.Width),(int)Math.Ceiling(chart.Bounds.Height)));
                body.Render(chart);
                using var frame=new RenderTargetBitmap(new PixelSize(900,(int)Math.Ceiling(h*zoom)),new Vector(96*zoom,96*zoom));
                using(var dc=frame.CreateDrawingContext())
                {
                    dc.FillRectangle(bg,new Rect(0,0,w,h+1));
                    dc.DrawImage(backdrop,new Rect(0,0,backdrop.PixelSize.Width,backdrop.PixelSize.Height),place);
                    dc.DrawImage(body,new Rect((position.X-area.X)/dpi,(position.Y-area.Y)/dpi,chart.Bounds.Width,chart.Bounds.Height));
                }
                frame.Save(Path.Combine(Dir,"frame"+i.ToString("D2")+".png"));
            }
            Log("PASS actual plugin DrawProgress, simulated host strip, 24 source frames");
            var collapse=chart.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"收起"));
            strip.Position=new PixelPoint(strip.Position.X+88,strip.Position.Y);
            await Task.Delay(140);
            var end=root.PointToScreen(default);
            Click(collapse);
            await Task.Delay(600);
            Check(((PixelRect)field.GetValue(chart)).Position==end && end!=origin,"re-read source on collapse");
            Check(held.GetValue(island)==null,"source released after close");
            var row1=new Border{Name="BackgroundBorder",Width=400,Height=36,Background=Brushes.White};
            var row2=new Border{Name="BackgroundBorder",Width=520,Height=36,Background=Brushes.White};
            var invisible=new Border{Name="BackgroundBorder",Width=720,Height=25,Opacity=0};
            strip.Height=120;
            strip.Content=new StackPanel{Name="GridRoot", Children={row1,row2,invisible}};
            strip.Position=new PixelPoint(strip.Position.X, area.Y);
            await Task.Delay(180);
            locate.Invoke(chart,null);
            var measured=(PixelRect)field.GetValue(chart);
            Check(measured.Width==(int)Math.Round(520*dpi) && measured.Height==(int)Math.Round(72*dpi) &&
                measured.Position.Y==row1.PointToScreen(default).Y,"two rows, transparent component excluded");
            var stage=(PixelPoint)chart.GetType().GetField("_expandedPosition",flags).GetValue(chart);
            Check(stage.Y==area.Y,"top edge inside canvas");
            strip.Hide();locate.Invoke(chart,null);
            Check(((PixelRect)field.GetValue(chart)).Width==(int)(218*dpi),"hidden strip, centered fallback");
            var motion=assembly.GetType("AutoSeatingChart.Views.IslandMotion");
            var frameAt=motion.GetMethod("Frame");
            foreach(var anchor in new[]{new Rect(0,0,675,52),new Rect(400,7,280,83),new Rect(1040,0,160,44)})
            {
                var last=anchor;
                for(int n=0;n<=1000;n++){
                    double t=n/1000d;
                    var rect=(Rect)frameAt.Invoke(null,new object[]{anchor,new Size(1200,680),t});
                    if (rect.X>last.X+.0001 || rect.Y>last.Y+.0001 || rect.Right<last.Right-.0001 ||
                        rect.Bottom<last.Bottom-.0001 || (n==0 && rect!=anchor))throw new Exception("nonmonotone frame");
                    last=rect;
                }
                Check(last==new Rect(0,0,1200,680),"1001 steps, edge continuity and endpoints "+anchor);
            }
            Environment.Exit(0);
        }
        catch(Exception ex){Log("FAIL "+ex);Environment.Exit(1);}
    }
}
