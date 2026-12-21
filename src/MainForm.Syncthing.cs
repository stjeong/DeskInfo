using System.Text.Json;

namespace DeskInfo;

/// <summary>
/// The "syncthing (9/10)" row below GitHub: up-to-date folders / all folders from the local Syncthing.
/// The globe on the left opens the Syncthing web GUI in the browser.
/// The count is a link that opens <see cref="SyncthingPopup"/> listing the folders with sync problems.
/// </summary>
public sealed partial class MainForm
{
    private const int SyncthingPollSeconds = 30;

    private readonly SyncthingSource _syncthing = new();
    private readonly FlowLayoutPanel _syncthingRow = new()
    {
        Name = "syncthing", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.LeftToRight, WrapContents = false,
    };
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
        _syncthingRow.Visible = _offline || SyncthingSource.IsInstalled;
        _syncthingStatus.Text = "불러오는 중…";
        _syncthingLink.LinkClicked += (_, _) => ToggleSyncthingPopup();
        SetUpWebGlyph(_syncthingWeb, "Syncthing 웹 페이지 열기", () => SyncthingSource.GuiAddress.AbsoluteUri);
        _syncthingRow.Controls.Add(_syncthingWeb);
        _syncthingRow.Controls.Add(_syncthingTitle);
        _syncthingRow.Controls.Add(_syncthingLink);
        _syncthingRow.Controls.Add(_syncthingStatus);
        return _syncthingRow;
    }

    private void ApplySyncthingScale(PanelFonts fonts)
    {
        _syncthingRow.Margin = new Padding(0, S(14), 0, 0);
        _syncthingRow.Padding = Padding.Empty;
        ScaleWebGlyph(_syncthingWeb, fonts);
        _syncthingTitle.SetFont(fonts.Header);
        _syncthingTitle.Margin = new Padding(0, 0, S(4), 0);
        _syncthingLink.SetFont(fonts.Header);
        _syncthingLink.Margin = Padding.Empty;
        _syncthingStatus.SetFont(fonts.Small);
        _syncthingStatus.Margin = new Padding(S(4), 0, 0, 0);
    }

    private void OnSyncthingTick()
    {
        if (!_offline && _syncthingRow.Visible && !_syncthingFetching && Environment.TickCount64 >= _syncthingNextFetch)
            _ = RefreshSyncthingAsync();
    }

    private async Task RefreshSyncthingAsync()
    {
        if (_offline || _syncthingFetching || !_syncthingRow.Visible) return;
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
            new SyncthingFolder("Documents", null, [], 0),
            new SyncthingFolder("Photos", "실패한 항목 2개",
                ["2026/IMG_0012.jpg: permission denied", "2026/IMG_0013.jpg: file modified but not rescanned; will try again later"], 2),
            .. Enumerable.Range(1, 8).Select(i => new SyncthingFolder($"Folder {i}", null, [], 0)),
        ], now);
        UpdateSyncthingView();
    }
}
