using System.Security.Cryptography;
using System.Text;

namespace DeskInfo;

/// <summary>
/// The Asana section below ChatGPT: the user's incomplete My Tasks. Clicking one opens <see cref="AsanaTaskForm"/>.
/// The personal access token is the one entered in the app (stored DPAPI-encrypted for this Windows user),
/// else the ASANA_ACCESS_TOKEN environment variable.
/// </summary>
public sealed partial class MainForm
{
    private readonly AsanaPanel _asana = new();
    private readonly Dictionary<string, AsanaTaskForm> _asanaWindows = [];
    private AsanaClient? _asanaClient; // null: no token
    private IReadOnlyList<AsanaTask> _asanaTasks = [];
    private DateTime? _asanaFetchedAt;
    private string? _asanaError;
    private bool _asanaFetching;
    private long _asanaNextFetch;

    private Control CreateAsanaSection()
    {
        _asana.Collapsed = _settings.CollapsedPanels.Contains(_asana.Name, StringComparer.OrdinalIgnoreCase);
        _asana.CollapsedChanged += (_, _) => OnPanelCollapsedChanged(_asana.Name, _asana.Collapsed);
        _asana.ConnectClicked += (_, _) => ConfigureAsana();
        _asana.TaskClicked += OpenAsanaTask;
        SetUpWebGlyph(_asana.Web, "Asana 웹 페이지 열기", () => "https://app.asana.com/");
        if (!_offline) _asanaClient = ReadAsanaToken() is { } token ? new AsanaClient(token) : null;
        return _asana;
    }

    private string? ReadAsanaToken()
    {
        if (_settings.AsanaTokenProtected is { Length: > 0 } saved)
        {
            try
            {
                return Encoding.UTF8.GetString(
                    ProtectedData.Unprotect(Convert.FromBase64String(saved), null, DataProtectionScope.CurrentUser));
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                _asanaError = "저장된 Asana 토큰을 읽을 수 없습니다. 다시 연결해 주세요.";
                return null;
            }
        }
        var env = Environment.GetEnvironmentVariable("ASANA_ACCESS_TOKEN")?.Trim();
        return string.IsNullOrEmpty(env) ? null : env;
    }

    private void ConfigureAsana()
    {
        if (_offline) return;
        using var dialog = new AsanaTokenForm(!string.IsNullOrEmpty(_settings.AsanaTokenProtected), Font, _dpi);
        if (dialog.ShowBeside(this) != DialogResult.OK) return;

        _settings.AsanaTokenProtected = dialog.Token is null ? null : Convert.ToBase64String(
            ProtectedData.Protect(Encoding.UTF8.GetBytes(dialog.Token), null, DataProtectionScope.CurrentUser));
        _settings.Save();

        foreach (var window in _asanaWindows.Values.ToArray()) window.Close();
        _asanaClient?.Dispose();
        _asanaTasks = [];
        _asanaFetchedAt = null;
        _asanaError = null;
        _asanaClient = ReadAsanaToken() is { } token ? new AsanaClient(token) : null;
        _asanaFetching = false; // the result of a request still running on the old client is ignored
        _asanaNextFetch = 0;
        _ = RefreshAsanaAsync();
        UpdateView();
    }

    private void OnAsanaTick()
    {
        if (Environment.TickCount64 >= _asanaNextFetch) _ = RefreshAsanaAsync();
    }

    /// <summary>Nothing is fetched while the section is collapsed; after expanding, the next tick catches up.</summary>
    private async Task RefreshAsanaAsync()
    {
        if (_offline || _asanaFetching || _asana.Collapsed || _asanaClient is not { } client) return;
        _asanaFetching = true;
        int delay = Math.Max(30, _settings.IntervalSeconds);
        IReadOnlyList<AsanaTask>? tasks = null;
        string? error = null;
        try
        {
            tasks = await client.GetMyTasksAsync(_cts.Token);
        }
        catch (UsageException ex)
        {
            error = ex.Message;
            delay = ex.RetryAfterSeconds ?? delay;
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // The window is closing or the token was changed; both are checked below.
        }
        if (IsDisposed || _cts.IsCancellationRequested || !ReferenceEquals(client, _asanaClient)) return;

        _asanaFetching = false;
        _asanaNextFetch = Environment.TickCount64 + delay * 1000L;
        _asanaError = error;
        if (tasks is not null)
        {
            _asanaTasks = tasks;
            _asanaFetchedAt = DateTime.Now;
        }
        UpdateView();
    }

    private void UpdateAsanaView()
    {
        bool connected = _offline || _asanaClient is not null;
        string status =
            _asanaError is not null ? "⚠ " + _asanaError
            : !connected ? "내 작업을 보려면 Asana에 연결하세요."
            : _asanaFetchedAt is not { } at ? "불러오는 중…"
            : (_asanaTasks.Count == 0 ? "남은 작업이 없습니다" : $"내 작업 {_asanaTasks.Count}개") +
              $" · 업데이트 {at:HH:mm:ss}" + (_offline ? " · 샘플 데이터" : "");
        _asana.UpdateView(_asanaTasks, status, _asanaError is not null, needsConnection: !connected || _asanaError is not null);
    }

    private void OpenAsanaTask(AsanaTask task)
    {
        if (_asanaWindows.TryGetValue(task.Gid, out var open))
        {
            if (open.WindowState == FormWindowState.Minimized) open.WindowState = FormWindowState.Normal;
            open.Activate();
            _ = open.ReloadAsync();
            return;
        }
        var client = _asanaClient;
        if (client is null && !_offline) return;
        var window = new AsanaTaskForm(task,
            ct => client is null ? Task.FromResult(SampleAsanaDetail(task)) : client.GetTaskAsync(task.Gid, ct), Font, _dpi);
        window.FormClosed += (_, _) => _asanaWindows.Remove(task.Gid);
        _asanaWindows.Add(task.Gid, window);
        window.ShowBeside(Bounds);
    }

    /// <summary>For the DPI self-test: shows sample tasks, or an error, in the Asana section.</summary>
    internal void ShowAsanaSample(int count, string? error)
    {
        ShowAsanaSample(count);
        _asanaError = error;
        UpdateView();
    }

    private void ShowAsanaSample(int count = 10)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        _asanaTasks = Enumerable.Range(1, count).Select(i => new AsanaTask($"{i}",
            i == 2 ? "아주 긴 제목의 작업: 여러 모니터에서 창 위치와 배율을 확인하고 결과를 정리하기" : $"샘플 작업 {i} R&D",
            i % 4 == 0 ? null : today.AddDays(i - 2), null, "샘플 프로젝트", "샘플 워크스페이스")).ToList();
        _asanaFetchedAt = DateTime.Now;
    }

    private static AsanaTaskDetail SampleAsanaDetail(AsanaTask task) => new(task.Name, null,
        [("상태", "진행 중"), ("담당자", "홍길동"), ("마감일", "2026-12-20"), ("프로젝트", "샘플 프로젝트 › 할 일")],
        "첫 번째 줄입니다.\n\n참고: https://example.com/docs?a=1&b=2.\n" +
        string.Join(" ", Enumerable.Repeat("긴 설명이 창 너비에 맞춰 줄바꿈됩니다.", 12)),
        [new("조사", true), new("구현", false)],
        [new("화면.png", "https://example.com/a.png")],
        [
            new("김철수", DateTimeOffset.Now.AddDays(-1), "확인했습니다.\nhttps://example.com 도 봐 주세요."),
            new("홍길동", DateTimeOffset.Now, "네, 반영하겠습니다."),
        ]);
}
