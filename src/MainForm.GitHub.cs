using System.Text.Json;
using System.Text.RegularExpressions;

namespace DeskInfo;

public sealed partial class MainForm
{
    private readonly FlowLayoutPanel _gitHub = new()
    {
        Name = "github", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.TopDown, WrapContents = false,
    };
    private readonly Dictionary<string, GitHubRow> _gitHubRows = new(StringComparer.OrdinalIgnoreCase);
    private readonly Label _gitHubTitle = new() { AutoSize = true, Text = "GitHub" };
    private readonly Button _addGitHubUser = new() { Text = "+", AccessibleName = "GitHub 사용자 추가" };
    private readonly TableLayoutPanel _gitHubEditor = new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 3, Visible = false,
    };
    private readonly TextBox _gitHubLogin = new()
    {
        Name = "githubLogin", MaxLength = 39, AccessibleName = "GitHub 사용자 이름",
    };
    private readonly Button _confirmGitHubUser = new() { Text = "추가", AutoSize = true, Enabled = false };
    private readonly Button _cancelGitHubUser = new() { Text = "취소", AutoSize = true };
    private readonly Label _gitHubLoginMessage = new() { AutoSize = true };

    private Control CreateGitHubSection()
    {
        _addGitHubUser.Click += (_, _) =>
        {
            _gitHubEditor.Show();
            FitToContent();
            _gitHubLogin.Focus();
        };
        _gitHub.Controls.Add(CreateGitHubLine(_gitHubTitle, _addGitHubUser));
        CreateGitHubEditor();
        foreach (var login in _settings.GitHubUsers ?? [])
            if (IsGitHubLogin(login) && !_gitHubRows.ContainsKey(login))
                CreateGitHubRow(login);
        return _gitHub;
    }

    private static TableLayoutPanel CreateGitHubLine(Control left, Control right)
    {
        var line = new TableLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, RowCount = 1,
        };
        left.Anchor = right.Anchor = AnchorStyles.Left;
        line.Controls.Add(left, 0, 0);
        line.Controls.Add(right, 1, 0);
        return line;
    }

    private static bool IsGitHubLogin(string? login) =>
        login is not null && Regex.IsMatch(login, @"\A[a-zA-Z0-9]+(?:-[a-zA-Z0-9]+)*\z") && login.Length <= 39;

    private GitHubRow CreateGitHubRow(string login)
    {
        _settings.GitHubRepositories.TryGetValue(login, out var saved);
        var repositories = saved?.Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? [];
        var label = new Label { AutoSize = true, Text = $"{login}: Action Runs ({(repositories.Length == 0 ? "0" : "…")})" };
        var remove = new Button { Text = "-", AccessibleName = $"{login} 삭제" };
        var edit = new Button { Text = "[repo]", AutoSize = true, AccessibleName = $"{login} 저장소 선택" };
        var line = CreateGitHubLine(remove, label);
        line.ColumnCount = 3;
        edit.Anchor = AnchorStyles.Left;
        line.Controls.Add(edit, 2, 0);
        var row = new GitHubRow(login, line, label, remove, edit) { Repositories = repositories };
        edit.Click += (_, _) => EditGitHubRepositories(row);
        remove.Click += (_, _) =>
        {
            _gitHubRows.Remove(login);
            _settings.GitHubRepositories.Remove(login);
            row.Editor?.Close();
            line.Dispose();
            row.Request?.Cancel();
            SaveGitHubUsers();
            FitToContent();
        };
        _gitHubRows.Add(login, row);
        _gitHub.Controls.Add(line);
        return row;
    }

    private void EditGitHubRepositories(GitHubRow row)
    {
        if (row.Editor is not null)
        {
            row.Editor.Activate();
            return;
        }

        var editor = new GitHubRepositoryForm(row.Login, row.Repositories, selected =>
        {
            if (row.Repositories.SequenceEqual(selected, StringComparer.OrdinalIgnoreCase)) return;
            row.Repositories = selected;
            _settings.GitHubRepositories[row.Login] = selected;
            row.LastCount = null;
            row.Label.Text = $"{row.Login}: Action Runs ({(selected.Length == 0 ? "0" : "…")})";
            SaveGitHubUsers();
            FitToContent();
            row.Request?.Cancel();
            _ = RefreshGitHubUserAsync(row);
        });
        row.Editor = editor;
        editor.FormClosed += (_, _) => row.Editor = null;
        editor.Show(this);
    }

    private void CreateGitHubEditor()
    {
        _gitHubLoginMessage.Text = _gitHubLogin.AccessibleName;
        _gitHubEditor.Controls.Add(_gitHubLoginMessage, 0, 0);
        _gitHubEditor.SetColumnSpan(_gitHubLoginMessage, 3);
        _gitHubEditor.Controls.Add(_gitHubLogin, 0, 1);
        _gitHubEditor.Controls.Add(_confirmGitHubUser, 1, 1);
        _gitHubEditor.Controls.Add(_cancelGitHubUser, 2, 1);
        _gitHub.Controls.Add(_gitHubEditor);

        _gitHubLogin.TextChanged += (_, _) =>
        {
            var login = _gitHubLogin.Text.Trim();
            bool duplicate = _gitHubRows.ContainsKey(login);
            _confirmGitHubUser.Enabled = IsGitHubLogin(login) && !duplicate;
            _gitHubLoginMessage.Text = duplicate ? "이미 등록된 사용자입니다." : _gitHubLogin.AccessibleName;
            FitToContent();
        };
        _gitHubLogin.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
                _confirmGitHubUser.PerformClick();
            else if (e.KeyCode == Keys.Escape)
                HideGitHubEditor();
            else
                return;
            e.SuppressKeyPress = true;
        };
        _confirmGitHubUser.Click += (_, _) => AddGitHubUser();
        _cancelGitHubUser.Click += (_, _) => HideGitHubEditor();
    }

    private void AddGitHubUser()
    {
        var login = _gitHubLogin.Text.Trim();
        if (!IsGitHubLogin(login) || _gitHubRows.ContainsKey(login)) return;
        var row = CreateGitHubRow(login);
        ApplyGitHubScale(_fonts!);
        SaveGitHubUsers();
        HideGitHubEditor();
        _ = RefreshGitHubUserAsync(row);
    }

    private void HideGitHubEditor()
    {
        _gitHubEditor.Hide();
        _gitHubLogin.Clear();
        FitToContent();
        _addGitHubUser.Focus();
    }

    private void SaveGitHubUsers()
    {
        _settings.GitHubUsers = [.. _gitHubRows.Keys];
        if (!_offline) SaveSettings();
    }

    private void ApplyGitHubScale(PanelFonts fonts)
    {
        _gitHub.Margin = new Padding(0, S(20), 0, 0);
        _gitHubTitle.Font = fonts.Header;
        _gitHubTitle.Margin = new Padding(0, 0, S(5), 0);
        _gitHubTitle.Parent!.Margin = Padding.Empty;
        ScaleButton(_addGitHubUser);
        _gitHubEditor.Margin = new Padding(0, S(4), 0, S(3));
        _gitHubLogin.Width = S(135);
        foreach (Control control in _gitHubEditor.Controls)
        {
            control.Font = fonts.Small;
            control.Anchor = AnchorStyles.Left;
            control.Margin = new Padding(0, 0, S(4), S(2));
        }
        foreach (var row in _gitHubRows.Values)
        {
            row.Label.Font = fonts.Small;
            row.Label.Margin = new Padding(S(5), 0, 0, 0);
            row.Line.Margin = new Padding(0, S(3), 0, 0);
            ScaleButton(row.Remove);
            row.Edit.Font = fonts.Small;
            row.Edit.Margin = new Padding(S(5), 0, 0, 0);
            row.Edit.Padding = new Padding(S(2), 0, S(2), 0);
        }

        void ScaleButton(Button button)
        {
            button.Font = fonts.Small;
            button.Margin = Padding.Empty;
            button.Size = new Size(S(24), Math.Max(S(22), fonts.Small.Height + S(5)));
        }
    }

    private async Task RefreshGitHubUserAsync(GitHubRow row)
    {
        if (_offline || row.Request is not null || row.Repositories.Length == 0) return;
        var repositories = row.Repositories;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        row.Request = request;
        int retrySeconds = Math.Max(1, _settings.GitHubIntervalSeconds);
        try
        {
            var count = await GitHubActionsSource.CountInProgressAsync(row.Login, repositories, request.Token);
            if (!row.Label.IsDisposed && !request.IsCancellationRequested)
            {
                row.LastCount = count;
                row.Label.Text = $"{row.Login}: Action Runs ({count})";
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (UsageException ex)
        {
            retrySeconds = Math.Max(retrySeconds, ex.RetryAfterSeconds ?? 0);
            if (!row.Label.IsDisposed && !request.IsCancellationRequested)
            {
                var status = row.LastCount is int count ? $"{count}, {ex.Message}" : ex.Message;
                row.Label.Text = $"{row.Login}: Action Runs ({status})";
            }
        }
        catch (HttpRequestException ex) when (ex.StatusCode is { } statusCode)
        {
            if (!row.Label.IsDisposed && !request.IsCancellationRequested)
                row.Label.Text = $"{row.Login}: Action Runs (HTTP {(int)statusCode})";
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or
                                        IOException or JsonException or FormatException)
        {
            if (!row.Label.IsDisposed && !request.IsCancellationRequested)
                row.Label.Text = $"{row.Login}: Action Runs (조회 실패)";
        }
        finally
        {
            row.NextFetch = DateTime.Now.AddSeconds(retrySeconds);
            row.Request = null;
            if (!row.Line.IsDisposed && !_cts.IsCancellationRequested)
            {
                FitToContent();
                if (!ReferenceEquals(row.Repositories, repositories)) _ = RefreshGitHubUserAsync(row);
            }
        }
    }

    private sealed record GitHubRow(string Login, TableLayoutPanel Line, Label Label, Button Remove, Button Edit)
    {
        public DateTime NextFetch { get; set; }
        public string[] Repositories { get; set; } = [];
        public CancellationTokenSource? Request { get; set; }
        public GitHubRepositoryForm? Editor { get; set; }
        public int? LastCount { get; set; }
    }
}
