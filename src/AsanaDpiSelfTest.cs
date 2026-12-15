using System.Text;

namespace DeskInfo;

/// <summary>
/// Runs simulated DPI changes (see <see cref="DpiSelfTest"/>) on the main window and checks the Asana section:
/// no clipped text, no horizontal scroll bar, at most 8 visible rows, the same scroll position in rows,
/// and an identical layout each time a DPI comes back.
/// </summary>
internal static class AsanaDpiSelfTest
{
    private const int MaxVisibleRows = 8;

    public static int Run(string reportPath)
    {
        int exit = 3;
        var sb = new StringBuilder();
        using var form = new MainForm(new AppSettings { X = 100, Y = 20, TopMost = false }, offline: true);
        form.Shown += (_, _) => form.BeginInvoke(() =>
        {
            try
            {
                var failures = new List<string>();
                foreach (var (name, tasks, error, scrollRows) in new (string, int, string?, double)[]
                {
                    ("10 tasks, top", 10, null, 0),
                    ("10 tasks, bottom", 10, null, 2),
                    ("30 tasks, middle", 30, null, 11),
                    ("30 tasks, bottom", 30, null, 22),
                    ("8 tasks", 8, null, 0),
                    ("3 tasks", 3, null, 0),
                    ("no tasks, long error", 0, "저장된 Asana 토큰을 읽을 수 없습니다. 다시 연결해 주세요. 네트워크 상태도 확인해 주세요.", 0),
                })
                {
                    Check(form, name, tasks, error, scrollRows, sb, failures, reportPath);
                    File.WriteAllText(reportPath, sb.ToString()); // progress, in case a later step hangs
                }
                CheckCollapsed(form, sb, failures);

                sb.AppendLine($"Failures: {failures.Count}");
                foreach (var f in failures) sb.AppendLine("  " + f);
                exit = failures.Count == 0 ? 0 : 2;
                sb.AppendLine(exit == 0 ? "RESULT: PASS" : "RESULT: FAIL");
            }
            catch (Exception ex)
            {
                sb.AppendLine(ex.ToString());
            }
            File.WriteAllText(reportPath, sb.ToString());
            form.Close();
        });
        Application.Run(form);
        return exit;
    }

