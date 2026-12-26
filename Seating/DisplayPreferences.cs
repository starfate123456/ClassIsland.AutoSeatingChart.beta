using System.Text.Json;

namespace AutoSeatingChart.Seating;

// 设备专属。坐标相对于工作区左上角，以 DIP 表示，随显示缩放换算。
public sealed record DisplayOptions(string? Screen = null, double? X = null, double? Y = null,
    bool FromTop = true, bool Glass = true, bool Hidden = false, bool DismissOutside = true, bool LinkPicker = true);

public sealed class DisplayPreferences
{
    private readonly string _path;
    private bool _dirty;
    public DisplayOptions Value { get; private set; } = new();
    public event Action? Changed;

    public DisplayPreferences(string directory)
    {
        _path = Path.Combine(directory,"ui.json");
        try
        {
            if (File.Exists(_path)) Value = JsonSerializer.Deserialize<DisplayOptions>(File.ReadAllBytes(_path)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
    }

    public bool Update(DisplayOptions options, bool notify = true)
    {
        bool changed = Value != options;
        if (!changed && !_dirty) return true;
        string tmp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        bool saved = true;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllBytes(tmp, JsonSerializer.SerializeToUtf8Bytes(options));
            File.Move(tmp, _path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { saved = false; }
        finally
        {
            try { File.Delete(tmp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        _dirty = !saved;
        Value = options;
        if (changed && notify) Changed?.Invoke();
        return saved;
    }
}
