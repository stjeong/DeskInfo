using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace DeskInfo;

/// <summary>
/// Keeps "항상 위에 표시" in effect. After a restart from "최신 버전 업데이트" the window was seen without the
/// topmost window style although TopMost was set (not reproduced in tests, so the cause is unknown).
/// Every tick checks the real window style and, if TopMost is on but the style is missing, applies it again and
/// writes a line to topmost.log next to settings.json so the cause can be traced.
/// Only a missing style is fixed, so this never fights other topmost windows over the order.
/// </summary>
public sealed partial class MainForm
{
    private const int MaxTopMostLogBytes = 64 * 1024;
    private static readonly DateTime StartedAt = DateTime.Now;

    private void EnsureTopMost()
    {
        if (!TopMost || !IsHandleCreated || _offline) return;
        if ((GetWindowLong(Handle, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0) return;

        bool fixedNow = SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        bool hasStyle = (GetWindowLong(Handle, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;
        WriteTopMostLog($"topmost style was missing; reapplied={fixedNow && hasStyle}" +
                        $"; uptime={(DateTime.Now - StartedAt).TotalSeconds:F0}s" +
                        $"; args=\"{string.Join(' ', Environment.GetCommandLineArgs().Skip(1))}\"" +
                        $"; foreground=\"{ForegroundWindowText()}\"");
    }

    private static string ForegroundWindowText()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero) return "";
        var text = new StringBuilder(256);
        GetWindowText(window, text, text.Capacity);
        GetWindowThreadProcessId(window, out uint pid);
        string process;
        try { using var p = Process.GetProcessById((int)pid); process = p.ProcessName; }
        catch (ArgumentException) { process = "?"; }
        return $"{process}({pid}) {text}";
    }

    private static void WriteTopMostLog(string line)
    {
        try
        {
            var path = Path.Combine(Path.GetDirectoryName(AppSettings.FilePath)!, "topmost.log");
            if (File.Exists(path) && new FileInfo(path).Length > MaxTopMostLogBytes) File.Delete(path); // keep it small
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} v{AppVersion} {line}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOPMOST = 0x8;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
}
