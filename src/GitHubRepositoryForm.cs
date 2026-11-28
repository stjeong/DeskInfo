using System.Text.Json;

namespace DeskInfo;

internal sealed class GitHubRepositoryForm : Form
{
    private readonly TableLayoutPanel _layout = new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
    private readonly Label _status = new() { AutoSize = true, Text = "저장소 목록을 불러오는 중…" };
    private readonly CheckedListBox _repositories = new()
    {
        Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false,
        AccessibleName = "Actions 실행을 조회할 저장소",
    };
    private readonly FlowLayoutPanel _buttons = new()
    {
        Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.RightToLeft,
    };
    private readonly Button _save = new() { Text = "저장", AutoSize = true, Enabled = false };
    private readonly Button _cancel = new() { Text = "취소", AutoSize = true };
    private readonly CancellationTokenSource _load = new();

    public GitHubRepositoryForm(string login, string[] selected, Action<string[]> save)
    {
        Text = $"{login} 저장소 선택";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(380, 380);

        _layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _layout.Controls.Add(_status, 0, 0);
        _layout.Controls.Add(_repositories, 0, 1);
        _buttons.Controls.AddRange([_cancel, _save]);
        _layout.Controls.Add(_buttons, 0, 2);
        Controls.Add(_layout);
        AcceptButton = _save;
        CancelButton = _cancel;
        _cancel.Click += (_, _) => Close();
        _save.Click += (_, _) =>
        {
            save(_repositories.CheckedItems.Cast<string>().ToArray());
            Close();
        };
        Shown += async (_, _) => await LoadRepositoriesAsync(login, selected);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ClientSize = new Size(ScalePixels(380), ScalePixels(380));
        ApplyScale();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyScale();
    }

    private int ScalePixels(int pixels) => (int)Math.Round(pixels * DeviceDpi / 96.0);

    private void ApplyScale()
    {
        _layout.SuspendLayout();
        _layout.Padding = new Padding(ScalePixels(12));
        _status.Margin = new Padding(0, 0, 0, ScalePixels(8));
        _repositories.Margin = Padding.Empty;
        _buttons.Margin = new Padding(0, ScalePixels(8), 0, 0);
        _save.Margin = new Padding(0, 0, ScalePixels(6), 0);
        _cancel.Margin = Padding.Empty;
        _layout.ResumeLayout(true);
    }

    private async Task LoadRepositoriesAsync(string login, string[] selected)
    {
        var token = _load.Token;
        try
        {
            var repositories = await GitHubActionsSource.ListRepositoriesAsync(login, token);
            if (token.IsCancellationRequested) return;
            var checkedNames = new HashSet<string>(selected, StringComparer.OrdinalIgnoreCase);
            _repositories.BeginUpdate();
            try
            {
                foreach (var repository in repositories)
                    _repositories.Items.Add(repository, checkedNames.Contains(repository));
            }
            finally
            {
                _repositories.EndUpdate();
            }
            _status.Text = repositories.Count == 0 ? "조회할 수 있는 저장소가 없습니다." : "Actions 실행을 조회할 저장소를 선택하세요.";
            _save.Enabled = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is UsageException or HttpRequestException or OperationCanceledException
                                        or IOException or JsonException or FormatException)
        {
            if (token.IsCancellationRequested) return;
            _status.Text = ex switch
            {
                UsageException => ex.Message,
                HttpRequestException { StatusCode: { } status } => $"저장소 목록 조회 실패 (HTTP {(int)status})",
                _ => "저장소 목록을 불러오지 못했습니다.",
            };
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            _load.Cancel();
            _load.Dispose();
        }
        base.Dispose(disposing);
    }
}
