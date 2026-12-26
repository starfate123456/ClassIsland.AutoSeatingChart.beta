using AutoSeatingChart.Seating;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace AutoSeatingChart.Views;

internal sealed class ArchiveView : Grid
{
    private sealed record Item(string Label, SeatingPlan? Plan, bool Named=false)
    {
        public override string ToString() => Label;
    }

    private readonly ClassroomStore _store;
    private readonly Action<bool> _close;
    private readonly ListBox _list = new();
    private readonly TextBlock _status = new() {TextWrapping=TextWrapping.Wrap, VerticalAlignment=VerticalAlignment.Center};
    private readonly TextBox _title = new() {Watermark="输入方案名称",MaxLength=40,Width=202,MinHeight=40};
    private readonly Grid _preview = new() {Margin=new Thickness(12,0,4,0)};
    private readonly Button _activate, _delete, _png;
    private readonly TextBox _paste = new()
    {
        AcceptsReturn=true, AcceptsTab=true, Watermark="从电子表格复制整块座位区域，粘贴到这里。第一行靠近讲台，空位留空。重名请填学号。"
    };
    private Classroom? _pendingBackup;
    private SeatingPlan? _selection;
    private Classroom _basis;
    private string? _confirm;
    private bool _binding;
    private bool _imported;

    public ArchiveView(ClassroomStore store, Action<bool> close)
    {
        _store=store;
        _basis=store.Current;
        _close=close;
        RowDefinitions=new RowDefinitions("Auto,*,Auto,Auto");
        var top = new WrapPanel();
        top.Children.Add(_title);
        top.Children.Add(Make("保存当前方案",SaveNamed));
        top.Children.Add(Make("粘贴座位表",Paste));
        top.Children.Add(Make("备份班级",()=>_ = Export(false)));
        top.Children.Add(Make("恢复备份",()=>_ = Import()));
        Children.Add(top);

        var body = new Grid {ColumnDefinitions=new ColumnDefinitions("218,*"),Margin=new Thickness(0,8)};
        _list.SelectionChanged+=(_,_)=>{ if (!_binding) SelectPlan(); };
        body.Children.Add(_list);
        SetColumn(_preview,1);
        body.Children.Add(_preview);
        SetRow(body,1); Children.Add(body);

        var actions=new WrapPanel();
        actions.Children.Add(_activate=Make("应用本期",Activate));
        _activate.Classes.Add("accent");
        actions.Children.Add(_delete=Make("删除方案",Delete));
        actions.Children.Add(_png=Make("导出图片",()=>_ = Export(true)));
        actions.Children.Add(Make("返回设置",()=>_close(_imported)));
        SetRow(actions,2); Children.Add(actions);
        _status.MinHeight=42;
        SetRow(_status,3); Children.Add(_status);
        Reload();
    }

    private static Button Make(string title, Action run)
    {
        var button=new Button { Content=title,MinHeight=40,Margin=new Thickness(6,0,0,4) };
        button.Click+=(_,_)=>run();
        return button;
    }

    private void Reload(Guid? select=null)
    {
        _basis=_store.Current;
        var data=_basis;
        var items=new List<Item>{new("当前座位",data.CurrentPlan)};
        items.AddRange(data.SavedPlans.AsEnumerable().Reverse().Select(p=>new Item(p.Name,p,true)));
        items.AddRange(data.Backups.AsEnumerable().Reverse().Select(b=>
            new Item($"历史 · {b.SavedAt.LocalDateTime:MM-dd HH:mm}",b.Plan)));
        _binding=true;
        _list.ItemsSource=items;
        _list.SelectedIndex=select==null ? 0 : Math.Max(0,items.FindIndex(x=>x.Plan?.Id==select));
        _binding=false;
        SelectPlan();
    }

    private bool Stale()
    {
        if (_basis==_store.Current) return false;
        Reload();
        _status.Text="当前座位已更新，请重新核对。";
        return true;
    }

    private void SelectPlan()
    {
        if (_list.SelectedItem is not Item entry) return;
        _delete.IsVisible=entry.Named;
        Preview(_basis,entry.Plan,_list.SelectedIndex>0);
    }

    private void Preview(Classroom data, SeatingPlan? plan, bool canLoad, bool backup=false)
    {
        _pendingBackup=backup ? data : null;
        _confirm=null;
        _selection=null;
        _preview.Children.Clear();
        _activate.Content=backup ? "确认恢复班级" : "应用本期";
        _activate.IsEnabled=_png.IsEnabled=false;
        string? issue = plan==null ? "请先在设置页保存学生名单。" :
            (data with {CurrentPlan=plan}).Validate();
        if (issue!=null)
        {
            _status.Text=issue;
            _preview.Children.Add(new TextBlock{Text=issue,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap});
            return;
        }
        _selection=plan;
        var panel=new SeatingPanel();
        panel.PrepareExport(data with {CurrentPlan=plan},1360,806);
        _preview.Children.Add(new Viewbox {Stretch=Stretch.Uniform,Child=panel});
        _png.IsEnabled=true;
        _activate.IsEnabled=canLoad;
        _status.Text=backup ? $"待恢复 · {data.Students.Count} 人，{data.Rows} 排 {data.Cols} 列，{data.SavedPlans.Count} 个命名方案。导入后轮换先暂停。"
            : canLoad ? "预览中。应用后只改变本期座位，原轮换计划继续保留。"
            : $"已保存 {data.SavedPlans.Count} 个命名方案，保留 {data.Backups.Count} 份轮换前的历史。导出图片可用于打印。";
    }

