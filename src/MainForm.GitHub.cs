using System.Text.Json;

namespace DeskInfo;

public sealed partial class MainForm
{
    private const long GitHubCheckDuration = 60_000;
    private const long GitHubResultDuration = 5_000;
    private const int GitHubPollSeconds = 10;
    private const string GitHubWebPage = "https://github.com/";

    private readonly TableLayoutPanel _gitHub = new()
    {
        Name = "github", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        ColumnCount = 3, RowCount = 1,
    };
    private readonly GlobeGlyph _gitHubWeb = new() { Name = "gitHubWeb", Anchor = AnchorStyles.Top | AnchorStyles.Left };
    private readonly Label _gitHubTitle = new()
    {
        AutoSize = true, Text = "GitHub", Anchor = AnchorStyles.Top | AnchorStyles.Left,
    };
    private readonly FlowLayoutPanel _gitHubStatuses = new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.TopDown, WrapContents = false, Visible = false,
    };
    private readonly Dictionary<string, GitHubRow> _gitHubRows = new(StringComparer.OrdinalIgnoreCase);

    private Control CreateGitHubSection()
    {
        SetUpWebGlyph(_gitHubWeb, "GitHub 웹 페이지 열기", () => GitHubWebPage);
        _gitHub.Controls.Add(_gitHubWeb, 0, 0);
        _gitHub.Controls.Add(_gitHubTitle, 1, 0);
        _gitHub.Controls.Add(_gitHubStatuses, 2, 0);
        return _gitHub;
    }

    internal void AddGitHubRepository(string fullName)
    {
        if (_offline || _cts.IsCancellationRequested) return;
        if (_gitHubRows.TryGetValue(fullName, out var previous))
        {
            if (previous.State is GitHubState.Checking or GitHubState.Running) return;
            RemoveGitHubRow(previous);
        }

        var label = new Label { AutoSize = true, Text = $"\"{fullName}\" checking..." };
        var row = new GitHubRow(fullName, label) { Deadline = Environment.TickCount64 + GitHubCheckDuration };
        _gitHubRows.Add(fullName, row);
        _gitHubStatuses.Controls.Add(label);
        _gitHubStatuses.Show();
        _gitHubTitle.Text = "GitHub:";
        ApplyGitHubScale(_fonts!);
        FitToContent();
        _ = RefreshGitHubRowAsync(row);
    }

    private void ApplyGitHubScale(PanelFonts fonts)
    {
        _gitHub.Margin = new Padding(0, S(20), 0, 0);
        // Use the same font for the title and status to align their first line.
        _gitHubTitle.SetFont(fonts.Header);
        _gitHubTitle.Margin = new Padding(0, 0, S(5), 0);
        ScaleWebGlyph(_gitHubWeb, fonts);
        // Centred on the first line; with several repositories the row is taller than the title.
        _gitHubWeb.Margin = _gitHubWeb.Margin with { Top = Math.Max(0, (_gitHubTitle.PreferredHeight - _gitHubWeb.Height) / 2) };
        _gitHubStatuses.Margin = Padding.Empty;
        foreach (var row in _gitHubRows.Values)
        {
            row.Label.SetFont(fonts.Header);
            row.Label.Margin = new Padding(0, 0, 0, S(2));
        }
    }

    private void UpdateGitHubRows(long now)
    {
        foreach (var row in _gitHubRows.Values.ToArray())
        {
            if (row.State == GitHubState.Result)
            {
                if (now >= row.Deadline) RemoveGitHubRow(row);
                continue;
            }
            if (row.State == GitHubState.Checking && now >= row.Deadline)
            {
                ShowGitHubResult(row, row.HasResponse ? "No running action." : "Action status unavailable.", now);
                row.Request?.Cancel();
                continue;
            }
            if (row.Request is null && now >= row.NextFetch)
                _ = RefreshGitHubRowAsync(row);
        }
    }

    private void RemoveGitHubRow(GitHubRow row)
    {
        _gitHubRows.Remove(row.Name);
        row.Label.Dispose();
        if (_gitHubRows.Count == 0)
        {
            _gitHubStatuses.Hide();
            _gitHubTitle.Text = "GitHub";
        }
        FitToContent();
    }

    private void ShowGitHubResult(GitHubRow row, string message, long now)
    {
        row.State = GitHubState.Result;
        row.Deadline = now + GitHubResultDuration;
        row.Label.Text = $"\"{row.Name}\" {message}";
        FitToContent();
    }

    private async Task RefreshGitHubRowAsync(GitHubRow row)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        row.Request = request;
        if (row.State == GitHubState.Checking)
            request.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(0, row.Deadline - Environment.TickCount64)));
        int delaySeconds = GitHubPollSeconds;
        try
        {
            var count = await GitHubActionsSource.CountRepositoryRunsAsync(row.Name, request.Token);
            if (request.IsCancellationRequested ||
                (row.State == GitHubState.Checking && Environment.TickCount64 >= row.Deadline)) return;
            row.HasResponse = true;
            if (row.State == GitHubState.Checking && count > 0)
            {
                row.State = GitHubState.Running;
                row.Label.Text = $"\"{row.Name}\" action running... ⌛";
                FitToContent();
            }
            else if (row.State == GitHubState.Running && count == 0)
            {
                ShowGitHubResult(row, "action completed.", Environment.TickCount64);
                _tray?.ShowBalloonTip(5000, "GitHub Actions", $"{row.Name}의 워크플로 실행이 끝났습니다.", ToolTipIcon.Info);
            }
        }
        catch (UsageException ex)
        {
            delaySeconds = Math.Max(delaySeconds, ex.RetryAfterSeconds ?? 0);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or
                                        IOException or JsonException or FormatException)
        {
            // Retry within the current monitoring window. A failed query is not a zero count.
        }
        finally
        {
            row.Request = null;
            row.NextFetch = Environment.TickCount64 + delaySeconds * 1000L;
        }
    }

    private enum GitHubState { Checking, Running, Result }

    private sealed record GitHubRow(string Name, Label Label)
    {
        public GitHubState State { get; set; }
        public CancellationTokenSource? Request { get; set; }
        public bool HasResponse { get; set; }
        public long Deadline { get; set; }
        public long NextFetch { get; set; }
    }
}
