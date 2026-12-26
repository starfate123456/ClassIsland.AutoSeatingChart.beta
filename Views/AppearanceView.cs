using AutoSeatingChart.Seating;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AutoSeatingChart.Views;

internal sealed class AppearanceView : ScrollViewer
{
    public AppearanceView(DisplayPreferences prefs, Action close)
    {
        var options = prefs.Value;
        var from = new ComboBox
        {
            ItemsSource = new[]{"顶部主界面","悬浮按钮原位"},
            SelectedIndex=options.FromTop ? 0 : 1, Width=176, MinHeight=42
        };
        var glass = new ToggleSwitch { IsChecked=options.Glass, OnContent="自动", OffContent="关闭" };
        var outside = new ToggleSwitch { IsChecked=options.DismissOutside, OnContent="开启", OffContent="关闭" };
        var picker = new ToggleSwitch { IsChecked=options.LinkPicker, OnContent="开启", OffContent="关闭" };

        var reset = new Button { Content="重置位置", MinHeight=42 };
        var hide = new Button { MinHeight=42 };
        var back = new Button { Content="返回设置", MinHeight=42 };
        var status = new TextBlock { TextWrapping=TextWrapping.Wrap, VerticalAlignment=VerticalAlignment.Center };
        void Update() => hide.Content=prefs.Value.Hidden ? "显示悬浮按钮" : "完全隐藏";
        Update();
        void Save(DisplayOptions changed)
        {
            status.Text=prefs.Update(changed) ? "设置已生效" : "本次已生效，但未能保存。请检查配置目录权限。";
            Update();
        }
        from.SelectionChanged+=(_,_)=>Save(prefs.Value with { FromTop=from.SelectedIndex==0 });
        glass.Click+=(_,_)=>Save(prefs.Value with {Glass=glass.IsChecked==true});
        picker.Click+=(_,_)=>Save(prefs.Value with {LinkPicker=picker.IsChecked==true});
        outside.Click+=(_,_)=>Save(prefs.Value with {DismissOutside=outside.IsChecked==true});
        reset.Click+=(_,_)=>Save(prefs.Value with {Screen=null,X=null,Y=null,Hidden=false});
        hide.Click+=(_,_)=>Save(prefs.Value with {Hidden=!prefs.Value.Hidden});
        back.Click+=(_,_)=>close();
        AttachedToVisualTree+=(_,_)=>prefs.Changed+=Update;
        DetachedFromVisualTree+=(_,_)=>prefs.Changed-=Update;
        var stack=new StackPanel {Spacing=10,Margin=new Thickness(2,8,16,8)};
        stack.Children.Add(new TextBlock{Text="外观与交互",FontSize=21,FontWeight=FontWeight.SemiBold});
        void Option(string title, string explanation, Control widget)
        {
            var row = new Grid { ColumnDefinitions=new ColumnDefinitions("*,Auto"),MinHeight=70 };
            row.Children.Add(new StackPanel
            {
                Spacing=4,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,16,0),
                Children={
                    new TextBlock{ Text=title,FontSize=16,FontWeight=FontWeight.SemiBold },
                    new TextBlock{ Text=explanation,TextWrapping=TextWrapping.Wrap,Opacity=.78 }
                }
            });
            Grid.SetColumn(widget,1);
            widget.VerticalAlignment=VerticalAlignment.Center;
            row.Children.Add(widget);
            stack.Children.Add(new Border{Child=row,Padding=new Thickness(16,6),
                Background=Brush.Parse("#1286A5C3"),CornerRadius=new CornerRadius(12)});
        }
        Option("展开位置","点击小方钮查看座位。找不到同屏主界面时，会从顶部中央展开。",from);
        Option("亚克力效果","系统不支持时使用浅色背景。若大屏出现闪烁或卡顿，可关闭此项。",glass);
        Option("点外部收起","点到面板外时收起，点击仍会传给课件。也可以按 Esc 或点「收起」。",outside);
        Option("点名联动","EntertainingIsland 抽一人或两人后，高亮座位 1 秒。重名或尚未公布时跳过。",picker);
        Option("悬浮按钮","拖动可更改位置。隐藏后在此页或插件设置首页恢复。",new StackPanel
        {
            Orientation=Orientation.Horizontal,Spacing=8,Children={reset,hide}
        });
        stack.Children.Add(new StackPanel{ Orientation=Orientation.Horizontal,Spacing=16,Children={back,status} });
        Content=stack;
    }
}
