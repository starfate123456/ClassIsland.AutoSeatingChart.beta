using System.Runtime.InteropServices;

namespace AutoSeatingChart.Interop;

/// <summary>
/// 悬浮窗的窗口样式、定位和验收采样。
/// </summary>
internal static class Win32
{
    public const int GWL_EXSTYLE = -20;
    public const int GWLP_WNDPROC = -4;

    public const long WS_EX_TOOLWINDOW = 0x00000080L;
    public const long WS_EX_NOACTIVATE = 0x08000000L;

    public const uint WM_MOUSEACTIVATE = 0x0021;
    public const uint WM_POINTERACTIVATE = 0x024B;
    public const uint WM_ACTIVATE = 0x0006;
    public const int PA_NOACTIVATE = 3;
    public const uint WM_SHOWWINDOW = 0x0018;
    public const uint WM_STYLECHANGED = 0x007D;

    public const int SW_HIDE = 0;
    public const int SW_SHOWNOACTIVATE = 4;

    public static readonly IntPtr HWND_TOPMOST = new(-1);

    /// <summary>不激活窗口，但不丢弃这条鼠标消息（点击仍然送达按钮）。</summary>
    public const int MA_NOACTIVATE = 3;

    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_FRAMECHANGED = 0x0020;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    public delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    public static long GetWindowLongPtr(IntPtr hWnd, int nIndex)
        => IntPtr.Size == 8
            ? GetWindowLongPtr64(hWnd, nIndex).ToInt64()
            : GetWindowLong32(hWnd, nIndex);

    public static void SetWindowLongPtr(IntPtr hWnd, int nIndex, long value)
    {
        if (IntPtr.Size == 8)
        {
            SetWindowLongPtr64(hWnd, nIndex, new IntPtr(value));
        }
        else
        {
            SetWindowLong32(hWnd, nIndex, unchecked((int)value));
        }
    }

    public static IntPtr SetWindowProc(IntPtr hWnd, IntPtr newProc)
        => IntPtr.Size == 8
            ? SetWindowLongPtr64(hWnd, GWLP_WNDPROC, newProc)
            : new IntPtr(SetWindowLong32(hWnd, GWLP_WNDPROC, newProc.ToInt32()));

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
    private static extern IntPtr CallWindowProc(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    public static IntPtr CallOriginal(IntPtr original, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        => CallWindowProc(original, hWnd, msg, wParam, lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "SetWindowPos", SetLastError = true)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern IntPtr GetActiveWindow();

    [DllImport("user32.dll")]
    public static extern IntPtr GetFocus();

    [DllImport("user32.dll")]
    internal static extern bool GetCursorPos(out CursorPoint point);

    [StructLayout(LayoutKind.Sequential)]
    internal struct CursorPoint { public int X, Y; }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
    internal static bool EscapeDown() => GetAsyncKeyState(0x1B) < 0;
    internal static bool LeftDown() => GetAsyncKeyState(1) < 0;
}
