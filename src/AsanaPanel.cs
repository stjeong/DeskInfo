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
    private int _rowHeight; // of the rows in the list now; 0 before the first build
    private int _hiddenScroll; // the list's scroll position when it was hidden, for rows of _rowHeight
    private bool _listShown; // the list's own Visible; Control.Visible is also false while the window is hidden
    private bool _rowsStale; // the rows are rebuilt when the list is shown again
    private bool _collapsed;
    private bool _needsConnection;

    public event EventHandler? CollapsedChanged;
    public event EventHandler? ConnectClicked;
    public event Action<AsanaTask>? TaskClicked;

    /// <summary>The globe left of the title. The form sets its size and what it opens.</summary>
    public GlobeGlyph Web { get; }

    /// <summary>The "Asana" title; the form lets it be dragged to move the panel.</summary>
    public Label Header => _header;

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
        Web = new GlobeGlyph { Name = "asanaWeb", Anchor = AnchorStyles.Left };
        _headerRow = new TableLayoutPanel
        {
            Name = "asanaHeaderRow", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3, RowCount = 1, Margin = Padding.Empty, Padding = Padding.Empty,
        };
        _headerRow.Controls.Add(Web, 0, 0);
        _headerRow.Controls.Add(_header, 1, 0);
        _headerRow.Controls.Add(_toggle, 2, 0);
        _list.HandleCreated += (_, _) => Theme.ApplyScrollBars(_list);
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

    /// <summary>The form calls UpdateView afterwards for the status colour.</summary>
    public void ApplyTheme()
    {
        Theme.ApplyTo(_connect);
        Theme.ApplyTo(_toolTip);
        Theme.ApplyScrollBars(_list);
        BuildRows(); // the row colours
        Invalidate(true);
    }

    public void ApplyScale(PanelFonts fonts, Func<int, int> s, int barWidth, int topGap)
    {
        SuspendLayout();
        _scale = (fonts, s, barWidth + s(2));
        Margin = new Padding(0, topGap, 0, 0);
        Padding = Padding.Empty;
        MinimumSize = new Size(barWidth + s(6), 0); // keeps the window width when everything is collapsed
        _header.SetFont(fonts.Header);
        _header.Margin = new Padding(s(1), 0, s(2), 0);
        int glyph = Math.Max(s(8), (int)Math.Round(fonts.Header.Height * 0.55));
        _toggle.Size = new Size(glyph + s(8), glyph + s(8));
        _toggle.Margin = Padding.Empty;
        _list.Margin = new Padding(s(2), s(4), 0, 0);
        _status.SetFont(fonts.Small);
        _status.Margin = new Padding(s(2), s(6), s(2), 0);
        _status.MaximumSize = new Size(barWidth + s(2), 0);
        _connect.SetFont(fonts.Small);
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
        // The number of tasks next to the title, also visible while the section is collapsed.
        var header = tasks.Count > 0 ? $"Asana ({tasks.Count}개)" : "Asana";
        if (_header.Text != header) _header.Text = header;
        if (_status.Text != status) _status.Text = status;
        _status.ForeColor = error ? Theme.Error : Theme.MutedText;
        _needsConnection = needsConnection;
        UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        bool show = !_collapsed && _tasks.Count > 0;
        if (show != _listShown)
        {
            if (!show) _hiddenScroll = -_list.AutoScrollPosition.Y;
            _listShown = show;
            _list.Visible = show;
            if (show && _rowsStale) BuildRows(_hiddenScroll);
            else if (show)
            {
                _list.PerformLayout(); // a panel that was hidden has no scroll range yet; the position would become 0
                _list.AutoScrollPosition = new Point(0, _hiddenScroll);
            }
        }
        _status.Visible = !_collapsed && _status.Text.Length > 0;
        _connect.Visible = !_collapsed && _needsConnection;
    }

    /// <summary>
    /// Rows are built only while the list is shown: a hidden scrolling panel does not move new rows to its
    /// scroll position, so after showing it the scroll bar and the rows would disagree.
    /// </summary>
    private void BuildRows()
    {
        if (_listShown) BuildRows(-_list.AutoScrollPosition.Y);
        else _rowsStale = true;
    }

    /// <param name="oldScroll">The scroll position for the rows built last (of height <see cref="_rowHeight"/>).</param>
    private void BuildRows(int oldScroll)
    {
        if (_scale is not { } scale) return;
        var (fonts, s, width) = scale;
        _rowsStale = false;
        _today = DateOnly.FromDateTime(DateTime.Now);
        int rowHeight = fonts.Small.Height + s(5);
        // Keep the same task on top when the row height changes with the DPI.
        int scroll = _rowHeight == 0 ? 0 : (int)Math.Round(oldScroll * (double)rowHeight / _rowHeight);
        _rowHeight = rowHeight;

        _list.SuspendLayout();
        _list.AutoScrollPosition = Point.Empty; // the rows below are placed in unscrolled coordinates
        _toolTip.RemoveAll();
        foreach (Control c in _list.Controls.Cast<Control>().ToArray()) c.Dispose();

        int rowWidth = width;
        if (_tasks.Count > MaxVisibleRows)
            rowWidth -= SystemInformation.GetVerticalScrollBarWidthForDpi(
                _list.IsHandleCreated ? _list.DeviceDpi : s(96)) + s(4); // s(96) is the form's DPI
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
                    AutoSize = false, Text = text, TextAlign = ContentAlignment.TopRight,
                    ForeColor = due < _today ? Theme.Error : Theme.MutedText,
                    Bounds = new Rectangle(rowWidth - dueWidth, i * rowHeight, dueWidth, rowHeight),
                }.WithFont(fonts.Small));
            }
            var link = new LinkLabel
            {
                AutoSize = false, Text = Ellipsize(task.Name, fonts.Small, nameWidth - s(6)),
                AccessibleName = task.Name, UseMnemonic = false, TabStop = false, LinkBehavior = LinkBehavior.HoverUnderline,
                LinkColor = Theme.Link, Bounds = new Rectangle(0, i * rowHeight, nameWidth, rowHeight),
            }.WithFont(fonts.Small);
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
