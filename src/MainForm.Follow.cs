using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DeskInfo;

/// <summary>
/// "Follow the mouse to the other monitor": the window always sits in the top-right corner of a monitor
/// the mouse cursor is NOT on, so it never covers what you are working on.
/// Monitors are numbered left to right; with the cursor on monitor i the window goes to monitor i+1 (wrapping),
/// which for two monitors simply means "the other one". With a single monitor it stays in that monitor's corner.
/// Holding Alt pauses the move so the window can be reached with the mouse; while the cursor is over the window it
/// stays put after Alt is released. The tray icon menu is always reachable.
/// </summary>
public sealed partial class MainForm
{
    private readonly System.Windows.Forms.Timer _cursorTimer = new() { Interval = 150 };
    private ToolStripMenuItem? _followItem;
    private NotifyIcon? _tray;
    private string? _cursorScreenKey;   // cursor monitor + monitor layout last acted on
    private Screen? _targetScreen;
    private bool _snapping, _snapAgain;

    /// <summary>Lets the offline self-test exercise following (normally disabled in offline mode).</summary>
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool FollowInOfflineMode { get; set; }

    private bool FollowActive => _settings.FollowMouse && (!_offline || FollowInOfflineMode);

    /// <summary>"창 고정" (pin window) in the context/tray menu; mirrors the checkbox in the window.</summary>
    private ToolStripMenuItem CreateFollowMenuItem()
    {
        _followItem = new ToolStripMenuItem("창 고정", null, (_, _) => SetPinned(_settings.FollowMouse))
        {
            Checked = !_settings.FollowMouse,
        };
        return _followItem;
    }

    /// <summary>"창 고정" checkbox at the bottom of the window. Checked = stay where it is; unchecked = follow the mouse.</summary>
    private CheckBox CreatePinCheckBox()
    {
        _pinBox = new CheckBox
        {
            Name = "pinBox",
            Text = "창 고정",
            AutoSize = true,
            Checked = !_settings.FollowMouse,
            Anchor = AnchorStyles.Left,
            ForeColor = Color.FromArgb(60, 60, 60),
            TabStop = false,
        };
        _pinBox.CheckedChanged += (_, _) => SetPinned(_pinBox.Checked);
        return _pinBox;
    }

    private CheckBox? _pinBox;

    /// <summary>
    /// Pinned: the window stays where it is (and can be dragged; the position is saved on exit).
    /// Unpinned: it goes back to following the mouse to the other monitor.
    /// </summary>
    internal void SetPinned(bool pinned)
    {
        if (_settings.FollowMouse == !pinned) return;
        _settings.FollowMouse = !pinned;
        _followItem!.Checked = pinned;
        if (_pinBox is not null) _pinBox.Checked = pinned;
        _cursorScreenKey = null; // when unpinned, re-evaluate as soon as the cursor leaves the window
        CheckCursor();
    }

    private void StartFollowing()
    {
        _tray = new NotifyIcon
        {
            Icon = new Icon(Icon!, SystemInformation.SmallIconSize), // pick the crisp small entry, not a downscaled big one
            Text = "Claude · ChatGPT 사용량",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => _ = RefreshAsync();

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        _cursorTimer.Tick += (_, _) => CheckCursor();
        _cursorTimer.Start();
        CheckCursor();
    }

    private void StopFollowing()
    {
        _cursorTimer.Stop();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        if (_tray is not null) _tray.Visible = false;
    }

    private void DisposeFollowing()
    {
        StopFollowing();
        _cursorTimer.Dispose();
        _tray?.Icon?.Dispose();
        _tray?.Dispose();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (IsDisposed || !IsHandleCreated) return;
        BeginInvoke(() =>
        {
            _cursorScreenKey = null; // monitors added/removed/rearranged: recompute even if the cursor did not move
            CheckCursor();
        });
    }

    /// <summary>Polls the cursor; acts only when the cursor's monitor (or the monitor layout) changes.</summary>
    private void CheckCursor()
    {
        // Hold Alt to freeze the window so it can be reached with the mouse.
        // GetAsyncKeyState reads the physical key state system-wide; Control.ModifierKeys (GetKeyState) only
        // tracks keys for this thread's input queue, so it misses Alt while another application has focus.
        if (IsKeyDown(VK_MENU)) return;

        // After reaching the window with Alt held, releasing Alt must not make it jump away from under the mouse.
        var cursor = Cursor.Position;
        if (Bounds.Contains(cursor)) return;

        FollowCursorAt(cursor);
    }

    /// <summary>Places the window for a cursor at <paramref name="cursor"/>; returns the chosen monitor.</summary>
    internal Screen? FollowCursorAt(Point cursor)
    {
        if (!FollowActive || !IsHandleCreated) return null;

        var screens = Screen.AllScreens
            .OrderBy(s => s.Bounds.X).ThenBy(s => s.Bounds.Y)
            .ToArray();
        if (screens.Length == 0) return null;

        var cursorScreen = Screen.FromPoint(cursor);
        var key = cursorScreen.DeviceName + "|" + string.Join(";", screens.Select(s => $"{s.DeviceName}{s.WorkingArea}"));
        if (key == _cursorScreenKey) return _targetScreen;
        _cursorScreenKey = key;

        int i = Array.FindIndex(screens, s => s.DeviceName == cursorScreen.DeviceName);
        _targetScreen = screens.Length == 1 ? screens[0] : screens[(Math.Max(i, 0) + 1) % screens.Length];
        SnapToTarget();
        return _targetScreen;
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        SnapToTarget(); // text or DPI changes resize the window; keep the right edge glued to the corner
    }

    /// <summary>
    /// Moves the window flush into the target monitor's top-right working-area corner.
    /// Moving to a monitor with another DPI triggers WM_DPICHANGED inside the move, which resizes the window;
    /// that nested request is deferred and the position is recomputed with the new size.
    /// </summary>
    private void SnapToTarget()
    {
        if (!FollowActive || _targetScreen is null || !IsHandleCreated || WindowState != FormWindowState.Normal)
            return;
        if (_snapping)
        {
            _snapAgain = true;
            return;
        }

        _snapping = true;
        try
        {
            for (int pass = 0; pass < 4; pass++)
            {
                _snapAgain = false;
                var wa = _targetScreen.WorkingArea;
                var frame = InvisibleFrame();
                var target = new Point(wa.Right - Width + frame.Right, wa.Top - frame.Top);
                if (Location != target) Location = target;
                if (!_snapAgain) break;
            }
        }
        finally
        {
            _snapping = false;
        }
    }

    // ---------- invisible resize borders ----------

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT { public int Left, Top, Right, Bottom; }

    private const int VK_MENU = 0x12; // either Alt key

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private static bool IsKeyDown(int vKey) => (GetAsyncKeyState(vKey) & 0x8000) != 0;

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("dwmapi.dll")]
    internal static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT value, int size);

    internal const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

    /// <summary>
    /// Windows 10/11 windows have transparent borders outside the visible frame. Returns their thickness per side
    /// so the visible edge, not the transparent one, touches the screen corner.
    /// </summary>
    internal Padding InvisibleFrame()
    {
        if (!GetWindowRect(Handle, out var wr) ||
            DwmGetWindowAttribute(Handle, DWMWA_EXTENDED_FRAME_BOUNDS, out var vr, Marshal.SizeOf<RECT>()) != 0)
            return Padding.Empty;
        return new Padding(
            Math.Max(0, vr.Left - wr.Left), Math.Max(0, vr.Top - wr.Top),
            Math.Max(0, wr.Right - vr.Right), Math.Max(0, wr.Bottom - vr.Bottom));
    }
}
