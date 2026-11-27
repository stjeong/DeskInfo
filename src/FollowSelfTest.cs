using System.Runtime.InteropServices;
using System.Text;

namespace DeskInfo;

/// <summary>
/// Places a virtual cursor at the centre of each monitor in turn (twice round, to cover moving back and forth)
/// and checks that the window's visible frame sits flush in the top-right corner of a different monitor.
/// </summary>
internal static class FollowSelfTest
{
    public static int Run(string reportPath)
    {
        int exit = 1;
        var sb = new StringBuilder();
        using var form = new MainForm(new AppSettings { X = 100, Y = 100, TopMost = false, FollowMouse = true }, offline: true)
        {
            FollowInOfflineMode = true,
        };

        form.Shown += (_, _) => form.BeginInvoke(() =>
        {
            try
            {
                var screens = Screen.AllScreens.OrderBy(s => s.Bounds.X).ThenBy(s => s.Bounds.Y).ToArray();
                foreach (var s in screens)
                    sb.AppendLine($"monitor {s.DeviceName} bounds={s.Bounds} workingArea={s.WorkingArea}");

                bool ok = true;
                for (int round = 0; round < 2; round++)
                {
                    foreach (var cursorScreen in screens)
                    {
                        var c = cursorScreen.Bounds;
                        var cursor = new Point(c.Left + c.Width / 2, c.Top + c.Height / 2);
                        var target = form.FollowCursorAt(cursor);
                        Application.DoEvents();

                        var visible = VisibleBounds(form);
                        var wa = target?.WorkingArea ?? Rectangle.Empty;
                        bool other = screens.Length == 1 || target?.DeviceName != cursorScreen.DeviceName;
                        bool flush = visible.Right == wa.Right && visible.Top == wa.Top;
                        bool inside = wa.Contains(visible);
                        bool fits = form.ClientSize == form.Controls[0].GetPreferredSize(Size.Empty);
                        ok &= other && flush && inside && fits;

                        sb.AppendLine($"cursor on {cursorScreen.DeviceName} → window on {target?.DeviceName} dpi={form.DeviceDpi} " +
                                      $"visible={visible} other={other} flushTopRight={flush} inside={inside} fitsContent={fits}");
                    }
                }
                // 창 고정: while pinned the window must stay put whatever the cursor does; unpinning resumes following.
                var before = form.Location;
                form.SetPinned(true);
                foreach (var cs in screens)
                {
                    form.FollowCursorAt(new Point(cs.Bounds.Left + cs.Bounds.Width / 2, cs.Bounds.Top + cs.Bounds.Height / 2));
                    Application.DoEvents();
                }
                bool stayed = form.Location == before;
                sb.AppendLine($"pinned: window stayed at {form.Location} (before {before}) → {(stayed ? "OK" : "FAIL")}");

                form.SetPinned(false);
                var last = screens[0].Bounds;
                var t = form.FollowCursorAt(new Point(last.Left + last.Width / 2, last.Top + last.Height / 2));
                Application.DoEvents();
                var vis = VisibleBounds(form);
                bool resumed = screens.Length == 1 || (t is not null && t.DeviceName != screens[0].DeviceName
                               && vis.Right == t.WorkingArea.Right && vis.Top == t.WorkingArea.Top);
                sb.AppendLine($"unpinned: cursor on {screens[0].DeviceName} → window on {t?.DeviceName} visible={vis} → {(resumed ? "OK" : "FAIL")}");
                ok &= stayed && resumed;

                exit = ok ? 0 : 2;
                sb.AppendLine(ok ? "RESULT: PASS" : "RESULT: FAIL");
            }
            catch (Exception ex)
            {
                sb.AppendLine(ex.ToString());
                exit = 3;
            }
            File.WriteAllText(reportPath, sb.ToString());
            form.Close();
        });

        Application.Run(form);
        return exit;
    }

    private static Rectangle VisibleBounds(Form f)
    {
        MainForm.DwmGetWindowAttribute(f.Handle, MainForm.DWMWA_EXTENDED_FRAME_BOUNDS, out var r, Marshal.SizeOf<MainForm.RECT>());
        return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
    }
}
