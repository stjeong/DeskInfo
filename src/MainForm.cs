namespace DeskInfo;

/// <summary>
/// Small always-on-top window showing plan usage for Claude and ChatGPT: Current session (5-hour window)
/// and This week (7-day window), each with a time-elapsed pace comparison.
/// DPI: PerMonitorV2 with AutoScaleMode.None. WinForms rescales the window and the form font on a DPI change;
/// every pixel size (padding, margins, bar size) is recomputed here from logical 96-DPI values, so repeated
/// DPI changes never accumulate rounding drift.
/// </summary>
public sealed partial class MainForm : Form
{
    private const int LogicalBarWidth = 280;

    /// <summary>Major.Minor.Build from the csproj <c>&lt;Version&gt;</c> (or the tag the release was built from).</summary>
    internal static string AppVersion { get; } =
        typeof(MainForm).Assembly.GetName().Version?.ToString(3) ?? "?";

    private static readonly string BaseTitle = $"{Environment.MachineName} Info v{AppVersion}";

    private readonly AppSettings _settings;
    private readonly bool _offline;
    private readonly CancellationTokenSource _cts = new();

    private readonly TableLayoutPanel _root = new() { Name = "root" };
    private readonly ProviderPanel[] _panels;
    private readonly ContextMenuStrip _menu = new();
    private readonly ToolStripMenuItem _topMostItem;
    private readonly ToolStripMenuItem _darkItem;
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 1000 };

    private int _dpi;
    private PanelFonts? _fonts;

    public MainForm(AppSettings settings, bool offline = false)
    {
        _settings = settings;
        _offline = offline;

        Text = BaseTitle;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        Theme.Dark = settings.DarkTheme;
        TopMost = settings.TopMost;
        StartPosition = FormStartPosition.Manual;
        Icon = LoadAppIcon();

        _panels =
        [
            new ProviderPanel("claude", "Claude", new ClaudeUsageSource(), UsageBar.ClaudeAccent) { UsageInHeader = true },
            new ProviderPanel("chatgpt", "ChatGPT", new CodexUsageSource(), UsageBar.ChatGptAccent),
        ];

        SetUpWebGlyph(_panels[0].Web, "Claude 웹 페이지 열기", () => "https://claude.ai/");
        SetUpWebGlyph(_panels[1].Web, "ChatGPT 웹 페이지 열기", () => "https://chatgpt.com/");

        _root.AutoSize = true;
        _root.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _root.ColumnCount = 1;
        _root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        foreach (var panel in _panels)
        {
            panel.Collapsed = settings.CollapsedPanels.Contains(panel.Name, StringComparer.OrdinalIgnoreCase);
            panel.CollapsedChanged += (_, _) => OnPanelCollapsedChanged(panel.Name, panel.Collapsed);
        }
        PruneSavedPrograms();
        // The sections in the saved order (rearranged by dragging their titles); the footer always comes last.
        _sections = OrderSections(
        [
            new Section(_panels[0], _panels[0].Header, 20),
            new Section(_panels[1], _panels[1].Header, 20),
            new Section(CreateAsanaSection(), _asana.Header, 20),
            new Section(CreateGitHubSection(), _gitHubTitle, 20),
            new Section(CreateSyncthingSection(), _syncthingTitle, 14, Hidden: !(_offline || SyncthingSource.IsInstalled)),
            new Section(CreateProgramsSection(), _programsTitle, 14),
        ], settings.SectionOrder);
        for (int i = 0; i < _sections.Count; i++)
        {
            _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _root.Controls.Add(_sections[i].Control, 0, i);
            SetUpSectionDrag(_sections[i]);
        }
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.Controls.Add(CreateFooter(), 0, _sections.Count);
        Controls.Add(_dropLine);
        Controls.Add(_root);

        _menu.Items.Add("지금 새로 고침", null, (_, _) => _ = RefreshAsync());
        _topMostItem = new ToolStripMenuItem("항상 위에 표시", null, (_, _) => ToggleTopMost()) { Checked = TopMost };
        _menu.Items.Add(_topMostItem);
        _menu.Items.Add(CreateFollowMenuItem());
        _darkItem = new ToolStripMenuItem("다크 테마", null, (_, _) => ToggleDarkTheme()) { Checked = settings.DarkTheme };
        _menu.Items.Add(_darkItem);
        _menu.Items.Add("Asana 연결 설정…", null, (_, _) => ConfigureAsana());
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(UpdateText, null, (_, _) => _ = UpdateToLatestAsync());
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("종료", null, (_, _) => Close());
        ContextMenuStrip = _menu;
        foreach (Control c in AllControls(this))
        {
            c.ContextMenuStrip = _menu;
            if (c is not (ButtonBase or LinkLabel or TextBoxBase or CollapseGlyph or GlobeGlyph)) // interacting with these must not trigger a refresh
                c.DoubleClick += (_, _) => _ = RefreshAsync();
        }

        _dpi = DeviceDpi;
        ApplyScale();
        ApplyTheme();
        RestoreLocation();

        _tick.Tick += (_, _) => OnTick();
    }

    // ---------- DPI ----------

    private int S(int logical) => (int)Math.Round(logical * _dpi / 96.0, MidpointRounding.AwayFromZero);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyTo(this); // the title bar
        if (DeviceDpi != _dpi)
        {
            _dpi = DeviceDpi;
            ApplyScale();
        }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e); // resizes the window and rescales Font
        _dpi = e.DeviceDpiNew;
        ApplyScale();
        SnapToTarget(); // the invisible border width changes with DPI even if the size does not
    }

    /// <summary>Recomputes every DPI- or font-dependent size from logical values and the current form font.</summary>
    private void ApplyScale()
    {
        SuspendLayout();
        _root.SuspendLayout();

        var old = _fonts;
        var f = Font;
        _fonts = new PanelFonts(
            Header: new Font(f.FontFamily, f.Size * 1.1f, FontStyle.Bold, f.Unit),
            Title: new Font(f, FontStyle.Bold),
            Percent: new Font(f.FontFamily, f.Size * 1.25f, FontStyle.Bold, f.Unit),
            Small: new Font(f.FontFamily, f.Size * 0.9f, FontStyle.Regular, f.Unit));

        _root.Padding = new Padding(S(14), S(10), S(14), S(10));
        _root.Margin = Padding.Empty;

        // Bar height follows the text height so it looks right at any DPI/font.
        var barSize = new Size(S(LogicalBarWidth), Math.Max(S(6), (int)Math.Round(_fonts.Small.Height * 0.6)));
        for (int i = 0; i < _panels.Length; i++)
            _panels[i].ApplyScale(_fonts, S, barSize, topGap: i == 0 ? 0 : S(20));
        _asana.ApplyScale(_fonts, S, barSize.Width, topGap: S(20));
        foreach (var p in _panels) ScaleWebGlyph(p.Web, _fonts);
        ScaleWebGlyph(_asana.Web, _fonts);
        ApplyGitHubScale(_fonts);
        ApplySyncthingScale(_fonts);
        RebuildProgramList();
        ApplyFooterScale(_fonts.Small);
        ApplySectionGaps();

        _root.ResumeLayout(true);
        ResumeLayout(true);
        FitToContent();

        if (old is not null)
        {
            old.Header.Dispose();
            old.Title.Dispose();
            old.Percent.Dispose();
            old.Small.Dispose();
        }
    }

    /// <summary>
    /// Sizes the window to the layout's preferred size. Done explicitly instead of Form.AutoSize because
    /// AutoSize does not re-fit the window after WinForms applies the DPI-change suggested bounds.
    /// </summary>
    private void FitToContent()
    {
        var size = _root.GetPreferredSize(Size.Empty);
        if (ClientSize != size) ClientSize = size;
    }

    // ---------- lifecycle ----------

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_offline)
            ShowSample();
        else
        {
            _tick.Start();
            StartFollowing();
            StartProgramWatcher();
            // Programs that started before DeskInfo asked when nobody answered: they learn the theme and this window now.
            BroadcastTheme();
        }
        UpdateView();
        EnsureTopMost();
        _ = CheckForUpdateIfDueAsync();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_offline) SaveSettings();
        _tick.Stop();
        _updateBlink.Stop();
        StopFollowing();
        StopProgramWatcher();
        _cts.Cancel();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tick.Dispose();
            _updateBlink.Dispose();
            _syncthing.Dispose();
            _webToolTip.Dispose();
            _asanaClient?.Dispose();
            DisposeFollowing();
            StopProgramWatcher();
            foreach (var p in _panels) p.Source.Dispose();
            _cts.Dispose();
            _menu.Dispose();
            if (_fonts is not null)
            {
                _fonts.Header.Dispose();
                _fonts.Title.Dispose();
                _fonts.Percent.Dispose();
                _fonts.Small.Dispose();
            }
        }
        base.Dispose(disposing);
    }

    /// <summary>Remembers which panels are collapsed (saved right away, so it survives a crash) and re-fits the window.</summary>
    private void OnPanelCollapsedChanged(string name, bool collapsed)
    {
        _settings.CollapsedPanels.RemoveAll(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        if (collapsed) _settings.CollapsedPanels.Add(name);
        if (!_offline) _settings.Save();
        FitToContent();
    }

    private void SaveSettings()
    {
        if (WindowState == FormWindowState.Normal)
        {
            _settings.X = Left;
            _settings.Y = Top;
        }
        _settings.TopMost = TopMost;
        _settings.Save();
    }

    private void RestoreLocation()
    {
        if (_settings.X is int x && _settings.Y is int y)
        {
            var probe = new Rectangle(x, y, S(100), S(40));
            if (Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(probe)))
            {
                Location = new Point(x, y);
                return;
            }
        }
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        Location = new Point(wa.Right - S(360), wa.Top + S(40));
    }

    /// <summary>Loads the multi-size app icon embedded in the assembly (falls back to a system icon).</summary>
    internal static Icon LoadAppIcon()
    {
        using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("DeskInfo.ico");
        return stream is null ? SystemIcons.Application : new Icon(stream);
    }

    private void ToggleTopMost()
    {
        TopMost = !TopMost;
        _topMostItem.Checked = TopMost;
    }

    internal void ToggleDarkTheme()
    {
        Theme.Dark = _settings.DarkTheme = _darkItem.Checked = !_settings.DarkTheme;
        _darkBox.Checked = _settings.DarkTheme; // after the setting, so its CheckedChanged sees no difference
        BroadcastTheme(); // tell other programs (WM_USER_SET_CURRENT_THEME)
        if (!_offline) _settings.Save(); // right away, like the collapsed panels
        ApplyTheme();
        UpdateView();
        UpdateSyncthingView();
        foreach (var window in Application.OpenForms.OfType<AsanaFormBase>().ToArray()) window.ApplyTheme();
    }

    /// <summary>Sets the colours that are not set on every update.</summary>
    private void ApplyTheme()
    {
        Theme.ApplyTo(this);
        Theme.ApplyTo(_menu);
        foreach (var p in _panels) p.ApplyTheme();
        _asana.ApplyTheme();
        _pinBox!.ForeColor = Theme.SecondaryText;
        _syncthingStatus.ForeColor = Theme.MutedText;
        _gitHubWeb.Invalidate();
        _syncthingWeb.Invalidate();
        _syncthingToggle.Invalidate();
        Theme.ApplyTo(_webToolTip);
        Theme.ApplyTo(_updateLink!);
        RebuildProgramList(); // the PID colour and the buttons
    }

    // ---------- data ----------

    private void OnTick()
    {
        var now = DateTime.Now;
        foreach (var p in _panels)
            if (!p.Fetching && now >= p.NextFetch)
                _ = RefreshPanelAsync(p);
        EnsureTopMost();
        UpdateGitHubRows(Environment.TickCount64);
        OnSyncthingTick();
        OnAsanaTick();
        _ = CheckForUpdateIfDueAsync();
        UpdateView(); // keep the "resets in" countdowns current
    }

    /// <summary>Refreshes every service now (menu, double-click, tray).</summary>
    private Task RefreshAsync() => Task.WhenAll(_panels.Select(RefreshPanelAsync).Append(RefreshSyncthingAsync()).Append(RefreshAsanaAsync()));

    private async Task RefreshPanelAsync(ProviderPanel panel)
    {
        if (_offline || panel.Fetching) return;
        var refresh = panel.RefreshAsync(Math.Max(30, _settings.IntervalSeconds), _cts.Token);
        UpdateView(); // shows "불러오는 중…" on the first load
        await refresh;
        if (!IsDisposed && !_cts.IsCancellationRequested) UpdateView();
    }

    private void ShowSample()
    {
        var now = DateTimeOffset.Now;
        _panels[0].Last = new UsageSnapshot(
            new UsageWindow(42, now.AddHours(2).AddMinutes(17)),
            new UsageWindow(73, now.AddDays(3).AddHours(5)),
            "max 5x", now,
            Extras: new UsageExtras(
                [new ScopedLimit("Fable", new UsageWindow(31, now.AddDays(3).AddHours(5)))],
                [new UsageShare("Claude Code", 61, 84), new UsageShare("Chats", 12, 16), new UsageShare("Cowork", 0, 0)],
                new ExtraUsage(3.2m, 50m, "USD", 6)));
        _panels[1].Last = new UsageSnapshot(
            new UsageWindow(19, now.AddHours(4), TimeSpan.FromMinutes(300)),
            new UsageWindow(3, now.AddDays(6).AddHours(20), TimeSpan.FromMinutes(10080)),
            "plus", now, "Codex 로컬 기록 기준");
        ShowAsanaSample();
        ShowSyncthingSample();
        ShowProgramsSample();
    }

    private void UpdateView()
    {
        var now = DateTimeOffset.Now;
        foreach (var p in _panels) p.UpdateView(now, sample: _offline);
        UpdateAsanaView();
        FitToContent();
    }

    internal static IEnumerable<Control> AllControls(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            yield return c;
            foreach (var d in AllControls(c)) yield return d;
        }
    }
}
