using System.Runtime.InteropServices;
using System.Text;

namespace DeskInfo;

/// <summary>
/// Simulates per-monitor DPI changes the way Windows delivers them:
/// WM_DPICHANGED_BEFOREPARENT to child windows, WM_DPICHANGED to the form (new DPI in wParam),
/// then WM_DPICHANGED_AFTERPARENT to child windows. Verifies that 175% → 100% → 175% restores the layout.
/// With <c>syncthingPopup</c> the test runs on the Syncthing folder popup (opened from the "(N/N)" link) instead.
/// </summary>
internal static class DpiSelfTest
{
    private const int WM_DPICHANGED = 0x02E0;
    private const int WM_DPICHANGED_BEFOREPARENT = 0x02E2;
    private const int WM_DPICHANGED_AFTERPARENT = 0x02E3;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    public static int Run(string reportPath, bool syncthingPopup = false)
    {
        int exit = 1;
        var sb = new StringBuilder();
        using var form = new MainForm(new AppSettings { X = 100, Y = 100, TopMost = false }, offline: true);

        form.Shown += (_, _) => form.BeginInvoke(() =>
        {
            Form? target = form;
            try
            {
                if (syncthingPopup)
                {
                    var popup = form.OpenSyncthingPopup()
                                ?? throw new InvalidOperationException("The Syncthing popup did not open.");
                    popup.CloseOnDeactivate = false; // focus moving elsewhere during the test must not close it
                    target = popup;
                    Application.DoEvents();
                    sb.AppendLine("Target: Syncthing popup");
                }
                RunOn(target, sb, reportPath, textSized: syncthingPopup, ref exit);
            }
            catch (Exception ex)
            {
                sb.AppendLine(ex.ToString());
                exit = 3;
            }
            File.WriteAllText(reportPath, sb.ToString());
            if (target != form) target.Close();
            form.Close();
        });

        Application.Run(form);
        return exit;
    }

    /// <param name="textSized">
    /// The window's width comes only from text. GDI text widths do not scale exactly with DPI (hinting), so the
    /// scale check uses the padding computed from logical values instead of the client width.
    /// </param>
    private static void RunOn(Form form, StringBuilder sb, string reportPath, bool textSized, ref int exit)
    {
        int start = form.DeviceDpi;
        sb.AppendLine($"Start DPI: {start}");
        var initial = Snapshot(form); // as opened, before any DPI change

        var a = SimulateAndSnapshot(form, 168);
        var b = SimulateAndSnapshot(form, 96);
        using (var bmp = new Bitmap(form.ClientSize.Width, form.ClientSize.Height))
        {
            form.Controls[0].DrawToBitmap(bmp, new Rectangle(Point.Empty, bmp.Size));
            bmp.Save(Path.ChangeExtension(reportPath, ".png"));
        }
        var c = SimulateAndSnapshot(form, 168);
        var back = SimulateAndSnapshot(form, start);

        sb.AppendLine("=== as opened ===").AppendLine(initial.Text);
        sb.AppendLine("=== 175% (first) ===").AppendLine(a.Text);
        sb.AppendLine("=== 100% ===").AppendLine(b.Text);
        sb.AppendLine("=== 175% (after round trip) ===").AppendLine(c.Text);

        bool roundTrip = a.Text == c.Text;
        bool asOpened = initial.Text == back.Text;
        sb.AppendLine($"Opened layout equals layout after returning to {start} DPI: {asOpened}");
        double ratio = (double)a.ClientWidth / b.ClientWidth;
        double padRatio = (double)a.Padding / b.Padding;
        bool scaled = Math.Abs((textSized ? padRatio : ratio) - 1.75) < 0.08;
        sb.AppendLine($"Round trip identical: {roundTrip}");
        sb.AppendLine($"Client width 175%/100% ratio: {ratio:0.000}" +
                      (textSized ? " (text only, informational)" : $" (expected ≈1.75) → {(scaled ? "OK" : "FAIL")}"));
        if (textSized)
            sb.AppendLine($"Padding 175%/100% ratio: {padRatio:0.000} (expected ≈1.75) → {(scaled ? "OK" : "FAIL")}");
        bool fits = initial.Fits && a.Fits && b.Fits && c.Fits;
        sb.AppendLine($"Window fits content at every step: {fits}");
        exit = roundTrip && asOpened && scaled && fits ? 0 : 2;
        sb.AppendLine(exit == 0 ? "RESULT: PASS" : "RESULT: FAIL");
    }

    private static (string Text, int ClientWidth, bool Fits, int Padding) SimulateAndSnapshot(Form form, int dpi)
    {
        Simulate(form, dpi);
        return Snapshot(form);
    }

    internal static IEnumerable<Control> AllControls(Control parent) => MainForm.AllControls(parent);

    internal static void Simulate(Form form, int dpi)
    {
        var children = MainForm.AllControls(form).Where(c => c.IsHandleCreated).ToList();
        int oldDpi = form.DeviceDpi;

        foreach (var c in children)
            SendMessage(c.Handle, WM_DPICHANGED_BEFOREPARENT, IntPtr.Zero, IntPtr.Zero);

        var rect = new RECT
        {
            Left = form.Left,
            Top = form.Top,
            Right = form.Left + form.Width * dpi / oldDpi,
            Bottom = form.Top + form.Height * dpi / oldDpi,
        };
        IntPtr p = Marshal.AllocHGlobal(Marshal.SizeOf<RECT>());
        try
        {
            Marshal.StructureToPtr(rect, p, false);
            SendMessage(form.Handle, WM_DPICHANGED, (IntPtr)((dpi << 16) | dpi), p);
        }
        finally
        {
            Marshal.FreeHGlobal(p);
        }

        // A window may rebuild its children on the DPI change; only the ones that still exist get the message.
        foreach (var c in Enumerable.Reverse(children).Where(c => !c.IsDisposed && c.IsHandleCreated))
            SendMessage(c.Handle, WM_DPICHANGED_AFTERPARENT, IntPtr.Zero, IntPtr.Zero);

        form.PerformLayout();
        Application.DoEvents();
    }

    private static (string Text, int ClientWidth, bool Fits, int Padding) Snapshot(Form form)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"form dpi={form.DeviceDpi} client={form.ClientSize.Width}x{form.ClientSize.Height} font={form.Font.Size:0.###}");
        foreach (var c in MainForm.AllControls(form))
            sb.AppendLine($"  {(c.Name.Length > 0 ? c.Name : Clip(c.Text)),-15} bounds={c.Bounds} margin={c.Margin} font={c.Font.Size:0.###}{(c.Font.Bold ? "b" : "")}");
        var root = form.Controls[0];
        bool fits = root.Width <= form.ClientSize.Width && root.Height <= form.ClientSize.Height
                    && MainForm.AllControls(root).All(c => root.ClientRectangle.Contains(c.Bounds));
        return (sb.ToString(), form.ClientSize.Width, fits, root.Padding.Left);
    }

    private static string Clip(string text) => text.Length <= 15 ? text : text[..14] + "…";
}
