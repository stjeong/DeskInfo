using System.ComponentModel;
using System.Globalization;
using System.Text.Json;

namespace DeskInfo;

/// <summary>Fonts derived from the form font; rebuilt by the form on every DPI change.</summary>
internal sealed record PanelFonts(Font Header, Font Title, Font Percent, Font Small);

/// <summary>
/// One service (Claude, ChatGPT): a header, the 5-hour and weekly sections, and a status line.
/// Owns its data source and fetch state; the form drives refresh timing, DPI scaling and window fitting.
/// </summary>
internal sealed class ProviderPanel : TableLayoutPanel
{
    private readonly TableLayoutPanel _headerRow;
    private readonly Label _header;
    private readonly ColoredText _usage; // "(C 8/90, W 53/87)" after the name, when UsageInHeader
    private readonly CollapseGlyph _toggle;
    private readonly UsageSection _session;
    private readonly UsageSection _week;
    private readonly Label _status;

    /// <summary>The globe left of the title. The form sets its size and what it opens.</summary>
    public GlobeGlyph Web { get; }

    /// <summary>The service name; the form lets it be dragged to move the panel.</summary>
    public Label Header => _header;

    public ProviderPanel(string name, string title, IUsageSource source, Color accent)
    {
        Name = name;
        Source = source;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        ColumnCount = 2;
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        // Header row: the service name with a collapse/expand triangle right after it.
        _header = new Label { Name = name + "Header", Text = title, AutoSize = true, ForeColor = accent, Anchor = AnchorStyles.Left };
        _toggle = new CollapseGlyph { Name = name + "Toggle", Anchor = AnchorStyles.Left, AccessibleName = title + " 접기/펼치기" };
        _toggle.Click += (_, _) => Collapsed = !Collapsed;
        Web = new GlobeGlyph { Name = name + "Web", Anchor = AnchorStyles.Left };
        _headerRow = new TableLayoutPanel
        {
            Name = name + "HeaderRow", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 4, RowCount = 1, Margin = Padding.Empty, Padding = Padding.Empty,
        };
        _usage = new ColoredText { Name = name + "HeaderUsage", Anchor = AnchorStyles.Left, Visible = false };
        _headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _headerRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _headerRow.Controls.Add(Web, 0, 0);
        _headerRow.Controls.Add(_header, 1, 0);
        _headerRow.Controls.Add(_usage, 2, 0);
        _headerRow.Controls.Add(_toggle, 3, 0);
        RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(_headerRow, 0, 0);
        SetColumnSpan(_headerRow, 2);

        _session = new UsageSection(name + "Session", "Current session", TimeSpan.FromHours(5), accent, this, firstRow: 1);
        _week = new UsageSection(name + "Week", "This week", TimeSpan.FromDays(7), accent, this, firstRow: 1 + UsageSection.RowCount);

        // Plan details (Claude Max): per-model weekly sections, usage by surface, extra usage. Hidden until present.
        _accent = accent;
        int row = 1 + 2 * UsageSection.RowCount;
        _scopedBox = new TableLayoutPanel
        {
            Name = name + "Scoped", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, RowCount = 0, Margin = Padding.Empty, Padding = Padding.Empty, Visible = false,
        };
        _scopedBox.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _scopedBox.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        AddFullRow(_scopedBox, row++);
        _breakdown = new Label { Name = name + "Breakdown", AutoSize = true, ForeColor = Theme.MutedText, Anchor = AnchorStyles.Left, Visible = false };
        AddFullRow(_breakdown, row++);
        _extra = new Label { Name = name + "Extra", AutoSize = true, ForeColor = Theme.MutedText, Anchor = AnchorStyles.Left, Visible = false };
        AddFullRow(_extra, row++);

        _status = new Label { Name = name + "Status", AutoSize = true, ForeColor = Theme.MutedText, Anchor = AnchorStyles.Left };
        AddFullRow(_status, row);
    }

    private void AddFullRow(Control c, int row)
    {
        RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(c, 0, row);
        SetColumnSpan(c, 2);
    }

    /// <summary>Colours that are not set on every update. The form calls UpdateView afterwards for the rest.</summary>
    public void ApplyTheme()
    {
        _breakdown.ForeColor = _extra.ForeColor = Theme.MutedText;
        _session.ApplyTheme();
        _week.ApplyTheme();
        foreach (var section in _scoped.Values) section.ApplyTheme();
        Invalidate(true); // the bars and the triangle
    }

