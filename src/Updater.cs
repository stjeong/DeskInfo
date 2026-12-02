using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace DeskInfo;

/// <summary>
/// Updates DeskInfo from the latest GitHub Release (assets built by .github/workflows/release.yml).
/// - Installed from the .msix: downloads the new .msix and opens it, so Windows App Installer does the update.
/// - Run from the .zip: downloads the new .zip and swaps the files next to the running exe. A running exe can be
///   renamed but not overwritten, so each old file is renamed to *.old first; the new exe is started and this one
///   exits. <see cref="CleanupOldFiles"/> deletes those *.old files on the next start (only the ones listed in
///   <see cref="CleanupList"/>, never other files that happen to end in .old).
/// </summary>
internal static class Updater
{
    public const string Repo = "stjeong/DeskInfo";
    public static string ReleasesPage => $"https://github.com/{Repo}/releases/latest";
    private const string OldSuffix = ".old";
    private static string UpdateTemp => Path.Combine(Path.GetTempPath(), "DeskInfo-update");
    private static string CleanupList => Path.Combine(UpdateTemp, "cleanup.txt");

    public sealed record Release(Version Version, string Tag, string AssetName, string AssetUrl);

    /// <summary>The version this build reports (csproj &lt;Version&gt; or the release tag).</summary>
    public static Version CurrentVersion =>
        typeof(Updater).Assembly.GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(0, 0, 0);

    public static bool IsPackaged
    {
        get
        {
            int len = 0;
            return GetCurrentPackageFullName(ref len, null) != APPMODEL_ERROR_NO_PACKAGE;
        }
    }

    private static string ArchName => RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";

    private static HttpClient CreateClient(TimeSpan timeout)
    {
        var http = new HttpClient { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"DeskInfo/{CurrentVersion}");
        return http;
    }

    private static async Task<JsonDocument> GetLatestReleaseDocumentAsync(CancellationToken ct)
    {
        using var http = CreateClient(TimeSpan.FromSeconds(20));
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases/latest");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var resp = await http.SendAsync(req, ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new UsageException("아직 게시된 릴리스가 없습니다.");
        if (!resp.IsSuccessStatusCode)
            throw new UsageException($"GitHub 조회 실패: HTTP {(int)resp.StatusCode}");

        return JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
    }

    private static (Version Version, string Tag) ReadReleaseVersion(JsonElement root)
    {
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var version))
            throw new UsageException($"릴리스 태그에서 버전을 알 수 없습니다: {tag}");
        return (version, tag);
    }

    public static async Task<Version> GetLatestVersionAsync(CancellationToken ct)
    {
        using var doc = await GetLatestReleaseDocumentAsync(ct);
        return ReadReleaseVersion(doc.RootElement).Version;
    }

    /// <summary>Reads the latest release and picks the asset that fits how this copy was installed.</summary>
    public static async Task<Release> GetLatestAsync(CancellationToken ct)
    {
        using var doc = await GetLatestReleaseDocumentAsync(ct);
        var root = doc.RootElement;
        var (version, tag) = ReadReleaseVersion(root);
        var suffix = $"-{ArchName}{(IsPackaged ? ".msix" : ".zip")}";
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString() ?? "";
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return new Release(version, tag, name, asset.GetProperty("browser_download_url").GetString()!);
        }
        throw new UsageException($"릴리스 {tag}에 *{suffix} 파일이 없습니다.");
    }

    /// <summary>Downloads the asset into a new temp folder; reports progress 0–100.</summary>
    public static async Task<string> DownloadAsync(Release release, IProgress<int> progress, CancellationToken ct)
    {
        var dir = Directory.CreateDirectory(Path.Combine(UpdateTemp, release.Tag)).FullName;
        var file = Path.Combine(dir, release.AssetName);

        using var http = CreateClient(TimeSpan.FromMinutes(10));
        using var resp = await http.GetAsync(release.AssetUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength;

        await using (var src = await resp.Content.ReadAsStreamAsync(ct))
        await using (var dst = File.Create(file))
        {
            var buffer = new byte[81920];
            long done = 0;
            int read, last = -1;
            while ((read = await src.ReadAsync(buffer, ct)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;
                if (total is > 0)
                {
                    int pct = (int)(done * 100 / total.Value);
                    if (pct != last) progress.Report(last = pct);
                }
            }
        }
        return file;
    }

    /// <summary>Opens the downloaded .msix with App Installer, which closes this app when it updates.</summary>
    public static void InstallMsix(string msixPath) =>
        Process.Start(new ProcessStartInfo(msixPath) { UseShellExecute = true });

    /// <summary>
    /// Replaces the files next to the running exe with the zip's contents and starts the new exe.
    /// The caller exits afterwards. Throws UnauthorizedAccessException when the folder is not writable.
    /// </summary>
    public static void InstallZip(string zipPath)
    {
        var extracted = Path.Combine(Path.GetDirectoryName(zipPath)!, "files");
        if (Directory.Exists(extracted)) Directory.Delete(extracted, recursive: true);
        ZipFile.ExtractToDirectory(zipPath, extracted);

        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("실행 파일 경로를 알 수 없습니다.");
        var appDir = Path.GetDirectoryName(exe)!;
        if (!File.Exists(Path.Combine(extracted, Path.GetFileName(exe))))
            throw new UsageException($"업데이트 파일에 {Path.GetFileName(exe)}이 없습니다.");

        var moved = new List<(string Target, string Old)>();
        try
        {
            foreach (var src in Directory.EnumerateFiles(extracted, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(appDir, Path.GetRelativePath(extracted, src));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (File.Exists(target))
                {
                    var old = target + OldSuffix;
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(target, old);
                    moved.Add((target, old));
                }
                File.Copy(src, target);
            }
        }
        catch
        {
            // Put the previous files back so the current installation keeps working.
            foreach (var (target, old) in moved)
            {
                try
                {
                    if (File.Exists(target)) File.Delete(target);
                    File.Move(old, target);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            throw;
        }

        File.WriteAllLines(CleanupList, moved.Select(m => m.Old));
        Process.Start(new ProcessStartInfo(exe, "--restart-after-update") { UseShellExecute = false, WorkingDirectory = appDir });
    }

    /// <summary>
    /// Deletes the *.old files the previous update left behind (they were locked until that process exited)
    /// and the downloaded update files.
    /// </summary>
    public static void CleanupOldFiles()
    {
        if (!File.Exists(CleanupList)) return;
        try
        {
            bool allGone = true;
            foreach (var old in File.ReadAllLines(CleanupList))
            {
                if (!old.EndsWith(OldSuffix, StringComparison.OrdinalIgnoreCase) || !File.Exists(old)) continue;
                for (int attempt = 0; ; attempt++)
                {
                    try { File.Delete(old); break; }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // The old process may still be exiting.
                        if (attempt == 10) { allGone = false; break; }
                        Thread.Sleep(300);
                    }
                }
            }
            if (allGone) Directory.Delete(UpdateTemp, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public static void OpenReleasesPage() =>
        Process.Start(new ProcessStartInfo(ReleasesPage) { UseShellExecute = true });

    private const int APPMODEL_ERROR_NO_PACKAGE = 15700;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, char[]? packageFullName);
}
