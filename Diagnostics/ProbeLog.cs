namespace AutoSeatingChart.Diagnostics;

/// <summary>
/// 记录窗口诊断信息，不记录学生姓名和学号。
/// 逐帧采样仅供测试程序显式启用。
/// </summary>
internal sealed class ProbeLog
{
    private readonly object _gate = new();

    public bool TraceMotion { get; set; }
    public string FilePath { get; }

    public ProbeLog(string directory)
    {
        FilePath = Path.Combine(directory, "island.log");
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(FilePath, "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 诊断文件不可写时仍允许老师查看已经保存的座位。
        }
    }

    public static string FormatLine(string message) =>
        $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}";

    public void Write(string message) => WriteBlock(FormatLine(message));

    public void WriteBlock(string block)
    {
        lock (_gate)
        {
            try
            {
                File.AppendAllText(FilePath, block + Environment.NewLine);
            }
            catch
            {
                // 日志失败不能影响被验证的流程本身。
            }
        }
    }
}
