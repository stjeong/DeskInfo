using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace DeskInfo;

/// <summary>
/// The "syncthing (9/10)" row below GitHub: up-to-date folders / all folders from the local Syncthing.
/// The globe on the left opens the Syncthing web GUI in the browser.
/// The count is a link that opens <see cref="SyncthingPopup"/> listing the folders with sync problems.
/// The triangle after it shows or hides the list of shared folders with their state; a folder name opens the
/// folder in TinyExplorer (<c>TinyExplorer.exe --add PATH</c>), or in Windows Explorer when TinyExplorer is not found.
/// </summary>
public sealed partial class MainForm
{
    private const int SyncthingPollSeconds = 30;

    private readonly SyncthingSource _syncthing = new();
    private const string TinyExplorerExe = "TinyExplorer.exe";

    /// <summary>The whole section: the title row, then the folder list.</summary>
    private readonly FlowLayoutPanel _syncthingSection = new()
    {
        Name = "syncthing", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.TopDown, WrapContents = false,
    };
    private readonly FlowLayoutPanel _syncthingRow = new()
    {
        Name = "syncthingHeaderRow", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.LeftToRight, WrapContents = false,
    };
    private readonly CollapseGlyph _syncthingToggle = new()
    {
        Name = "syncthingToggle", Anchor = AnchorStyles.Left, AccessibleName = "syncthing 접기/펼치기",
    };
    /// <summary>Folder name (a link) | state, one row per shared folder. Hidden while the section is collapsed.</summary>
    private readonly TableLayoutPanel _syncthingList = new()
    {
        Name = "syncthingList", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        ColumnCount = 2, Margin = Padding.Empty, Padding = Padding.Empty, Visible = false,
    };
    /// <summary>What the rows of <see cref="_syncthingList"/> were built from; null forces a rebuild.</summary>
    private string? _syncthingListKey;
    private readonly GlobeGlyph _syncthingWeb = new() { Name = "syncthingWeb", Anchor = AnchorStyles.Left };
    private readonly Label _syncthingTitle = new() { AutoSize = true, Text = "syncthing", Anchor = AnchorStyles.Left };
    private readonly LinkLabel _syncthingLink = new() { Name = "syncthingLink", AutoSize = true, Anchor = AnchorStyles.Left, TabStop = false, Visible = false };
    private readonly Label _syncthingStatus = new() { AutoSize = true, Anchor = AnchorStyles.Left };

    private SyncthingSnapshot? _syncthingLast;
    private string? _syncthingError;
    private bool _syncthingFetching;
    private long _syncthingNextFetch;
    private SyncthingPopup? _syncthingPopup;
    private long _syncthingPopupClosedAt;

    private Control CreateSyncthingSection()
    {
        _syncthingSection.Visible = _offline || SyncthingSource.IsInstalled;
        _syncthingStatus.Text = "불러오는 중…";
        _syncthingLink.LinkClicked += (_, _) => ToggleSyncthingPopup();
        SetUpWebGlyph(_syncthingWeb, "Syncthing 웹 페이지 열기", () => SyncthingSource.GuiAddress.AbsoluteUri);
        _syncthingRow.Controls.Add(_syncthingWeb);
        _syncthingRow.Controls.Add(_syncthingTitle);
        _syncthingRow.Controls.Add(_syncthingLink);
        _syncthingRow.Controls.Add(_syncthingToggle);
        _syncthingRow.Controls.Add(_syncthingStatus);
        _syncthingSection.Controls.Add(_syncthingRow);
        _syncthingSection.Controls.Add(_syncthingList);
        _syncthingToggle.Collapsed = _settings.CollapsedPanels.Contains(_syncthingSection.Name, StringComparer.OrdinalIgnoreCase);
        _syncthingToggle.Click += (_, _) =>
        {
            _syncthingToggle.Collapsed = !_syncthingToggle.Collapsed;
            ShowSyncthingList();
            OnPanelCollapsedChanged(_syncthingSection.Name, _syncthingToggle.Collapsed); // saves and re-fits the window
        };
        return _syncthingSection;
    }

    private void ShowSyncthingList() =>
        _syncthingList.Visible = !_syncthingToggle.Collapsed && _syncthingList.Controls.Count > 0;