    private void SaveNamed()
    {
        if (Stale()) return;
        if (_store.SaveNamed(_title.Text) is { } error) { _status.Text=error; return; }
        _title.Text="";
        Reload(_store.Current.SavedPlans[^1].Id);
        _status.Text="已保存当前实际座位。";
    }

    private bool Confirm(string key, string message)
    {
        if (_confirm==key) { _confirm=null; return true; }
        _confirm=key; _status.Text=message; return false;
    }

    private void Activate()
    {
        if (Stale() || _selection==null) return;
        if (_pendingBackup is { } incoming)
        {
            if (!Confirm("restore","再次点「确认恢复班级」会替换当前名单、方案和历史，并放弃未保存的设置。建议先备份班级。")) return;
            if (_store.ReplaceFromBackup(incoming) is { } issue) { _status.Text=issue; return; }
            _imported=true;
            Reload();
            _status.Text="已恢复班级。需要轮换时，请进入「多周轮换」检查日期并继续。";
            return;
        }
        if (!Confirm("load","请核对预览，再次点「应用本期」替换当前座位。")) return;
        if (_store.Activate(_selection) is { } error) { _status.Text=error; return; }
        Reload();
        _status.Text="已应用，下一期仍按计划切换。";
    }

    private void Delete()
    {
        if (Stale() || _list.SelectedItem is not Item {Named:true,Plan:{ } plan}) return;
        if (!Confirm("delete",$"再次点「删除方案」将删除「{plan.Name}」，当前座位不变。")) return;
        if (_store.RemoveNamed(plan.Id) is { } error) { _status.Text=error; return; }
        Reload();
        _status.Text="已删除所选方案。";
    }

    private void Unselect()
    {
        _list.SelectedIndex=-1;
        _delete.IsVisible=false;
        _confirm=null;
    }

    private void Paste()
    {
        if (Stale()) return;
        Unselect();
        _pendingBackup=null;
        _selection=null;
        _activate.IsEnabled=_png.IsEnabled=false;
        _preview.Children.Clear();
        if (_paste.Parent is Grid former) former.Children.Remove(_paste);
        var editor=new Grid{RowDefinitions=new RowDefinitions("*,Auto")};
        _paste.TextWrapping=TextWrapping.NoWrap;
        editor.Children.Add(_paste);
        var preview=Make("检查并预览",()=>
        {
            if (Stale()) return;
            try { Preview(_basis,ClassroomStore.ReadGrid(_basis,_paste.Text??""),true); }
            catch (FormatException ex) { _status.Text=ex.Message; }
        });
        SetRow(preview,1);
        editor.Children.Add(preview);
        _preview.Children.Add(editor);
        _status.Text="每个表格单元格填一名学生的姓名或学号，过道不占列。粘贴后先检查，再决定是否应用。";
        _paste.Focus();
    }

    private static FilePickerFileType Format(bool png) => new(png ? "PNG 图片" : "班级备份")
    {
        Patterns = [png ? "*.png" : "*.json"]
    };

    internal static byte[] RenderImage(Classroom data)
    {
        var view=new SeatingPanel();
        var size=new Size(1700,1000);
        view.PrepareExport(data,size.Width,size.Height);
        if (!view.HasSeats) throw new InvalidOperationException("姓名过长，无法完整绘制。");
        view.Measure(size);
        view.Arrange(new Rect(size));
        using var bitmap=new RenderTargetBitmap(new PixelSize(2550,1500),new Vector(144,144));
        bitmap.Render(view);
        using var stream=new MemoryStream();
        bitmap.Save(stream);
        return stream.ToArray();
    }

    private async Task Export(bool png)
    {
        if (Stale()) return;
        _confirm=null;
        try
        {
            var provider=TopLevel.GetTopLevel(this)?.StorageProvider;
            if (provider?.CanSave!=true) { _status.Text="无法打开系统保存窗口。"; return; }
            var data = png ? (_pendingBackup??_basis) with {CurrentPlan=_selection} : _basis;
            var bytes=png ? RenderImage(data) : ClassroomStore.Export(data);
            var file=await provider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title=png?"导出座位表":"备份当前班级",
                SuggestedFileName=(png?"座位表-":"班级备份-")+DateTime.Now.ToString("yyyyMMdd-HHmm"),
                DefaultExtension=png?"png":"json",FileTypeChoices=[Format(png)], ShowOverwritePrompt=true
            });
            if (file==null) return;
            await using (var dest=await file.OpenWriteAsync())
            {
                if (dest.CanSeek) dest.SetLength(0);
                await dest.WriteAsync(bytes);
            }
            _status.Text=png ? "已导出可打印图片，请妥善保管学生姓名。" : "备份包含名单与计划，请妥善保管。";
        }
        catch(Exception) { _status.Text="导出失败，请检查保存位置、文件权限和座位内容。"; }
    }

    private async Task Import()
    {
        if (Stale()) return;
        _confirm=null;
        try
        {
            var provider=TopLevel.GetTopLevel(this)?.StorageProvider;
            if (provider?.CanOpen!=true) { _status.Text="无法打开系统选择窗口。"; return; }
            var files=await provider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title="选择班级备份",AllowMultiple=false,FileTypeFilter=[Format(false)]
            });
            if (files.Count==0) return;
            await using var stream=await files[0].OpenReadAsync();
            using var bytes=new MemoryStream();
            await stream.CopyToAsync(bytes);
            var incoming=ClassroomStore.ReadBackup(bytes.ToArray());
            if (Stale()) return;
            Unselect();
            Preview(incoming,incoming.CurrentPlan,true,true);
        }
        catch (FormatException ex) { _status.Text=ex.Message; }
        catch (Exception) { _status.Text="无法读取备份，请检查文件格式。现有班级未更改。"; }
    }
}
