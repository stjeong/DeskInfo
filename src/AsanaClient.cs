using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace DeskInfo;

/// <summary>One incomplete task from "내 작업" (My Tasks).</summary>
internal sealed record AsanaTask(string Gid, string Name, DateOnly? Due, string? Url, string Projects, string Workspace);

internal sealed record AsanaComment(string Author, DateTimeOffset? At, string Text);
internal sealed record AsanaSubtask(string Name, bool Completed);
internal sealed record AsanaAttachment(string Name, string? Url);

/// <param name="Fields">Label/value pairs shown under the title (assignee, due date, projects, custom fields, …).</param>
internal sealed record AsanaTaskDetail(string Name, string? Url, IReadOnlyList<(string Label, string Value)> Fields, string Notes,
    IReadOnlyList<AsanaSubtask> Subtasks, IReadOnlyList<AsanaAttachment> Attachments, IReadOnlyList<AsanaComment> Comments);

/// <summary>
/// Read-only client for the Asana REST API, authorized with a personal access token.
/// Every failure except cancellation by the caller is reported as a <see cref="UsageException"/>.
/// </summary>
internal sealed class AsanaClient(string token) : IDisposable
{
    private const int MaxPages = 20; // of 100 items each

    private readonly HttpClient _http = new()
    {
        BaseAddress = new Uri("https://app.asana.com/api/1.0/"),
        Timeout = TimeSpan.FromSeconds(20),
    };
    private List<(string ListGid, string Workspace)>? _lists; // read once per client

    /// <summary>Checks the token; throws when Asana does not accept it.</summary>
    public async Task VerifyAsync(CancellationToken ct)
    {
        using var me = await GetAsync("users/me?opt_fields=gid", ct).ConfigureAwait(false);
    }

    /// <summary>The incomplete tasks of My Tasks in every workspace, in the order Asana returns them.</summary>
    public async Task<IReadOnlyList<AsanaTask>> GetMyTasksAsync(CancellationToken ct)
    {
        _lists ??= await GetTaskListsAsync(ct).ConfigureAwait(false);
        var tasks = new List<AsanaTask>();
        foreach (var (listGid, workspace) in _lists)
        {
            var items = await GetAllAsync(
                $"user_task_lists/{Uri.EscapeDataString(listGid)}/tasks?completed_since=now" +
                "&opt_fields=name,due_on,due_at,permalink_url,projects.name", ct).ConfigureAwait(false);
            foreach (var t in items)
            {
                if (Str(t, "gid") is not { Length: > 0 } gid) continue;
                tasks.Add(new AsanaTask(gid, NameOf(t), DueDate(t), Str(t, "permalink_url"), JoinNames(t, "projects"), workspace));
            }
        }
        return tasks;
    }