    private void ApplySyncthingScale(PanelFonts fonts)
    {
        _syncthingSection.Margin = new Padding(0, S(14), 0, 0);
        _syncthingSection.Padding = Padding.Empty;
        _syncthingRow.Margin = Padding.Empty;
        _syncthingRow.Padding = Padding.Empty;
        ScaleWebGlyph(_syncthingWeb, fonts);
        _syncthingTitle.SetFont(fonts.Header);
        _syncthingTitle.Margin = new Padding(0, 0, S(4), 0);
        _syncthingLink.SetFont(fonts.Header);
        _syncthingLink.Margin = Padding.Empty;
        _syncthingStatus.SetFont(fonts.Small);
        _syncthingStatus.Margin = new Padding(S(4), 0, 0, 0);
        // Same triangle size as the other sections.
        int glyph = Math.Max(S(8), (int)Math.Round(fonts.Header.Height * 0.55));
        _syncthingToggle.Size = new Size(glyph + S(8), glyph + S(8));
        _syncthingToggle.Margin = new Padding(S(2), 0, 0, 0);
        _syncthingToggle.Invalidate(); // the theme colour
        // Indented under the title text like the Programs list (past the globe column).
        int textLeft = (int)Math.Round(fonts.Header.Height * 0.8) + S(5);
        _syncthingList.Margin = new Padding(textLeft + S(16), 0, 0, 0);
        _syncthingListKey = null; // fonts or DPI changed: the rows are created again
        RebuildSyncthingList();
    }

    /// <summary>Creates the folder rows again when the folders, their states, the fonts or the theme changed.</summary>
    private void RebuildSyncthingList()
    {
        if (_fonts is null) return;
        var folders = _syncthingLast?.Folders ?? [];
        var key = string.Join("\n", folders.Select(f => $"{f.Label}\t{f.Path}\t{f.Problem}")) + (Theme.Dark ? "\nD" : "\nL");
        if (key == _syncthingListKey) return;
        _syncthingListKey = key;

        _syncthingList.SuspendLayout();
        for (int i = _syncthingList.Controls.Count - 1; i >= 0; i--) _syncthingList.Controls[i].Dispose();
        _syncthingList.ColumnStyles.Clear();
        for (int i = 0; i < _syncthingList.ColumnCount; i++) _syncthingList.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _syncthingList.RowStyles.Clear();
        for (int row = 0; row < folders.Count; row++)
        {
            var folder = folders[row];
            // A folder without a path in the config can't be opened: plain text instead of a link.
            Label name = folder.Path is null ? new Label { ForeColor = Theme.SecondaryText } : new LinkLabel { AccessibleName = $"{folder.Label} 폴더 열기" };
            name.AutoSize = true;
            name.Text = folder.Label;
            name.Anchor = AnchorStyles.Left;
            name.UseMnemonic = false;
            name.TabStop = false;
            name.Margin = new Padding(0, S(4), S(8), 0);
            name.ContextMenuStrip = _menu;
            name.SetFont(_fonts.Title);
            if (name is LinkLabel link && folder.Path is { } path)
            {
                Theme.ApplyTo(link);
                link.LinkClicked += (_, _) => OpenSyncthingFolder(folder.Label, path);
                _webToolTip.SetToolTip(link, path);
            }
            var state = new Label
            {
                AutoSize = true, Text = folder.Problem ?? "최신 상태", Anchor = AnchorStyles.Left, UseMnemonic = false,
                Margin = new Padding(0, S(4), 0, 0), ContextMenuStrip = _menu, MaximumSize = new Size(S(320), 0),
                ForeColor = folder.UpToDate ? Theme.MutedText : Theme.Error,
            }.WithFont(_fonts.Small);
            _syncthingList.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _syncthingList.Controls.Add(name, 0, row);
            _syncthingList.Controls.Add(state, 1, row);
        }
        _syncthingList.RowCount = folders.Count;
        _syncthingList.ResumeLayout(true);
        ShowSyncthingList();
    }