    private readonly Color _accent;
    private readonly TableLayoutPanel _scopedBox;
    private readonly Dictionary<string, UsageSection> _scoped = new(StringComparer.OrdinalIgnoreCase);
    private readonly Label _breakdown;
    private readonly Label _extra;
    private (PanelFonts Fonts, Func<int, int> S, Size BarSize)? _scale;

    public IUsageSource Source { get; }
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public UsageSnapshot? Last { get; set; }

    /// <summary>
    /// Adds the session and week usage with their pace markers to the title, e.g. "Claude (C 8/90, W 53/87)":
    /// used % / elapsed % of the window. Each part turns from the text colour to red as the usage nears the marker.
    /// </summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool UsageInHeader { get; init; }

    public string? Error { get; private set; }
    public bool Fetching { get; private set; }
    public DateTime NextFetch { get; private set; } = DateTime.MinValue;

    private bool _collapsed;
    private int _headerGap;

    /// <summary>Collapsed: only the header row is shown. The form saves this and re-fits the window.</summary>
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Collapsed
    {
        get => _collapsed;
        set
        {
            if (_collapsed == value) return;
            _collapsed = value;
            SuspendLayout();
            _session.SetVisible(!value);
            _week.SetVisible(!value);
            _status.Visible = !value;
            _scopedBox.Visible = !value && _scoped.Values.Any(s => s.Shown);
            _breakdown.Visible = !value && _breakdown.Text.Length > 0;
            _extra.Visible = !value && _extra.Text.Length > 0;
            _toggle.Collapsed = value;
            _headerRow.Margin = new Padding(0, 0, 0, value ? 0 : _headerGap);
            ResumeLayout(true);
            CollapsedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? CollapsedChanged;

    public void ApplyScale(PanelFonts fonts, Func<int, int> s, Size barSize, int topGap)
    {
        Margin = new Padding(0, topGap, 0, 0);
        Padding = Padding.Empty;
        // Keep the width of the expanded panel when collapsed, so the window does not jump narrower.
        MinimumSize = new Size(barSize.Width + s(6), 0);
        _header.SetFont(fonts.Header);
        _header.Margin = new Padding(s(1), 0, s(2), 0);
        _usage.SetFont(fonts.Header);
        _usage.Margin = new Padding(s(2), 0, s(4), 0);
        _headerGap = s(6);
        _headerRow.Margin = new Padding(0, 0, 0, _collapsed ? 0 : _headerGap);
        // The triangle follows the header text size; the space around it makes the click target larger.
        int glyph = Math.Max(s(8), (int)Math.Round(fonts.Header.Height * 0.55));
        _toggle.Size = new Size(glyph + s(8), glyph + s(8));
        _toggle.Margin = Padding.Empty;
        _session.ApplyScale(fonts, s, barSize, topGap: 0);
        _week.ApplyScale(fonts, s, barSize, topGap: s(10));
        _scale = (fonts, s, barSize);
        foreach (var section in _scoped.Values) section.ApplyScale(fonts, s, barSize, topGap: s(10));
        _breakdown.SetFont(fonts.Small);
        _breakdown.Margin = new Padding(s(2), s(8), s(2), 0);
        _breakdown.MaximumSize = new Size(barSize.Width + s(2), 0);
        _extra.SetFont(fonts.Small);
        _extra.Margin = new Padding(s(2), s(3), s(2), 0);
        _extra.MaximumSize = new Size(barSize.Width + s(2), 0);
        _status.SetFont(fonts.Small);
        _status.Margin = new Padding(s(2), s(8), s(2), 0);
        _status.MaximumSize = new Size(barSize.Width + s(2), 0); // wrap long errors to the bar width
    }

    public async Task RefreshAsync(int intervalSeconds, CancellationToken ct)
    {
        if (Fetching) return;
        Fetching = true;
        try
        {
            Last = await Source.FetchAsync(ct);
            Error = null;
            NextFetch = DateTime.Now.AddSeconds(intervalSeconds);
        }
        catch (UsageException ex)
        {
            Error = ex.Message;
            NextFetch = DateTime.Now.AddSeconds(ex.RetryAfterSeconds ?? intervalSeconds);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException or UnauthorizedAccessException)
        {
            Error = ex is TaskCanceledException ? "요청 시간이 초과되었습니다." : ex.Message;
            NextFetch = DateTime.Now.AddSeconds(intervalSeconds);
        }
        finally
        {
            Fetching = false;
        }
    }

    private IReadOnlyList<(string, Color)> HeaderUsage()
    {
        if (!UsageInHeader) return [];
        var parts = new List<(string, Color)>();
        foreach (var (label, section) in new[] { ("C", _session), ("W", _week) })
        {
            if (section.Used is not { } used) continue;
            parts.Add((parts.Count == 0 ? "(" : ", ", Theme.MutedText));
            var text = section.Elapsed is { } elapsed ? $"{label} {used:0}/{elapsed:0}" : $"{label} {used:0}";
            parts.Add((text, PaceColor(used, section.Elapsed)));
        }
        if (parts.Count > 0) parts.Add((")", Theme.MutedText));
        return parts;
    }

    /// <summary>The text colour while far below the marker, blending to red as the usage reaches it.</summary>
    internal static Color PaceColor(double used, double? elapsed)
    {
        double t = elapsed is not { } el ? 0 : el <= 0 ? (used > 0 ? 1 : 0) : Math.Clamp(used / el, 0, 1);
        Color from = Theme.Text, to = Theme.CriticalUsage;
        int Mix(int a, int b) => (int)Math.Round(a + (b - a) * t);
        return Color.FromArgb(Mix(from.R, to.R), Mix(from.G, to.G), Mix(from.B, to.B));
    }

    public void UpdateView(DateTimeOffset now, bool sample)
    {
        _session.Update(Last?.Session, now);
        _week.Update(Last?.Week, now);
        UpdateExtras(Last?.Extras, now);
        _usage.Parts = HeaderUsage();

        string status;
        if (Fetching && Last is null) status = "불러오는 중…";
        else if (Error is not null) status = "⚠ " + Error;
        else if (Last is not null)
            status = (Last.Source ?? $"업데이트 {Last.FetchedAt.ToLocalTime():HH:mm:ss}") +
                     (string.IsNullOrEmpty(Last.Plan) ? "" : $" · {char.ToUpperInvariant(Last.Plan[0])}{Last.Plan[1..]} 플랜") +
                     (sample ? " · 샘플 데이터" : "");
        else status = "";

        _status.ForeColor = Error is null ? Theme.MutedText : Theme.Error;
        if (_status.Text != status) _status.Text = status;
    }

    /// <summary>Per-model weekly sections, usage by surface and extra usage. Each part is hidden when absent.</summary>
    private void UpdateExtras(UsageExtras? extras, DateTimeOffset now)
    {
        // Per-model weekly limits ("This week · Fable"). A section is created the first time its model appears
        // and hidden (not removed) if it disappears later.
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var limit in extras?.Scoped ?? [])
        {
            present.Add(limit.Name);
            if (!_scoped.TryGetValue(limit.Name, out var section))
            {
                _scopedBox.SuspendLayout();
                section = new UsageSection(Name + "Scoped" + _scoped.Count, $"This week · {limit.Name}",
                    TimeSpan.FromDays(7), _accent, _scopedBox, firstRow: _scoped.Count * UsageSection.RowCount);
                _scopedBox.RowCount = (_scoped.Count + 1) * UsageSection.RowCount;
                _scoped.Add(limit.Name, section);
                if (_scale is { } sc) section.ApplyScale(sc.Fonts, sc.S, sc.BarSize, topGap: sc.S(10));
                _scopedBox.ResumeLayout(true);
            }
            section.SetVisible(true);
            section.Update(limit.Window, now);
        }
        foreach (var (name, section) in _scoped)
            if (!present.Contains(name)) section.SetVisible(false);
        _scopedBox.Visible = !_collapsed && present.Count > 0;

        // "이번 주 사용처 · Claude Code 2% · Chats 1%": share of the weekly limit, surfaces with no use left out.
        var used = (extras?.Breakdown ?? []).Where(b => b.PercentOfUsage > 0 || b.PercentOfLimit > 0)
            .OrderByDescending(b => b.PercentOfLimit).ThenByDescending(b => b.PercentOfUsage).ToList();
        SetLine(_breakdown, used.Count == 0 ? "" :
            "이번 주 사용처 · " + string.Join(" · ", used.Select(b =>
                $"{b.Name} {(b.PercentOfLimit >= 1 ? $"{b.PercentOfLimit:0}%" : "1% 미만")}")));

        // "추가 사용량(크레딧) $3.20 / $50.00 · 6%"
        string extraText = "";
        if (extras?.Extra is { } x)
        {
            extraText = $"추가 사용량(크레딧) {Money(x.Used, x.Currency)}";
            if (x.Limit is { } limit) extraText += $" / {Money(limit, x.Currency)}";
            if (x.Percent is { } p) extraText += $" · {p:0}%";
        }
        SetLine(_extra, extraText);
    }

    private void SetLine(Label label, string text)
    {
        if (label.Text != text) label.Text = text;
        label.Visible = !_collapsed && text.Length > 0;
    }

    private static string Money(decimal amount, string currency) =>
        currency.Equals("USD", StringComparison.OrdinalIgnoreCase)
            ? amount.ToString("$#,0.00", CultureInfo.InvariantCulture)
            : $"{amount.ToString("#,0.##", CultureInfo.InvariantCulture)} {currency}";
}

/// <summary>One usage window: title + percent, bar with pace marker, pace line, reset line.</summary>
internal sealed class UsageSection
{
    public const int RowCount = 4;

