using System.Text.RegularExpressions;

namespace DeskInfo;

/// <summary>Shows one task: fields, description, subtasks, attachments and comments. Read-only.</summary>
internal sealed partial class AsanaTaskForm : AsanaFormBase
{
    private const int LinesPerBlock = 20;

    private readonly AsanaTask _task;
    private readonly Func<CancellationToken, Task<AsanaTaskDetail>> _load;
    private readonly CancellationTokenSource _cts = new();
    private readonly StableScrollPanel _scroll = new() { Dock = DockStyle.Fill, AutoScroll = true };
    private readonly TableLayoutPanel _root = new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Location = Point.Empty,
    };
    private AsanaTaskDetail? _detail;
    private string? _error;
    private bool _loading;
    private bool _ready;

    [GeneratedRegex(@"https?://[^\s<>""]+")]
    private static partial Regex UrlPattern();

    public AsanaTaskForm(AsanaTask task, Func<CancellationToken, Task<AsanaTaskDetail>> load, Font baseFont, int baseDpi)
        : base(baseFont, baseDpi)
    {
        _task = task;
        _load = load;
        Text = $"{task.Name} - Asana";
        _scroll.Controls.Add(_root);
        Controls.Add(_scroll);
        _scroll.HandleCreated += (_, _) => Theme.ApplyScrollBars(_scroll);
    }

    public void ShowBeside(Rectangle main)
    {
        PrepareBeside(main, new Size(540, 600));
        _ready = true;
        Show();
        Activate();
        _ = ReloadAsync();
    }

    public async Task ReloadAsync()
    {
        if (_loading) return;
        _loading = true;
        _error = null;
        ApplyScale();
        try
        {
            _detail = await _load(_cts.Token);
        }
        catch (UsageException ex) { _error = ex.Message; }
        catch (OperationCanceledException) { return; } // the window was closed
        finally { _loading = false; }
        if (!IsDisposed) ApplyScale();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _cts.Cancel();
        base.OnFormClosed(e);
    }

    protected override void OnClientSizeChanged(EventArgs e)
    {
        base.OnClientSizeChanged(e);
        if (!_ready || WindowState == FormWindowState.Minimized) return;
        _root.SuspendLayout();
        SetTextWidths();
        _root.ResumeLayout(true);
    }

    /// <summary>Wraps every text to the window width. Space for the scroll bar is always reserved.</summary>
    private void SetTextWidths()
    {
        int width = Math.Max(S(100), ClientSize.Width - _root.Padding.Horizontal - ScrollBarWidth);
        foreach (Control c in _root.Controls) c.MaximumSize = new Size(width - c.Margin.Horizontal, 0);
    }

    /// <summary>(Re)creates the content with the fonts and sizes for the current DPI.</summary>
    protected override void ApplyScale()
    {
        Theme.ApplyScrollBars(_scroll);
        int scroll = -_scroll.AutoScrollPosition.Y;
        MinimumSize = new Size(S(320), S(240));
        _scroll.SuspendLayout();
        _root.SuspendLayout();
        foreach (Control c in _root.Controls.Cast<Control>().ToArray()) c.Dispose();
        _root.RowStyles.Clear();
        _root.Padding = new Padding(S(16), S(14), S(16), S(16));
        _root.Margin = Padding.Empty;

        AddText(_detail?.Name ?? _task.Name, Title, Theme.Text, 0, 0);
        AddLink("Asana에서 열기", () => OpenUrl(_detail?.Url ?? _task.Url), S(4));
        if (_error is not null)
        {
            AddText("⚠ " + _error, Regular, Theme.Error, 0, S(12));
            // Deferred: reloading replaces the clicked link itself.
            AddLink("다시 시도", () => BeginInvoke(() => _ = ReloadAsync()), S(4));
        }
        else if (_detail is null) AddText("불러오는 중…", Regular, Theme.MutedText, 0, S(12));
        if (_detail is not null) AddDetail(_detail);

        SetTextWidths();
        _root.ResumeLayout(true);
        _scroll.ResumeLayout(true);
        _scroll.AutoScrollPosition = new Point(0, scroll);
    }

    private void AddDetail(AsanaTaskDetail d)
    {
        int top = S(12);
        foreach (var (label, value) in d.Fields)
        {
            AddText($"{label}: {value}", Regular, Theme.SecondaryText, 0, top);
            top = S(3);
        }

        AddHeading("설명");
        if (string.IsNullOrWhiteSpace(d.Notes)) AddText("설명이 없습니다.", Regular, Theme.MutedText, 0, S(4));
        else AddBody(d.Notes, 0);

        if (d.Subtasks.Count > 0)
        {
            AddHeading($"하위 작업 ({d.Subtasks.Count(x => x.Completed)}/{d.Subtasks.Count})");
            foreach (var x in d.Subtasks)
                AddText((x.Completed ? "☑ " : "☐ ") + x.Name, Regular, x.Completed ? Theme.MutedText : Theme.Text, 0, S(3));
        }
        if (d.Attachments.Count > 0)
        {
            AddHeading($"첨부 파일 ({d.Attachments.Count})");
            foreach (var x in d.Attachments)
            {
                if (x.Url is null) AddText(x.Name, Regular, Theme.Text, 0, S(3));
                else AddLink(x.Name, () => OpenUrl(x.Url), S(3));
            }
        }

        AddHeading($"댓글 ({d.Comments.Count})");
        if (d.Comments.Count == 0) AddText("댓글이 없습니다.", Regular, Theme.MutedText, 0, S(4));
        foreach (var x in d.Comments)
        {
            AddText($"{x.Author} · {AsanaClient.Format(x.At)}", Small, Theme.MutedText, 0, S(10));
            AddBody(x.Text, S(8));
        }
    }

    private void AddHeading(string text) => AddText(text, Bold, Theme.Text, 0, S(16));

    private void AddText(string text, Font font, Color color, int indent, int top) => AddRow(new Label
    {
        AutoSize = true, Text = text, ForeColor = color, UseMnemonic = false, Margin = new Padding(indent, top, 0, 0),
    }.WithFont(font));

    private void AddLink(string text, Action click, int top)
    {
        var link = new LinkLabel
        {
            AutoSize = true, Text = text, UseMnemonic = false, TabStop = false, Margin = new Padding(0, top, 0, 0),
        }.WithFont(Regular);
        Theme.ApplyTo(link);
        link.LinkClicked += (_, _) => click();
        AddRow(link);
    }

    /// <summary>Multi-line text whose web addresses are clickable, split into blocks so no single label gets huge.</summary>
    private void AddBody(string text, int indent)
    {
        int top = S(4);
        foreach (var block in text.Trim().ReplaceLineEndings("\n").Split('\n').Chunk(LinesPerBlock))
        {
            var part = string.Join("\n", block);
            var urls = UrlPattern().Matches(part);
            if (urls.Count == 0) AddText(part.Length == 0 ? " " : part, Regular, Theme.Text, indent, top);
            else
            {
                var label = new LinkLabel
                {
                    AutoSize = true, Text = part, ForeColor = Theme.Text, UseMnemonic = false, TabStop = false,
                    Margin = new Padding(indent, top, 0, 0),
                }.WithFont(Regular);
                Theme.ApplyTo(label);
                label.Links.Clear();
                foreach (Match m in urls)
                {
                    var url = m.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '\'');
                    label.Links.Add(m.Index, url.Length, url);
                }
                label.LinkClicked += (_, e) => OpenUrl(e.Link?.LinkData as string);
                AddRow(label);
            }
            top = 0;
        }
    }

    private void AddRow(Control c)
    {
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.Controls.Add(c, 0, _root.RowStyles.Count - 1);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _cts.Dispose();
        base.Dispose(disposing);
    }
}