    private static void Check(MainForm form, string name, int tasks, string? error, double scrollRows,
        StringBuilder sb, List<string> failures, string reportPath)
    {
        int start = form.DeviceDpi;
        form.ShowAsanaSample(tasks, error);
        Application.DoEvents();
        var list = Find<StableScrollPanel>(form, "asanaList");
        if (tasks > 0) list.AutoScrollPosition = new Point(0, (int)Math.Round(scrollRows * RowHeight(list)));

        sb.AppendLine($"=== {name} (start {start} DPI) ===");
        var seen = new Dictionary<int, string>();
        Inspect(start);
        foreach (int dpi in new[] { 168, 96, 168, 120, 144, 192, 96, 168, start })
        {
            DpiSelfTest.Simulate(form, dpi);
            Inspect(dpi);
        }

        void Inspect(int dpi)
        {
            void Expect(bool ok, string what)
            {
                if (!ok) failures.Add($"{name} @ {dpi}: {what}");
            }

            var panel = Find<AsanaPanel>(form, "asana");
            var root = form.Controls[0];
            Expect(root.Width <= form.ClientSize.Width && root.Height <= form.ClientSize.Height, "window does not fit its content");
            foreach (Control c in panel.Controls)
                if (c.Visible) Expect(panel.ClientRectangle.Contains(c.Bounds), $"{c.Name} {c.Bounds} outside the section {panel.ClientRectangle}");

            string layout = $"client={form.ClientSize} " + string.Join(" ", DpiSelfTest.AllControls(panel)
                .Where(c => c.Parent != list).Select(c => $"{c.Name}{c.Bounds}"));
            if (tasks > 0)
            {
                int row = RowHeight(list);
                double top = -list.AutoScrollPosition.Y / (double)row;
                sb.AppendLine($"  {dpi,3} DPI: list={list.Width}x{list.Height} client={list.ClientSize.Width}x{list.ClientSize.Height} row={row} first={top:0.00} " +
                              $"font={list.Controls[0].Font.Size:0.##} vscroll={list.VerticalScroll.Visible} hscroll={list.HorizontalScroll.Visible}");
                Expect(!list.HorizontalScroll.Visible, "horizontal scroll bar is shown");
                Expect(list.VerticalScroll.Visible == tasks > MaxVisibleRows, "vertical scroll bar state is wrong");
                Expect(list.ClientSize.Height == Math.Min(tasks, MaxVisibleRows) * row, $"visible rows are cut: client {list.ClientSize}");
                Expect(Math.Abs(top - scrollRows) <= 1.0 / row + 0.001, $"first visible row moved: {scrollRows} → {top:0.00}");
                foreach (Control c in list.Controls)
                {
                    Expect(c.Left >= 0 && c.Right <= list.ClientSize.Width, $"'{c.Text}' {c.Bounds} is outside the list width {list.ClientSize.Width}");
                    var need = TextRenderer.MeasureText(c.Text, c.Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                    Expect(need.Width <= c.Width && need.Height <= c.Height, $"'{c.Text}' needs {need}, has {c.Size}");
                }
                var rows = list.Controls.Cast<Control>().ToList();
                Expect(rows.Min(c => c.Top) == list.AutoScrollPosition.Y, "the rows do not follow the scroll position");
                Expect(!rows.Any(a => rows.Any(b => a != b && a.Bounds.IntersectsWith(b.Bounds))), "rows overlap");
                layout += string.Join(" ", rows.Select(c => $"{c.Text}{c.Left},{c.Top - list.AutoScrollPosition.Y},{c.Size},{c.Font.Size:0.###}"));
            }
            else
                sb.AppendLine($"  {dpi,3} DPI: section={panel.Size} status={Find<Label>(form, "asanaStatus").Size}");

            if (!seen.TryAdd(dpi, layout)) Expect(seen[dpi] == layout, "layout differs from the earlier one at this DPI");

            using var bmp = new Bitmap(panel.Width, panel.Height);
            panel.DrawToBitmap(bmp, new Rectangle(Point.Empty, bmp.Size));
            bmp.Save($"{Path.ChangeExtension(reportPath, null)}-{name.Replace(", ", "-").Replace(' ', '-')}-{dpi}.png");
        }
    }

    /// <summary>A DPI change while collapsed must give the same layout after expanding as one made while expanded.</summary>
    private static void CheckCollapsed(MainForm form, StringBuilder sb, List<string> failures)
    {
        int start = form.DeviceDpi;
        form.ShowAsanaSample(30, null);
        var panel = Find<AsanaPanel>(form, "asana");
        var list = Find<StableScrollPanel>(form, "asanaList");
        list.AutoScrollPosition = new Point(0, 11 * RowHeight(list));
        foreach (int dpi in new[] { 96, 168, 120, start })
        {
            DpiSelfTest.Simulate(form, dpi);
            string expanded = Layout();
            var trace = new List<int> { -list.AutoScrollPosition.Y };
            panel.Collapsed = true;
            trace.Add(-list.AutoScrollPosition.Y);
            DpiSelfTest.Simulate(form, dpi == 96 ? 168 : 96);
            DpiSelfTest.Simulate(form, dpi);
            panel.Collapsed = false;
            trace.Add(-list.AutoScrollPosition.Y);
            Application.DoEvents();
            trace.Add(-list.AutoScrollPosition.Y);
            sb.AppendLine($"  scroll: before {trace[0]}, collapsed {trace[1]}, expanded {trace[2]}, after events {trace[3]}");
            bool same = expanded == Layout() && list.Controls.Cast<Control>().Min(c => c.Top) == list.AutoScrollPosition.Y;
            sb.AppendLine($"Changed while collapsed, expanded at {dpi}: {(same ? "same layout" : "DIFFERENT")}");
            if (!same) failures.Add($"collapsed @ {dpi}: {expanded}\n    → {Layout()}");
        }

        string Layout() => $"{form.ClientSize} " + string.Join(" ", DpiSelfTest.AllControls(panel).Select(c => $"{c.Name}{c.Bounds}"));
    }

    private static int RowHeight(Control list) => list.Controls[0].Height;

    private static T Find<T>(Form form, string name) where T : Control =>
        DpiSelfTest.AllControls(form).OfType<T>().First(c => c.Name == name);
}
