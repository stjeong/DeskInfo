namespace DeskInfo;

/// <summary>
/// The footer row ("창 고정" checkbox + "최신 버전 업데이트" link) and the update flow behind the link.
/// GitHub is checked in the background once after start and then once a day; while a newer release exists
/// the link blinks.
/// </summary>
public sealed partial class MainForm
{
    private const string UpdateText = "최신 버전 업데이트";
    private const long UpdateCheckIntervalMilliseconds = 24 * 60 * 60 * 1000L;

    private readonly TableLayoutPanel _footer = new() { Name = "footer" };
    private LinkLabel? _updateLink;
    private bool _updating;
    private long _nextUpdateCheck;
    private Version? _newVersion;
    private bool _blinkOn;
    private readonly System.Windows.Forms.Timer _updateBlink = new() { Interval = 500 };

    private async Task CheckForUpdateIfDueAsync()
    {
        long now = Environment.TickCount64;
        if (_offline || _updating || _cts.IsCancellationRequested || now < _nextUpdateCheck) return;
        _nextUpdateCheck = now + UpdateCheckIntervalMilliseconds;

        var token = _cts.Token;
        try
        {
            var latest = await Updater.GetLatestVersionAsync(token);
            if (token.IsCancellationRequested || IsDisposed) return;
            SetNewVersion(latest);
        }
        catch (Exception ex) when (ex is UsageException or HttpRequestException or OperationCanceledException or
                                        IOException or System.Text.Json.JsonException or KeyNotFoundException or
                                        InvalidOperationException)
        {
            // Keep the last known title when the background check cannot verify the latest release.
        }
    }

    /// <summary>Shows the result of a check: title, blinking link and its tooltip.</summary>
    private void SetNewVersion(Version latest)
    {
        _newVersion = latest > Updater.CurrentVersion ? latest : null;
        Text = _newVersion is null ? BaseTitle : $"{BaseTitle} · 새 버전 v{_newVersion.ToString(3)}";
        _webToolTip.SetToolTip(_updateLink!, _newVersion is null ? null : $"새 버전 v{_newVersion.ToString(3)}이 있습니다. 눌러서 업데이트하세요.");
        UpdateBlink();
    }

    /// <summary>Blinks only while a newer version is known and no update is in progress.</summary>
    private void UpdateBlink()
    {
        bool blink = _newVersion is not null && !_updating && !IsDisposed;
        if (blink) _updateBlink.Start();
        else
        {
            _updateBlink.Stop();
            _blinkOn = false;
            if (_updateLink is not null && !_updateLink.IsDisposed) Theme.ApplyTo(_updateLink);
        }
    }

    private void OnUpdateBlink()
    {
        _blinkOn = !_blinkOn;
        // Alternates between the normal link colour and a warning colour; the text stays readable.
        _updateLink!.LinkColor = _blinkOn ? Theme.HighUsage : Theme.Link;
    }

    private TableLayoutPanel CreateFooter()
    {
        _updateBlink.Tick += (_, _) => OnUpdateBlink();
        _updateLink = new LinkLabel
        {
            Name = "updateLink",
            Text = UpdateText,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            TabStop = false,
        };
        _updateLink.LinkClicked += (_, _) => _ = UpdateToLatestAsync();

        _footer.AutoSize = true;
        _footer.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _footer.ColumnCount = 2;
        _footer.RowCount = 1;
        _footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _footer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _footer.Controls.Add(CreatePinCheckBox(), 0, 0);
        _footer.Controls.Add(_updateLink, 1, 0);
        return _footer;
    }

    /// <summary>Called from ApplyScale on every DPI change; all sizes come from logical values.</summary>
    private void ApplyFooterScale(Font small)
    {
        _footer.Margin = new Padding(0, S(14), 0, 0);
        _footer.Padding = Padding.Empty;
        _pinBox!.SetFont(small);
        _pinBox!.Margin = new Padding(S(2), 0, S(2), 0);
        _updateLink!.SetFont(small);
        _updateLink!.Margin = new Padding(S(12), 0, S(2), 0);
    }

    private void SetUpdateStatus(string text)
    {
        if (_updateLink is not null && _updateLink.Text != text) _updateLink.Text = text;
        FitToContent();
    }

    /// <summary>Checks GitHub for a newer release, then downloads and installs it after confirmation.</summary>
    private async Task UpdateToLatestAsync()
    {
        if (_updating || _offline) return;
        _updating = true;
        UpdateBlink();
        _updateLink!.Enabled = false;
        try
        {
            SetUpdateStatus("최신 버전 확인 중…");
            var release = await Updater.GetLatestAsync(_cts.Token);
            var current = Updater.CurrentVersion;
            SetNewVersion(release.Version);
            if (release.Version <= current)
            {
                MessageBox.Show(this, $"최신 버전(v{current.ToString(3)})을 사용하고 있습니다.", Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var how = Updater.IsPackaged
                ? "내려받은 MSIX 설치 프로그램이 열리면 [업데이트]를 눌러 주세요."
                : "내려받은 뒤 프로그램을 새 버전으로 바꾸고 다시 시작합니다.";
            if (MessageBox.Show(this, $"새 버전 v{release.Version.ToString(3)}이 있습니다. (현재 v{current.ToString(3)})\n\n{how}\n지금 업데이트할까요?",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            var progress = new Progress<int>(p => SetUpdateStatus($"다운로드 중… {p}%"));
            var file = await Updater.DownloadAsync(release, progress, _cts.Token);

            if (Updater.IsPackaged)
            {
                Updater.InstallMsix(file);
                return;
            }

            SetUpdateStatus("설치 중…");
            SaveSettings(); // the new process reads them right away
            await Task.Run(() => Updater.InstallZip(file), _cts.Token);
            Close();
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is UsageException or HttpRequestException or TaskCanceledException or
                                         IOException or UnauthorizedAccessException or System.Text.Json.JsonException or
                                         KeyNotFoundException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            if (IsDisposed) return;
            var msg = ex is TaskCanceledException ? "요청 시간이 초과되었습니다." : ex.Message;
            if (MessageBox.Show(this, $"업데이트하지 못했습니다.\n{msg}\n\nGitHub 릴리스 페이지를 열까요?", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            {
                try { Updater.OpenReleasesPage(); }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }
        finally
        {
            _updating = false;
            if (!IsDisposed)
            {
                _updateLink.Enabled = true;
                SetUpdateStatus(UpdateText);
                UpdateBlink();
            }
        }
    }
}
