namespace DeskInfo;

/// <summary>
/// Borderless window that drops down below the "(9/10)" link like a popup menu and lists the Syncthing
/// folders that are not up to date, with their per-file errors. It closes when it loses focus or on Esc.
/// DPI: PerMonitorV2 with AutoScaleMode.None, like MainForm: WinForms rescales the form font on a DPI change
/// and every pixel size is recomputed here from logical 96-DPI values.
/// </summary>
internal sealed class SyncthingPopup : Form
{
    private const int LogicalMaxTextWidth = 460;

    private readonly SyncthingSnapshot? _snapshot;
    private readonly string? _error;
    private readonly TableLayoutPanel _root = new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1,
    };
    private Font? _bold, _small;
    private int _dpi;

    public SyncthingPopup(SyncthingSnapshot? snapshot, string? error)
    {
        _snapshot = snapshot;
        _error = error;

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        BackColor = Color.White;
        TopMost = true;
        Text = "Syncthing";
        Controls.Add(_root);
        _dpi = DeviceDpi;
        Build();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            const int CS_DROPSHADOW = 0x00020000;
            var cp = base.CreateParams;
            cp.ClassStyle |= CS_DROPSHADOW;
            return cp;
        }
    }

    private int S(int logical) => (int)Math.Round(logical * _dpi / 96.0, MidpointRounding.AwayFromZero);

    /// <summary>Opens below <paramref name="anchor"/> (screen coordinates), kept inside that monitor's working area.</summary>
    public void ShowBelow(Rectangle anchor, IWin32Window owner)
    {
        var screen = Screen.FromRectangle(anchor).WorkingArea;
        Location = new Point(anchor.Left, anchor.Bottom);
        Show(owner);
        PlaceWithin(anchor, screen);
        Activate();
    }

    private void PlaceWithin(Rectangle anchor, Rectangle area)
    {
        int x = Math.Clamp(anchor.Left, area.Left, Math.Max(area.Left, area.Right - Width));
        int y = anchor.Bottom + S(2);
        if (y + Height > area.Bottom) y = Math.Max(area.Top, anchor.Top - Height - S(2)); // open upwards instead
        Location = new Point(x, y);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (DeviceDpi != _dpi)
        {
            _dpi = DeviceDpi;
            Build();
        }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e); // rescales Font
        _dpi = e.DeviceDpiNew;
        Build();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        Close();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape) Close();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Color.Silver);
        e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    /// <summary>(Re)creates the rows with fonts and sizes for the current DPI.</summary>
    private void Build()
    {
        SuspendLayout();
        _root.SuspendLayout();
        foreach (Control c in _root.Controls.Cast<Control>().ToArray()) c.Dispose();
        _root.RowStyles.Clear();
        _bold?.Dispose();
        _small?.Dispose();
        _bold = new Font(Font, FontStyle.Bold);
        _small = new Font(Font.FontFamily, Font.Size * 0.9f, FontStyle.Regular, Font.Unit);

        _root.Padding = new Padding(S(12), S(10), S(12), S(10));
        _root.Margin = Padding.Empty;

        var maxSize = new Size(S(LogicalMaxTextWidth), 0);
        void Add(string text, Font font, Color color, int indent, int top)
        {
            _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _root.Controls.Add(new Label
            {
                AutoSize = true, Text = text, Font = font, ForeColor = color, MaximumSize = maxSize,
                Margin = new Padding(indent, top, 0, 0), UseMnemonic = false,
            });
        }

        if (_snapshot is null)
            Add($"Syncthing 상태를 가져오지 못했습니다{(_error is null ? "." : $": {_error}")}", Font, Color.Firebrick, 0, 0);
        else
        {
            var problems = _snapshot.Folders.Where(f => !f.UpToDate).ToList();
            Add(problems.Count == 0
                    ? $"폴더 {_snapshot.Folders.Count}개 모두 최신 상태입니다."
                    : $"최신 상태가 아닌 폴더 {problems.Count}개 (전체 {_snapshot.Folders.Count}개)",
                _bold, Color.Black, 0, 0);
            foreach (var f in problems)
            {
                Add(f.Label, _bold, Color.Black, 0, S(8));
                Add(f.Problem!, Font, Color.Firebrick, S(10), S(2));
                foreach (var line in f.Errors) Add(line, _small, Color.DimGray, S(10), S(2));
                if (f.ErrorCount > f.Errors.Count)
                    Add($"… 외 {f.ErrorCount - f.Errors.Count}개", _small, Color.DimGray, S(10), S(2));
            }
            Add($"{_snapshot.FetchedAt:HH:mm:ss} 기준", _small, Color.DimGray, 0, S(10));
        }

        _root.ResumeLayout(true);
        ResumeLayout(true);
        ClientSize = _root.GetPreferredSize(Size.Empty);
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _bold?.Dispose();
            _small?.Dispose();
        }
        base.Dispose(disposing);
    }
}
