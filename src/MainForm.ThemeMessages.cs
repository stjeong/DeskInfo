using System.Runtime.InteropServices;

namespace DeskInfo;

/// <summary>
/// Lets other programs follow the "다크 테마" setting through two registered window messages:
/// <list type="bullet">
/// <item><c>"sysnet.DeskInfo.GetCurrentTheme"</c>: wParam is the asking window's HWND; it is answered with
/// <c>"sysnet.DeskInfo.SetCurrentTheme"</c>, wParam 1 (dark) or 0 (light), lParam the DeskInfo window's HWND.</item>
/// <item><c>"sysnet.DeskInfo.SetCurrentTheme"</c> is also broadcast to all top-level windows when DeskInfo starts and whenever
/// the setting changes.</item>
/// </list>
/// Messages are posted, so a busy or hung receiver never blocks DeskInfo.
/// </summary>
public sealed partial class MainForm
{
    internal static readonly uint WM_USER_GET_CURRENT_THEME = RegisterWindowMessage("sysnet.DeskInfo.GetCurrentTheme");
    internal static readonly uint WM_USER_SET_CURRENT_THEME = RegisterWindowMessage("sysnet.DeskInfo.SetCurrentTheme");

    private static readonly IntPtr HWND_BROADCAST = new(0xFFFF);

    private IntPtr DarkThemeParam => _darkBox.Checked ? 1 : 0;

    protected override void WndProc(ref Message m)
    {
        if (WM_USER_GET_CURRENT_THEME != 0 && (uint)m.Msg == WM_USER_GET_CURRENT_THEME)
        {
            var asker = m.WParam;
            if (asker != IntPtr.Zero && IsWindow(asker)) PostMessage(asker, WM_USER_SET_CURRENT_THEME, DarkThemeParam, Handle);
            m.Result = 1;
            return;
        }
        if (TryHandleCopyData(ref m)) return;
        base.WndProc(ref m);
    }

    /// <summary>Called when the window is first shown and after the setting changes (checkbox or menu).</summary>
    private void BroadcastTheme()
    {
        if (_offline || WM_USER_SET_CURRENT_THEME == 0) return;
        PostMessage(HWND_BROADCAST, WM_USER_SET_CURRENT_THEME, DarkThemeParam, Handle);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hwnd);
}