    /// <summary>Opens the folder in TinyExplorer (a running one opens it as a tab), or in Windows Explorer.</summary>
    private void OpenSyncthingFolder(string label, string path)
    {
        if (_offline) return;
        if (!Directory.Exists(path))
        {
            MessageBox.Show(this, $"\"{label}\" 폴더가 없습니다.\n{path}", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            if (FindTinyExplorer() is { } exe)
            {
                var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
                start.ArgumentList.Add("--add");
                start.ArgumentList.Add(path);
                Process.Start(start)?.Dispose();
            }
            else Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path } })?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(this, $"\"{label}\" 폴더를 열지 못했습니다.\n{ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <summary>
    /// TinyExplorer.exe: the one running now (its path is remembered for next time), the remembered one,
    /// one on PATH, one next to DeskInfo, or one in a TinyExplorer folder beside DeskInfo's
    /// (e.g. E:\utils\TinyExplorer\bin next to E:\utils\DeskInfo\bin).
    /// </summary>
    private string? FindTinyExplorer()
    {
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(TinyExplorerExe)))
        {
            using (process)
            {
                string? file = null;
                try { file = process.MainModule?.FileName; }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { } // ended, or another user's
                if (file is null || !File.Exists(file)) continue;
                if (!string.Equals(_settings.TinyExplorerPath, file, StringComparison.OrdinalIgnoreCase))
                {
                    _settings.TinyExplorerPath = file;
                    _settings.Save();
                }
                return file;
            }
        }
        if (_settings.TinyExplorerPath is { Length: > 0 } saved && File.Exists(saved)) return saved;

        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(AppContext.BaseDirectory);
        if (Directory.GetParent(AppContext.BaseDirectory.TrimEnd('\\'))?.Parent is { } utils) // ...\DeskInfo\bin → ...
            dirs = dirs.Append(Path.Combine(utils.FullName, "TinyExplorer", "bin")).Append(Path.Combine(utils.FullName, "TinyExplorer"));
        foreach (var dir in dirs)
        {
            try
            {
                var file = Path.Combine(Environment.ExpandEnvironmentVariables(dir.Trim().Trim('"')), TinyExplorerExe);
                if (File.Exists(file)) return file;
            }
            catch (ArgumentException) { } // a malformed PATH entry
        }
        return null;
    }

    private void OnSyncthingTick()
    {
        if (!_offline && _syncthingSection.Visible && !_syncthingFetching && Environment.TickCount64 >= _syncthingNextFetch)
            _ = RefreshSyncthingAsync();
    }

    private async Task RefreshSyncthingAsync()
    {
        if (_offline || _syncthingFetching || !_syncthingSection.Visible) return;
        _syncthingFetching = true;
        var token = _cts.Token;
        try
        {
            _syncthingLast = await _syncthing.FetchAsync(token);
            _syncthingError = null;
        }
        catch (UsageException ex) { _syncthingError = ex.Message; }
        catch (HttpRequestException) { _syncthingError = "Syncthing이 실행 중이 아닙니다"; }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { _syncthingError = "응답 시간 초과"; }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            _syncthingError = "응답을 해석할 수 없습니다";
        }
        catch (OperationCanceledException) { return; }
        finally
        {
            _syncthingFetching = false;
            _syncthingNextFetch = Environment.TickCount64 + SyncthingPollSeconds * 1000L;
        }
        if (!IsDisposed) UpdateSyncthingView();
    }

    private void UpdateSyncthingView()
    {
        if (_syncthingLast is { } s)
        {
            _syncthingLink.Text = $"({s.UpToDateCount}/{s.Folders.Count})";
            _syncthingLink.LinkColor = s.UpToDateCount == s.Folders.Count ? Theme.Link : Theme.Error;
            _syncthingLink.ActiveLinkColor = _syncthingLink.LinkColor;
            _syncthingLink.Visible = true;
        }
        // Keep showing the last counts when a refresh fails; the error goes next to them.
        _syncthingStatus.Text = _syncthingError ?? "";
        _syncthingStatus.ForeColor = Theme.Error;
        _syncthingStatus.Visible = _syncthingError is not null;
        RebuildSyncthingList();
        FitToContent();
    }

    private void ToggleSyncthingPopup()
    {
        // Clicking the link while the popup is open first deactivates (closes) it; don't reopen it right away.
        if (_syncthingPopup is not null || Environment.TickCount64 - _syncthingPopupClosedAt < 300) return;

        var popup = new SyncthingPopup(_syncthingLast, _syncthingError, Font, _dpi); // _dpi: the DPI Font was scaled for
        popup.FormClosed += (_, _) =>
        {
            _syncthingPopupClosedAt = Environment.TickCount64;
            _syncthingPopup = null; // a modeless form disposes itself when closed
        };
        _syncthingPopup = popup;
        popup.ShowBelow(_syncthingLink.RectangleToScreen(_syncthingLink.ClientRectangle), this);
        if (!_offline) _ = RefreshSyncthingAsync(); // the next popup shows fresh numbers
    }

    /// <summary>Opens the popup as if the link was clicked (used by the DPI self-test).</summary>
    internal SyncthingPopup? OpenSyncthingPopup()
    {
        ToggleSyncthingPopup();
        return _syncthingPopup;
    }

    private void ShowSyncthingSample()
    {
        var now = DateTimeOffset.Now;
        _syncthingLast = new SyncthingSnapshot(
        [
            new SyncthingFolder("Documents", null, [], 0, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
            new SyncthingFolder("Photos", "실패한 항목 2개",
                ["2026/IMG_0012.jpg: permission denied", "2026/IMG_0013.jpg: file modified but not rescanned; will try again later"], 2,
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)),
            .. Enumerable.Range(1, 8).Select(i => new SyncthingFolder($"Folder {i}", null, [], 0, i == 8 ? null : $@"C:\Sync\Folder {i}")),
        ], now);
        UpdateSyncthingView();
    }
}