    private readonly TimeSpan _defaultLength;
    private readonly Label _title;
    private readonly Label _percent;
    private readonly UsageBar _bar;
    private readonly Label _pace;
    private readonly Label _reset;

    public UsageSection(string name, string title, TimeSpan defaultLength, Color accent, TableLayoutPanel root, int firstRow)
    {
        _defaultLength = defaultLength;
        _title = new Label { Name = name + "Title", Text = title, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
        _percent = new Label { Name = name + "Percent", Text = "–", AutoSize = true, Anchor = AnchorStyles.Right | AnchorStyles.Bottom, TextAlign = ContentAlignment.BottomRight };
        _bar = new UsageBar { Name = name + "Bar", Anchor = AnchorStyles.Left | AnchorStyles.Right, Accent = accent };
        _pace = new Label { Name = name + "Pace", AutoSize = true, Anchor = AnchorStyles.Left, Visible = false };
        _reset = new Label { Name = name + "Reset", AutoSize = true, ForeColor = Theme.MutedText, Anchor = AnchorStyles.Left };

        for (int i = 0; i < RowCount; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(_title, 0, firstRow);
        root.Controls.Add(_percent, 1, firstRow);
        root.Controls.Add(_bar, 0, firstRow + 1);
        root.SetColumnSpan(_bar, 2);
        root.Controls.Add(_pace, 0, firstRow + 2);
        root.SetColumnSpan(_pace, 2);
        root.Controls.Add(_reset, 0, firstRow + 3);
        root.SetColumnSpan(_reset, 2);
    }

    public void ApplyTheme() => _reset.ForeColor = Theme.MutedText;

    private bool _shown = true;

    public bool Shown => _shown;

    /// <summary>Shows or hides the whole section (panel collapsed). The pace line also stays hidden while empty.</summary>
    public void SetVisible(bool visible)
    {
        _shown = visible;
        _title.Visible = visible;
        _percent.Visible = visible;
        _bar.Visible = visible;
        _pace.Visible = visible && _pace.Text.Length > 0;
        _reset.Visible = visible;
    }

    public void ApplyScale(PanelFonts fonts, Func<int, int> s, Size barSize, int topGap)
    {
        _title.SetFont(fonts.Title);
        _percent.SetFont(fonts.Percent);
        _pace.SetFont(fonts.Small);
        _reset.SetFont(fonts.Small);

        _title.Margin = new Padding(s(2), topGap, s(8), s(3));
        _percent.Margin = new Padding(s(8), topGap, s(2), s(1));
        _bar.Margin = new Padding(s(3), 0, s(3), 0);
        _bar.MinimumSize = barSize;
        _bar.Size = barSize;
        _pace.Margin = new Padding(s(2), s(5), s(2), 0);
        _pace.MaximumSize = new Size(barSize.Width + s(2), 0); // wrap instead of widening the window
        _reset.Margin = new Padding(s(2), s(2), s(2), 0);
    }

    /// <summary>The usage % shown last; null when unknown.</summary>
    public double? Used { get; private set; }

    /// <summary>Where the pace marker was drawn last (% of the window passed); null when unknown.</summary>
    public double? Elapsed { get; private set; }

    public void Update(UsageWindow? w, DateTimeOffset now)
    {
        var length = w?.Length ?? _defaultLength;
        var pct = w?.Utilization;
        var elapsed = ElapsedPercent(w, length, now);
        Used = pct;
        Elapsed = elapsed;
        _bar.Value = pct;
        _bar.ElapsedPercent = elapsed;
        Set(_percent, pct is { } p ? $"{p:0}%" : "–");
        _percent.ForeColor = pct switch
        {
            null => Theme.UnknownPercent,
            < 70 => Theme.NormalPercent,
            _ => _bar.ColorFor(pct),
        };

        var (paceText, paceColor) = FormatPace(w, length, elapsed, now);
        Set(_pace, paceText);
        _pace.Visible = _shown && paceText.Length > 0;
        _pace.ForeColor = paceColor;
        Set(_reset, FormatReset(w, now));
    }

    /// <summary>How far through the window we are (0–100), from the reset time and the window length.</summary>
    private static double? ElapsedPercent(UsageWindow? w, TimeSpan length, DateTimeOffset now)
    {
        if (w?.ResetsAt is not { } at) return null;
        var left = at - now;
        if (left > length) left = length;
        return Math.Clamp((1 - left / length) * 100, 0, 100);
    }

    /// <summary>
    /// Compares usage with an even pace: after 1 of 7 days, about 14% "should" be used.
    /// Also projects when the limit would be hit at the current average rate, if that is before the reset.
    /// </summary>
    private static (string Text, Color Color) FormatPace(UsageWindow? w, TimeSpan length, double? elapsed, DateTimeOffset now)
    {
        if (w?.Utilization is not { } used || elapsed is not { } el || w.ResetsAt is not { } at)
            return ("", Theme.MutedText);

        var diff = used - el;
        if (diff < 1) return ("", Theme.MutedText);

        var color = diff >= 5 ? Theme.Error
            : Theme.MutedText;
        var text = $"시간 {el:0}% 경과 · 적정 {el:0}% 대비 {diff:0}%p 초과";

        var elapsedTime = length * (el / 100);
        if (used >= 100)
        {
            text += "\n한도 도달";
        }
        // Projection needs some history: skip it in the first 5% of the window (15 min of 5 h, 8 h of a week).
        else if (used > 0 && el >= 5 && elapsedTime > TimeSpan.FromMinutes(5))
        {
            var toLimit = elapsedTime * ((100 - used) / used);
            if (now + toLimit < at)
                text += $"\n이 속도면 {FormatSpan(toLimit)} 뒤 소진 (초기화 {FormatSpan(at - now - toLimit)} 전)";
        }
        return (text, color);
    }

    private static void Set(Label l, string text)
    {
        if (l.Text != text) l.Text = text;
    }

    private static string FormatSpan(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{(int)t.TotalDays}일 {t.Hours}시간"
        : t.TotalHours >= 1 ? $"{(int)t.TotalHours}시간 {t.Minutes}분"
        : $"{Math.Max(1, (int)Math.Ceiling(t.TotalMinutes))}분";

    private static string FormatReset(UsageWindow? w, DateTimeOffset now)
    {
        if (w is null) return "데이터 없음";
        if (w.ResetsAt is not { } at) return w.Utilization is > 0 ? "초기화 시각 알 수 없음" : "사용 기록 없음";

        var left = at - now;
        if (left <= TimeSpan.Zero) return "초기화됨 · 다음 갱신 대기";

        var local = at.ToLocalTime();
        var ko = CultureInfo.GetCultureInfo("ko-KR");
        string when = local.Date == now.ToLocalTime().Date
            ? local.ToString("tt h:mm", ko)
            : local.ToString("M월 d일 (ddd) tt h:mm", ko);
        return $"{FormatSpan(left)} 후 초기화 · {when}";
    }
}