    public async Task<AsanaTaskDetail> GetTaskAsync(string gid, CancellationToken ct)
    {
        var id = Uri.EscapeDataString(gid);
        var taskRequest = GetAsync($"tasks/{id}?opt_fields=name,notes,completed,completed_at,start_on,due_on,due_at," +
            "created_at,modified_at,permalink_url,assignee.name,parent.name,memberships.project.name,memberships.section.name," +
            "tags.name,custom_fields.name,custom_fields.display_value", ct);
        var storiesRequest = GetAllAsync($"tasks/{id}/stories?opt_fields=type,text,created_at,created_by.name", ct);
        var subtasksRequest = GetAllAsync($"tasks/{id}/subtasks?opt_fields=name,completed", ct);
        var attachmentsRequest = GetAllAsync($"attachments?parent={id}&opt_fields=name,permanent_url", ct);
        await Task.WhenAll(taskRequest, storiesRequest, subtasksRequest, attachmentsRequest).ConfigureAwait(false);

        using var doc = await taskRequest.ConfigureAwait(false);
        if (!doc.RootElement.TryGetProperty("data", out var t)) throw new UsageException("Asana 응답을 해석할 수 없습니다.");

        var fields = new List<(string, string)>();
        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) fields.Add((label, value));
        }
        Add("상태", IsCompleted(t) ? $"완료 {Format(Time(t, "completed_at"))}".TrimEnd() : "진행 중");
        Add("담당자", NestedName(t, "assignee"));
        Add("시작일", Str(t, "start_on"));
        Add("마감일", Time(t, "due_at") is { } due ? Format(due) : Str(t, "due_on"));
        Add("상위 작업", NestedName(t, "parent"));
        Add("프로젝트", string.Join(", ", Items(t, "memberships")
            .Select(m => (Project: NestedName(m, "project"), Section: NestedName(m, "section")))
            .Where(m => !string.IsNullOrEmpty(m.Project))
            .Select(m => string.IsNullOrEmpty(m.Section) ? m.Project : $"{m.Project} › {m.Section}")));
        Add("태그", JoinNames(t, "tags"));
        foreach (var f in Items(t, "custom_fields")) Add(Str(f, "name") ?? "필드", Str(f, "display_value"));
        Add("만든 날짜", Format(Time(t, "created_at")));
        Add("수정한 날짜", Format(Time(t, "modified_at")));

        return new AsanaTaskDetail(NameOf(t), Str(t, "permalink_url"), fields, Str(t, "notes") ?? "",
            (await subtasksRequest.ConfigureAwait(false)).Select(s => new AsanaSubtask(NameOf(s), IsCompleted(s))).ToList(),
            (await attachmentsRequest.ConfigureAwait(false)).Select(a => new AsanaAttachment(NameOf(a), Str(a, "permanent_url"))).ToList(),
            (await storiesRequest.ConfigureAwait(false))
                .Where(s => Str(s, "type") == "comment")
                .Select(s => new AsanaComment(NestedName(s, "created_by") ?? "알 수 없음", Time(s, "created_at"), Str(s, "text") ?? ""))
                .ToList());
    }

    public static string Format(DateTimeOffset? time) =>
        time?.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "";

    private async Task<List<(string, string)>> GetTaskListsAsync(CancellationToken ct)
    {
        using var me = await GetAsync("users/me?opt_fields=workspaces.name", ct).ConfigureAwait(false);
        var lists = new List<(string, string)>();
        if (!me.RootElement.TryGetProperty("data", out var user)) return lists;
        foreach (var w in Items(user, "workspaces"))
        {
            if (Str(w, "gid") is not { Length: > 0 } gid) continue;
            using var list = await GetAsync($"users/me/user_task_list?workspace={Uri.EscapeDataString(gid)}&opt_fields=gid", ct)
                .ConfigureAwait(false);
            if (list.RootElement.TryGetProperty("data", out var data) && Str(data, "gid") is { Length: > 0 } listGid)
                lists.Add((listGid, Str(w, "name") ?? ""));
        }
        return lists;
    }

    /// <summary>Reads every page of a collection. The path must already have a query string.</summary>
    private async Task<List<JsonElement>> GetAllAsync(string path, CancellationToken ct)
    {
        var items = new List<JsonElement>();
        string? offset = null;
        for (int page = 0; page < MaxPages; page++)
        {
            using var doc = await GetAsync($"{path}&limit=100" + (offset is null ? "" : $"&offset={Uri.EscapeDataString(offset)}"), ct)
                .ConfigureAwait(false);
            items.AddRange(Items(doc.RootElement, "data").Select(e => e.Clone()));
            offset = doc.RootElement.TryGetProperty("next_page", out var next) ? Str(next, "offset") : null;
            if (offset is null) break;
        }
        return items;
    }

    private async Task<JsonDocument> GetAsync(string path, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.UserAgent.ParseAdd("DeskInfo");
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            switch (response.StatusCode)
            {
                case HttpStatusCode.Unauthorized:
                    throw new UsageException("Asana 토큰이 올바르지 않거나 만료되었습니다.");
                case HttpStatusCode.Forbidden:
                    throw new UsageException("Asana에서 이 정보를 볼 권한이 없습니다.");
                case HttpStatusCode.NotFound:
                    throw new UsageException("Asana에서 찾을 수 없습니다. 삭제되었을 수 있습니다.");
                case HttpStatusCode.TooManyRequests:
                    var retry = (int?)response.Headers.RetryAfter?.Delta?.TotalSeconds;
                    throw new UsageException("Asana 요청이 너무 잦습니다(429). 잠시 후 다시 시도합니다.", Math.Max(retry ?? 60, 30));
            }
            if (!response.IsSuccessStatusCode) throw new UsageException($"Asana 서버 오류: HTTP {(int)response.StatusCode}");
            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            return await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new UsageException("Asana 요청 시간이 초과되었습니다.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw new UsageException("Asana에 연결할 수 없습니다.");
        }
        catch (JsonException)
        {
            throw new UsageException("Asana 응답을 해석할 수 없습니다.");
        }
    }

    private static string NameOf(JsonElement e) => Str(e, "name") is { } n && !string.IsNullOrWhiteSpace(n) ? n.Trim() : "(제목 없음)";

    private static string JoinNames(JsonElement e, string name) =>
        string.Join(", ", Items(e, name).Select(i => Str(i, "name")).Where(n => !string.IsNullOrEmpty(n)));

    private static string? NestedName(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? Str(v, "name") : null;

    private static bool IsCompleted(JsonElement e) => e.TryGetProperty("completed", out var v) && v.ValueKind == JsonValueKind.True;

    private static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object) : [];

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;

    private static DateTimeOffset? Time(JsonElement e, string name) =>
        DateTimeOffset.TryParse(Str(e, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : null;

    private static DateOnly? DueDate(JsonElement e) =>
        Time(e, "due_at") is { } at ? DateOnly.FromDateTime(at.LocalDateTime)
        : DateOnly.TryParseExact(Str(e, "due_on"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    public void Dispose() => _http.Dispose();
}
