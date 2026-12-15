using System.ComponentModel;

namespace DeskInfo;

/// <summary>
/// The "Asana" section: a collapsible header, the incomplete tasks of My Tasks as links, and a status line.
/// At most <see cref="MaxVisibleRows"/> rows are visible; a longer list scrolls. The form drives refresh and scaling.
/// </summary>
internal sealed class AsanaPanel : TableLayoutPanel
{
    private const int MaxVisibleRows = 8;

    private readonly TableLayoutPanel _headerRow;
    private readonly Label _header;
    private readonly CollapseGlyph _toggle;
    private readonly StableScrollPanel _list = new() { Name = "asanaList", AutoScroll = true, Visible = false };
    private readonly Label _status = new() { Name = "asanaStatus", AutoSize = true, Anchor = AnchorStyles.Left, UseMnemonic = false };
    private readonly LinkLabel _connect = new()
    {
        Name = "asanaConnect", AutoSize = true, Anchor = AnchorStyles.Left, TabStop = false, Text = "Asana 연결 설정…", Visible = false,
    };
    private readonly ToolTip _toolTip = new();

    private IReadOnlyList<AsanaTask> _tasks = [];
    private DateOnly _today; // the date the due texts ("오늘") were made for
    private (PanelFonts Fonts, Func<int, int> S, int Width)? _scale;
    private bool _collapsed;
    private bool _needsConnection;

    public event EventHandler? CollapsedChanged;
    public event EventHandler? ConnectClicked;
    public event Action<AsanaTask>? TaskClicked;

    public AsanaPanel()
    {
        Name = "asana";
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        ColumnCount = 1;
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _header = new Label
        {
            Name = "asanaHeader", Text = "Asana", AutoSize = true, ForeColor = Color.FromArgb(240, 106, 106), Anchor = AnchorStyles.Left,
        };
        _toggle = new CollapseGlyph { Name = "asanaToggle", Anchor = AnchorStyles.Left, AccessibleName = "Asana 접기/펼치기" };
        _toggle.Click += (_, _) => Collapsed = !Collapsed;
        _headerRow = new TableLayoutPanel
        {
            Name = "asanaHeaderRow", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, Padding = Padding.Empty,
        };
        _headerRow.Controls.Add(_header, 0, 0);
        _headerRow.Controls.Add(_toggle, 1, 0);
        _connect.LinkClicked += (_, _) => ConnectClicked?.Invoke(this, EventArgs.Empty);

        Control[] rows = [_headerRow, _list, _status, _connect];
        for (int i = 0; i < rows.Length; i++)
        {
            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(rows[i], 0, i);
        }
    }

