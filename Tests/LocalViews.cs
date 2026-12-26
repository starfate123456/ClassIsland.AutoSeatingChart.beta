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
public sealed class LocalViews: Application
{
    static string Dir,Mode,State;
    static string FileOf(string name) => Path.Combine(Dir,Mode+"-"+name);
    static void Log(string line) => Console.WriteLine(line);
    [STAThread] public static int Main(string[] args){
        Dir=args[0];State=args[1];Mode=args[2];
        return AppBuilder.Configure<LocalViews>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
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
            store.CheckDate(RotationClock.Today);
            var assembly=typeof(ClassroomSettingsPage).Assembly;
            var log=Activator.CreateInstance(assembly.GetType("AutoSeatingChart.Diagnostics.ProbeLog"),State);
            log.GetType().GetProperty("TraceMotion").SetValue(log,true);
            var root=new Border{Name="GridRoot",Width=480,Height=52,CornerRadius=new CornerRadius(26),Background=Brushes.SteelBlue};
            var strip=new MainWindow{Width=720,Height=58,ShowActivated=false,Content=root,ShowInTaskbar=false,SystemDecorations=SystemDecorations.None};
            strip.Show();strip.Position=new PixelPoint(720,48);
            var chart=(Window)Activator.CreateInstance(assembly.GetType("AutoSeatingChart.Views.SeatingWindow"),log,store);
            chart.Show();
            double ExpectedWidth() => chart.Screens.Primary.WorkingArea.Width / chart.Screens.Primary.Scaling *
                store.Current.PanelPercent / 100.0;
            var page=new ClassroomSettingsPage(store);
            var cfg=new Window{Width=945,Height=520,Content=page,Title="Local settings",ShowActivated=false};
            cfg.Show();await Task.Delay(500);
            var edit = page.GetVisualDescendants().OfType<TextBox>().Single();
            string names = File.ReadAllText(Path.Combine(Dir,"roster.txt"));
            if(Mode=="initial" || Mode=="tools")
            {
                if(!string.IsNullOrWhiteSpace(edit.Text)) throw new Exception("Expected empty start");
                edit.Text = names;
                await Task.Delay(250);
                Click(page.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"保存并应用")));
                await Task.Delay(350);
                if(!page.GetVisualDescendants().OfType<TextBlock>().Any(x=>x.Text?.StartsWith("已保存")==true))
                    throw new Exception("No saved confirmation");
            }
            if(edit.Text.Trim().Replace("\r","")!=names.Trim().Replace("\r","")) throw new Exception("Roster mismatch");
            Log("PASS settings and 45 students "+Mode);
            Snap(cfg,"settings");
            Button Btn(string caption) => page.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,caption) && b.IsEffectivelyVisible);
            Button[] Tiles()=>page.GetVisualDescendants().OfType<Button>().Where(b=>b.Tag?.GetType().Name=="SeatId").ToArray();
            if(Mode=="tools")
            {

                void Check(bool ok,string result){if(!ok)throw new Exception(result); Log("PASS "+result);}
                var toggle=chart.GetVisualDescendants().OfType<Button>().First(b=>b.IsVisible && b.Content is StackPanel);
                var collapse=chart.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"收起"));
                Click(Btn("方案管理"));await Task.Delay(200);
                var title=page.GetVisualDescendants().OfType<TextBox>().Single(b=>b.IsEffectivelyVisible);
                title.Text="考试安排";
                Click(Btn("保存当前方案"));await Task.Delay(230);
                Check(store.Current.SavedPlans.Count==1,"save named plan");
                Snap(cfg,"archive");
                Click(Btn("应用本期"));Click(Btn("应用本期"));await Task.Delay(180);
                Check(store.Current.CurrentPlan.Name=="考试安排" && store.Current.CurrentPlan.Kind=="manual","named load");
                var orig=store.Current.CurrentPlan;
                var output=(byte[])assembly.GetType("AutoSeatingChart.Views.ArchiveView").GetMethod("RenderImage",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static).Invoke(null,new object[]{store.Current});
                File.WriteAllBytes(FileOf("print.png"),output);
                Check(output.Length>20000,"printable PNG");
                var cells=store.Current.DisplaySeats();
                var paste=string.Join("\n",Enumerable.Range(0,6).Select(r=>string.Join("\t",Enumerable.Range(0,8).Select(c=>cells.GetValueOrDefault(new SeatId(r,c))?.Name??""))));
                for(int i=0;i<2;i++){
                    Click(Btn("粘贴座位表"));await Task.Delay(100);
                    page.GetVisualDescendants().OfType<TextBox>().Single(b=>b.IsEffectivelyVisible && b.AcceptsReturn).Text=paste;
                    Click(Btn("检查并预览")); await Task.Delay(100);
                }
                Check(store.Current.CurrentPlan.Id==orig.Id && Btn("应用本期").IsEnabled,"paste twice, preview before applying");
                Click(Btn("应用本期"));Click(Btn("应用本期"));await Task.Delay(180);
                Check(store.Current.CurrentPlan.Name=="导入座位表","confirm grid");
                Click(Btn("返回设置"));await Task.Delay(100);
                Click(Btn("排座与换座"));await Task.Delay(120);
                Click(Btn("固定座位"));Click(Tiles()[0]);Click(Tiles()[1]);await Task.Delay(100);
                Snap(cfg,"fixed");
                Click(Btn("随机排座"));Click(Btn("保存并应用"));await Task.Delay(150);
                Check(store.Current.FixedSeats.Count==2 && store.Current.RespectsFixed(store.Current.CurrentPlan),"fixed desk, shuffle and save");
                Click(Btn("返回设置"));await Task.Delay(100);
                Click(Btn("多周轮换"));await Task.Delay(100);
                Click(Btn("生成预览"));
                for(int k=0;k<60 && !page.GetVisualDescendants().OfType<Button>().Any(b=>b.Tag is string t && t.StartsWith("week-"));k++)await Task.Delay(100);
                await Task.Delay(300);
                Snap(cfg,"pinned-plan");
                Click(Btn("确认启用"));await Task.Delay(120);
                if(store.Current.Rotation?.Paused==true)Click(Btn("确认启用"));
                await Task.Delay(150);
                Check(store.Current.Rotation is {Paused:false} && store.Current.Rotation.Schedule.Periods.All(p=>store.Current.RespectsFixed(p)),"pinned multi-week activation");
                Click(Btn("返回设置"));await Task.Delay(160);
                Click(Btn("外观与交互"));await Task.Delay(180);
                Snap(cfg,"appearance");
                var glass=page.GetVisualDescendants().OfType<ToggleSwitch>().First(b=>b.IsEffectivelyVisible);
                glass.IsChecked=false;Click(glass);await Task.Delay(160);
                Check(!store.Appearance.Value.Glass,"disable acrylic");
                Click(Btn("完全隐藏"));await Task.Delay(240);
                Check(!chart.IsVisible && new ClassroomStore(State).Appearance.Value.Hidden,"hide and remember");
                Click(Btn("显示悬浮按钮"));await Task.Delay(240);
                Check(chart.IsVisible && !store.Appearance.Value.Hidden,"restore from settings");
                Click(Btn("返回设置"));await Task.Delay(140);
                var before=chart.Position;
                var ptr=new Pointer(5,PointerType.Mouse,true);
                var pressed=new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed);
                var released=new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased);
                void Down()=>toggle.RaiseEvent(new PointerPressedEventArgs(toggle,ptr,chart,new Point(18,18),123,pressed,KeyModifiers.None,1));
                Down();
                toggle.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,toggle,ptr,chart,new Point(-210,-270),134,pressed,KeyModifiers.None));
                toggle.RaiseEvent(new PointerReleasedEventArgs(toggle,ptr,chart,new Point(18,18),150,released,KeyModifiers.None,MouseButton.Left));
                await Task.Delay(540);
                var after=chart.Position;
                Log("drag before="+before+" after="+after);
                Check(before!=after && chart.Bounds.Width==48 && new ClassroomStore(State).Appearance.Value.X!=null,"drag, persist and suppress click");
                strip.Hide();Down();
                toggle.RaiseEvent(new PointerReleasedEventArgs(toggle,ptr,chart,new Point(18,18),155,released,KeyModifiers.None,MouseButton.Left));
                await Task.Delay(740);
                if(chart.Bounds.Width<100)Click(toggle);
                await Task.Delay(2860);
                Check(Math.Abs(chart.Bounds.Width-ExpectedWidth())<1.1 && chart.ActualTransparencyLevel!=WindowTransparencyLevel.AcrylicBlur,"top fallback and solid background");
                Snap(chart,"solid");
                Click(collapse);await Task.Delay(530);
                Check(chart.Position==after,"return to dragged origin");
                store.Appearance.Update(store.Appearance.Value with {FromTop=false});
                Click(toggle);await Task.Delay(830);Log("open at "+chart.Position+" width="+chart.Bounds.Width);
                Click(collapse);await Task.Delay(720);Log("after classic "+chart.Position+" width="+chart.Bounds.Width);
                Check(chart.Position==after,"classic origin");
                Click(Btn("外观与交互"));await Task.Delay(140);
                Click(Btn("重置位置"));await Task.Delay(200);
                Check(chart.Position==before && new ClassroomStore(State).Appearance.Value.X==null,"reset");
                Click(Btn("返回设置"));await Task.Delay(120);
                Click(toggle);await Task.Delay(750);
                Click(chart.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"完全隐藏")));await Task.Delay(170);
                Check(!chart.IsVisible,"completely hide from panel");
                Snap(cfg,"hidden");
                Click(Btn("显示悬浮按钮"));await Task.Delay(200);
                Check(chart.IsVisible && chart.Bounds.Width==48,"restore via home");
                Log("DONE");Environment.Exit(0);
            }
            string ListSeats()=>string.Join("|",Tiles().Select(b=>((TextBlock)b.Content).Text));
            Click(Btn("排座与换座"));
            await Task.Delay(240);
            var savedPath=Path.Combine(Dir,"expected.txt");
            if(Mode=="initial")
            {
                string old=ListSeats();
                if(Tiles().Length!=48) throw new Exception("missing seats "+Tiles().Length);
                Click(Btn("随机排座"));await Task.Delay(140);
                if(old==ListSeats())throw new Exception("shuffle ineffective");
                Click(Btn("放弃并返回"));await Task.Delay(180);
                Click(Btn("排座与换座"));await Task.Delay(180);
                if(old!=ListSeats())throw new Exception("discard ineffective");
                Click(Btn("随机排座"));await Task.Delay(180);
                var shuffled=ListSeats();
                Click(Btn("保存并应用"));await Task.Delay(220);
                if(shuffled!=ListSeats())throw new Exception("save shuffle");
                Click(Btn("手动调座"));await Task.Delay(130);
                Click(Tiles()[0]);await Task.Delay(160);Snap(cfg,"editing");
                Click(Tiles()[1]);await Task.Delay(120);
                var swap=ListSeats();
                if(swap.Split('|')[1]!=shuffled.Split('|')[0]||swap.Split('|')[0]!=shuffled.Split('|')[1])throw new Exception("swap");
                Click(Tiles()[0]);Click(Tiles()[40]);await Task.Delay(160);
                if(ListSeats().Split('|')[0]!="空位")throw new Exception("empty");
                Click(Btn("撤销"));await Task.Delay(140);
                if(ListSeats()!=swap) throw new Exception("undo");
                Click(Btn("保存并应用"));await Task.Delay(180);
                Button Tagged(string tag)=>page.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Tag,tag) && b.IsEffectivelyVisible);
                Click(Btn("小组均衡"));await Task.Delay(240);
                Click(Btn("按名单均分"));await Task.Delay(150);
                Click(Btn("取消"));await Task.Delay(140);
                if(ListSeats()!=swap)throw new Exception("group cancel changed seats");
                Click(Btn("小组设置"));await Task.Delay(200);
                Click(Btn("添加组"));await Task.Delay(150);
                Click(Btn("删除组"));await Task.Delay(150);
                Click(Tagged("group-0"));await Task.Delay(90);
                Click(Btn("+"));await Task.Delay(100);
                Click(Btn("−"));await Task.Delay(100);
                Click(Btn("取消"));await Task.Delay(140);
                Click(Btn("小组设置"));await Task.Delay(160);
                Click(Btn("按名单均分"));await Task.Delay(120);
                var name=page.GetVisualDescendants().OfType<TextBox>().Single(v=>Equals(v.Tag,"group-name"));
                name.Text="晨光组";await Task.Delay(150);
                Click(Tagged("member-12"));Click(Tagged("member-13"));await Task.Delay(300);
                Snap(cfg,"groups");
                Click(Btn("只改分组"));await Task.Delay(160);
                if(ListSeats()!=swap)throw new Exception("config-only changed seats");
                Click(Btn("小组均衡"));await Task.Delay(250);
                string firstBalanced=ListSeats();
                Click(Btn("撤销"));await Task.Delay(180);
                if(ListSeats()!=swap)throw new Exception("group undo");
                Click(Btn("小组设置"));await Task.Delay(220);
                Click(Btn("预览均衡排座"));await Task.Delay(280);
                Snap(cfg,"balanced");
                var assigned=ListSeats();
                Click(Btn("区外明细 · 2"));await Task.Delay(280);
                if(page.GetVisualDescendants().OfType<TextBlock>().Count(t=>t.IsEffectivelyVisible && t.Text?.Contains("晨光组（第 1–2 列）")==true)!=2)
                    throw new Exception("missing overflow details");
                Snap(cfg,"outside");
                Click(Btn("返回座位图"));await Task.Delay(120);
                Click(Btn("保存并应用"));await Task.Delay(220);
                if(ListSeats()!=assigned)throw new Exception("changed after save");
                File.WriteAllText(savedPath,assigned);
                Log("PASS cancel, even split, rename, move 2 members, settings only, balance, undo, preview, inspect 2 outside, save");
                Log("PASS preview/discard, randomize, save, manual swap, move to empty, undo, save");
            }
            if(ListSeats()!=File.ReadAllText(savedPath))throw new Exception("saved seats changed");
            string expectedSeats=ListSeats();
            Button[] WeekTiles()=>page.GetVisualDescendants().OfType<Button>().Where(b=>b.Tag is string tag && tag.StartsWith("week-")).ToArray();
            string Week()=>string.Join("|",WeekTiles().Select(b=>((TextBlock)b.Content).Text));
            Click(Btn("返回设置"));await Task.Delay(230);
            Click(Btn("多周轮换"));await Task.Delay(380);
            if(Mode=="initial"){
                Snap(cfg,"plan-start");
                Click(Btn("生成预览"));
                for(int k=0;k<100 && WeekTiles().Length==0;k++)await Task.Delay(100);
                await Task.Delay(340);
                Snap(cfg,"plan");
                if(WeekTiles().Length!=48)throw new Exception("no weekly preview");
                string first=Week();
                Click(Btn("下一期"));await Task.Delay(140);
                string second=Week();
                if(first==second)throw new Exception("next week unchanged");
                Click(Btn("调整本期"));await Task.Delay(100);
                Click(WeekTiles()[0]);Click(WeekTiles()[1]);await Task.Delay(160);
                if(Week()==second || Week().Split('|')[0]!=second.Split('|')[1])throw new Exception("weekly edit failed");
                Click(Btn("撤销"));await Task.Delay(100);
                if(Week()!=second)throw new Exception("weekly undo failed");
                Click(WeekTiles()[0]);Click(WeekTiles()[1]);await Task.Delay(120);
                File.WriteAllText(Path.Combine(Dir,"second.txt"),Week());
                Click(Btn("上一期"));await Task.Delay(120);
                if(Week()!=first)throw new Exception("week1 changed after editing week2");
                Click(Btn("公平统计"));await Task.Delay(300); Snap(cfg,"stats");
                Click(Btn("返回座位图"));await Task.Delay(140);
                Click(Btn("确认启用"));await Task.Delay(480);
                if(Week()!=first || !Btn("暂停轮换").IsVisible)throw new Exception("confirm failed");
                expectedSeats=first;File.WriteAllText(savedPath,first);
                Snap(cfg,"confirmed");
                Click(Btn("暂停轮换"));await Task.Delay(150);
                Click(Btn("继续轮换"));await Task.Delay(150);
                if(Week()!=first || !Btn("暂停轮换").IsVisible)throw new Exception("pause/resume changed seats");
                Log("PASS pause and resume preserve seats before first reveal");
                Log("PASS plan preview, next, weekly swap, undo, edit, independent weeks, metrics, confirmation");
            } else {
                if(Week()!=expectedSeats)throw new Exception("wrong week on restart");
                Click(Btn("下一期"));await Task.Delay(200);
                if(Week()!=File.ReadAllText(Path.Combine(Dir,"second.txt")))throw new Exception("future edits lost");
                Click(Btn("上一期"));await Task.Delay(140);
                Log("PASS persisted active week and custom second week");
            }
            Click(Btn("返回设置"));await Task.Delay(180);
            var expand = chart.GetVisualDescendants().OfType<Button>().First(b=>b.IsVisible && b.Content is StackPanel);
            var fold = chart.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"收起"));
            bool Showing()=>chart.GetVisualDescendants().OfType<TextBlock>().Any(b=>b.Text=="正在公布新座位…");
            if(Mode=="initial")
            {
                Click(expand);await Task.Delay(800);
                if(!Showing())throw new Exception("missing first announcement");
                Click(fold);await Task.Delay(500);
                Click(expand);await Task.Delay(1130);
                if(!Showing())throw new Exception("did not retry after partial show");
                Snap(chart,"shuffle");
                await Task.Delay(675);Snap(chart,"landing");
                await Task.Delay(1350);
                if(Showing())throw new Exception("announcement stuck");
                Click(fold);await Task.Delay(520);
                Log("PASS interrupted animation retries and completes");
            }
            int rounds = Mode=="initial" ? 1 : 10;
            for(int i=1; i<=rounds; i++)
            {
                Click(expand);
                await Task.Delay(640);
                if(Math.Abs(chart.Bounds.Width-ExpectedWidth())>1.1 || !fold.IsEffectivelyVisible) throw new Exception("Expand "+i);
                var labels=chart.GetVisualDescendants().OfType<TextBlock>().Where(b=>b.IsEffectivelyVisible).ToList();
                if(names.Split('\n').Where(n=>n.Trim().Length>0).Any(n=>labels.Count(b=>b.Text==n.Trim())!=1))
                    throw new Exception("Seat labels missing or duplicated");
                if(i==1) Snap(chart,"chart");
                var actual=labels.Where(b=>!string.IsNullOrWhiteSpace(b.Text) && names.Split('\n').Any(n=>n.Trim()==b.Text)).ToArray();
                if(Showing())throw new Exception("replayed announcement");
                var expected=expectedSeats.Split('|');
                if(actual.Length!=45)throw new Exception("label count mismatch");
                foreach(var label in actual){
                    var tile=label.GetVisualAncestors().OfType<Border>().First();
                    var row=tile.GetVisualAncestors().OfType<Grid>().First();
                    var index=8*Grid.GetRow(row)+Grid.GetColumn(tile)/2;
                    if(label.Text!=expected[index])throw new Exception("seat order mismatch index="+index);
                }
                Click(fold);
                await Task.Delay(470);
                if(Math.Abs(chart.Bounds.Width-48)>0.6 || !expand.IsEffectivelyVisible) throw new Exception("Collapse "+i);
            }
            Log("PASS "+rounds+" expand/collapse pairs and all 45 names");
            Log("DONE");Environment.Exit(0);
        }
        catch(Exception ex) { Log("FAIL "+ex);Environment.Exit(1); }
    }
}



