namespace DeskInfo;

/// <summary>Asks for the Asana personal access token and checks it with Asana before accepting it.</summary>
internal sealed class AsanaTokenForm : AsanaFormBase
{
    private const string TokenPage = "https://app.asana.com/0/my-apps";

    private readonly CancellationTokenSource _cts = new();
    private readonly TableLayoutPanel _root = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1 };
    private readonly Label _help = new()
    {
        AutoSize = true,
        Text = "Asana에서 개인 액세스 토큰(Personal access token)을 만들어 아래에 붙여 넣으세요. " +
               "토큰은 이 Windows 계정에서만 풀 수 있게 암호화해 저장합니다.",
    };
    private readonly LinkLabel _page = new() { AutoSize = true, Text = "토큰 만드는 페이지 열기" };
    private readonly TextBox _input = new() { UseSystemPasswordChar = true, AccessibleName = "개인 액세스 토큰" };
    private readonly Label _message = new() { AutoSize = true, Text = " " };
    private readonly FlowLayoutPanel _buttons = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
    private readonly Button _ok = new() { Text = "연결", AutoSize = true };
    private readonly Button _disconnect = new() { Text = "연결 해제", AutoSize = true };
    private readonly Button _cancel = new() { Text = "취소", AutoSize = true, DialogResult = DialogResult.Cancel };

    /// <summary>After DialogResult.OK: the accepted token, or null when the saved one is to be removed.</summary>
    public string? Token { get; private set; }

    public AsanaTokenForm(bool hasSavedToken, Font baseFont, int baseDpi) : base(baseFont, baseDpi)
    {
        Text = "Asana 연결 설정";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        _disconnect.Visible = hasSavedToken;
        _buttons.Controls.AddRange([_ok, _disconnect, _cancel]);
        Control[] rows = [_help, _page, _input, _message, _buttons];
        for (int i = 0; i < rows.Length; i++)
        {
            _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _root.Controls.Add(rows[i], 0, i);
        }
        Controls.Add(_root);
        AcceptButton = _ok;
        CancelButton = _cancel;
        _page.LinkClicked += (_, _) => OpenUrl(TokenPage);
        _ok.Click += async (_, _) => await AcceptTokenAsync();
        _disconnect.Click += (_, _) => DialogResult = DialogResult.OK; // Token stays null
        Shown += (_, _) => _input.Focus();
    }

    public DialogResult ShowBeside(Form main)
    {
        TopMost = main.TopMost;
        PrepareBeside(main.Bounds, null);
        return ShowDialog(main);
    }

    private async Task AcceptTokenAsync()
    {
        var token = _input.Text.Trim();
        // The token goes into an HTTP header: printable ASCII only. Anything else is a paste mistake.
        if (token.Length == 0 || token.Any(c => c is <= ' ' or > '~'))
        {
            ShowMessage("토큰을 정확히 붙여 넣어 주세요.", Theme.Error);
            return;
        }
        _ok.Enabled = _disconnect.Enabled = _input.Enabled = false;
        ShowMessage("확인하는 중…", Theme.MutedText);
        try
        {
            using var client = new AsanaClient(token);
            await client.VerifyAsync(_cts.Token);
            if (IsDisposed || _cts.IsCancellationRequested) return;
            Token = token;
            DialogResult = DialogResult.OK;
        }
        catch (UsageException ex)
        {
            if (IsDisposed || _cts.IsCancellationRequested) return;
            _ok.Enabled = _disconnect.Enabled = _input.Enabled = true;
            ShowMessage(ex.Message, Theme.Error);
        }
        catch (OperationCanceledException)
        {
            // The dialog was closed.
        }
    }

    private void ShowMessage(string text, Color color)
    {
        _message.ForeColor = color;
        _message.Text = text;
        ClientSize = _root.GetPreferredSize(Size.Empty);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!e.Cancel) _cts.Cancel();
    }

    protected override void ApplyScale()
    {
        SuspendLayout();
        _root.SuspendLayout();
        Theme.ApplyTo(_page);
        Theme.ApplyTo(_input);
        foreach (var b in new[] { _ok, _disconnect, _cancel }) Theme.ApplyTo(b);
        int width = S(380);
        _root.Padding = new Padding(S(14));
        _root.Margin = Padding.Empty;
        foreach (Control c in new Control[] { _help, _page, _input, _message, _ok, _disconnect, _cancel }) c.SetFont(Regular);
        _help.MaximumSize = _message.MaximumSize = new Size(width, 0);
        _help.Margin = Padding.Empty;
        _page.Margin = new Padding(0, S(8), 0, 0);
        _input.Width = width;
        _input.Margin = new Padding(0, S(10), 0, 0);
        _message.Margin = new Padding(0, S(6), 0, 0);
        _buttons.Margin = new Padding(0, S(8), 0, 0);
        foreach (var b in new[] { _ok, _disconnect, _cancel })
        {
            b.Margin = new Padding(0, 0, S(8), 0);
            b.Padding = new Padding(S(8), S(2), S(8), S(2));
            b.MinimumSize = new Size(S(80), 0);
        }
        _root.ResumeLayout(true);
        ResumeLayout(true);
        ClientSize = _root.GetPreferredSize(Size.Empty);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _cts.Dispose();
        base.Dispose(disposing);
    }
}