    /// <summary>Collapsed: only the header row is shown. The form saves this and re-fits the window.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Collapsed
    {
        get => _collapsed;
        set
        {
            if (_collapsed == value) return;
            _collapsed = value;
            _toggle.Collapsed = value;
            UpdateVisibility();
            CollapsedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void ApplyScale(PanelFonts fonts, Func<int, int> s, int barWidth, int topGap)
    {
        SuspendLayout();
        _scale = (fonts, s, barWidth + s(2));
        Margin = new Padding(0, topGap, 0, 0);
        Padding = Padding.Empty;
        MinimumSize = new Size(barWidth + s(6), 0); // keeps the window width when everything is collapsed
        _header.Font = fonts.Header;
        _header.Margin = new Padding(s(1), 0, s(2), 0);
        int glyph = Math.Max(s(8), (int)Math.Round(fonts.Header.Height * 0.55));
        _toggle.Size = new Size(glyph + s(8), glyph + s(8));
        _toggle.Margin = Padding.Empty;
        _list.Margin = new Padding(s(2), s(4), 0, 0);
        _status.Font = fonts.Small;
        _status.Margin = new Padding(s(2), s(6), s(2), 0);
        _status.MaximumSize = new Size(barWidth + s(2), 0);
        _connect.Font = fonts.Small;
        _connect.Margin = new Padding(s(2), s(4), s(2), 0);
        BuildRows();
        ResumeLayout(true);
    }

    /// <summary>Shows the tasks and status; the rows are rebuilt only when something in them changed.</summary>
    public void UpdateView(IReadOnlyList<AsanaTask> tasks, string status, bool error, bool needsConnection)
    {
        if (!_tasks.SequenceEqual(tasks) || _today != DateOnly.FromDateTime(DateTime.Now))
        {
            _tasks = tasks;
            BuildRows();
        }
        if (_status.Text != status) _status.Text = status;
        _status.ForeColor = error ? Color.Firebrick : Color.DimGray;
        _needsConnection = needsConnection;
        UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        _list.Visible = !_collapsed && _tasks.Count > 0;
        _status.Visible = !_collapsed && _status.Text.Length > 0;
        _connect.Visible = !_collapsed && _needsConnection;
    }

    private void BuildRows()
    {
        if (_scale is not { } scale) return;
        var (fonts, s, width) = scale;
        _today = DateOnly.FromDateTime(DateTime.Now);
        int scroll = -_list.AutoScrollPosition.Y;

        _list.SuspendLayout();
        _list.AutoScrollPosition = Point.Empty; // the rows below are placed in unscrolled coordinates
        _toolTip.RemoveAll();
        foreach (Control c in _list.Controls.Cast<Control>().ToArray()) c.Dispose();

        int rowHeight = fonts.Small.Height + s(5);
        int rowWidth = width;
        if (_tasks.Count > MaxVisibleRows)
            rowWidth -= SystemInformation.GetVerticalScrollBarWidthForDpi(s(96)) + s(4); // s(96) is the DPI itself
        for (int i = 0; i < _tasks.Count; i++)
        {
            var task = _tasks[i];
            int nameWidth = rowWidth;
            if (task.Due is { } due)
            {
                var text = DueText(due);
                int dueWidth = TextRenderer.MeasureText(text, fonts.Small).Width + s(4);
                nameWidth -= dueWidth + s(6);
                _list.Controls.Add(new Label
                {
                    AutoSize = false, Font = fonts.Small, Text = text, TextAlign = ContentAlignment.TopRight,
                    ForeColor = due < _today ? Color.Firebrick : Color.DimGray,
                    Bounds = new Rectangle(rowWidth - dueWidth, i * rowHeight, dueWidth, rowHeight),
                });
            }
            var link = new LinkLabel
            {
                AutoSize = false, Font = fonts.Small, Text = Ellipsize(task.Name, fonts.Small, nameWidth - s(6)),
                AccessibleName = task.Name, UseMnemonic = false, TabStop = false, LinkBehavior = LinkBehavior.HoverUnderline,
                LinkColor = Color.FromArgb(0, 102, 204), Bounds = new Rectangle(0, i * rowHeight, nameWidth, rowHeight),
            };
            link.LinkClicked += (_, _) => TaskClicked?.Invoke(task);
            _toolTip.SetToolTip(link, string.Join("\n", new[] { task.Name, task.Projects, task.Workspace }.Where(x => x.Length > 0)));
            _list.Controls.Add(link);
        }
        _list.Size = new Size(width, Math.Min(_tasks.Count, MaxVisibleRows) * rowHeight);
        _list.ResumeLayout(true);
        _list.AutoScrollPosition = new Point(0, scroll);
    }

    private string DueText(DateOnly due) => (due.DayNumber - _today.DayNumber) switch
    {
        -1 => "어제",
        0 => "오늘",
        1 => "내일",
        _ => due.Year == _today.Year ? $"{due.Month}/{due.Day}" : $"{due.Year}/{due.Month}/{due.Day}",
    };

    /// <summary>The longest prefix of the (single-line) text that fits, with "…" when shortened.</summary>
    private static string Ellipsize(string text, Font font, int width)
    {
        text = text.ReplaceLineEndings(" ");
        bool Fits(string t) =>
            TextRenderer.MeasureText(t, font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width <= width;
        if (Fits(text)) return text;
        int lo = 0, hi = text.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (Fits(text[..mid] + "…")) lo = mid;
            else hi = mid - 1;
        }
        if (lo > 0 && char.IsHighSurrogate(text[lo - 1])) lo--; // don't cut an emoji in half
        return text[..lo].TrimEnd() + "…";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _toolTip.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>A scrolling panel that does not jump when a link inside it gets the focus.</summary>
internal sealed class StableScrollPanel : Panel
{
    protected override Point ScrollToControl(Control activeControl) => DisplayRectangle.Location;
}
