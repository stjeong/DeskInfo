using System.ComponentModel;
using System.Diagnostics;

namespace DeskInfo;

/// <summary>
/// The "Programs" section: processes registered with <c>DeskInfo.exe --add-program NAME PID</c>, each with a Dump button.
/// Several PIDs under one name are listed below the name; a single one goes on the name's line.
/// A <see cref="ProgramWatcher"/> thread checks every 5 seconds and the ones that ended are removed.
/// </summary>
public sealed partial class MainForm
{
    private static readonly string DumpFolder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskInfo", "Dumps");

    private readonly FlowLayoutPanel _programs = new()
    {
        Name = "programs", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.TopDown, WrapContents = false,
    };
    private readonly FlowLayoutPanel _programsHeader = new()
    {
        Name = "programsHeaderRow", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = Padding.Empty, Padding = Padding.Empty,
    };
    private readonly Label _programsTitle = new() { Name = "programsHeader", AutoSize = true, Text = "Programs", Anchor = AnchorStyles.Left };
    private readonly CollapseGlyph _programsToggle = new() { Name = "programsToggle", Anchor = AnchorStyles.Left, AccessibleName = "Programs 접기/펼치기" };
    /// <summary>
    /// The program rows below the title, as a table so the columns line up: name | PID | Dump | 전환.
    /// Hidden while the section is collapsed.
    /// </summary>
    private readonly TableLayoutPanel _programList = new()
    {
        Name = "programList", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        ColumnCount = 4, Margin = Padding.Empty, Padding = Padding.Empty,
    };
    private readonly HashSet<int> _dumping = [];
    private readonly Dictionary<int, Button> _dumpButtons = [];
    private ProgramWatcher? _programWatcher;

    private List<ProgramEntry> ProgramEntries => _settings.Programs;

    private Control CreateProgramsSection()
    {
        _programsHeader.Controls.Add(_programsTitle);
        _programsHeader.Controls.Add(_programsToggle);
        _programs.Controls.Add(_programsHeader);
        _programs.Controls.Add(_programList);
        SetProgramsCollapsed(_settings.CollapsedPanels.Contains(_programs.Name, StringComparer.OrdinalIgnoreCase));
        _programsToggle.Click += (_, _) =>
        {
            SetProgramsCollapsed(!_programsToggle.Collapsed);
            OnPanelCollapsedChanged(_programs.Name, _programsToggle.Collapsed); // saves and re-fits the window
        };
        return _programs;
    }

    private void SetProgramsCollapsed(bool collapsed)
    {
        _programsToggle.Collapsed = collapsed;
        _programList.Visible = !collapsed;
    }

    /// <summary>Runs a command line option given to this or a second DeskInfo process. UI thread.</summary>
    internal bool Execute(InstanceCommand command)
    {
        switch (command.Kind)
        {
            case InstanceCommand.AddRepository:
                AddGitHubRepository(command.Args[0]);
                return true;
            case InstanceCommand.AddProgram:
                return AddProgram(command.Args[0], command.Pid);
            case InstanceCommand.DeleteProgram:
                return RemoveProgram(command.Pid);
            default:
                return false;
        }
    }

    internal static bool IsProcessRunning(int pid)
    {
        try { return ProgramProcess.GetStartTime(pid) is not null; }
        catch (Win32Exception) { return false; } // can't be watched or dumped either
    }

    /// <summary>For <c>--del-program</c> when DeskInfo is not running.</summary>
    internal static bool RemoveSavedProgram(AppSettings settings, int pid)
    {
        if (settings.Programs.RemoveAll(p => p.Pid == pid) == 0) return false;
        settings.Save();
        return true;
    }

    private bool AddProgram(string name, int pid)
    {
        if (_offline) return false;
        long start;
        try
        {
            if (ProgramProcess.GetStartTime(pid) is not long s) return false;
            start = s;
        }
        catch (Win32Exception) { return false; }

        // The same PID registered again (also when it now belongs to a new process) takes the new name.
        ProgramEntries.RemoveAll(p => p.Pid == pid);
        ProgramEntries.Add(new ProgramEntry { Name = name, Pid = pid, StartTime = start });
        OnProgramsChanged();
        return true;
    }

    private bool RemoveProgram(int pid)
    {
        if (ProgramEntries.RemoveAll(p => p.Pid == pid) == 0) return false;
        OnProgramsChanged();
        return true;
    }

    private void StartProgramWatcher()
    {
        _programWatcher = new ProgramWatcher(gone =>
        {
            try { BeginInvoke(() => RemoveEndedPrograms(gone)); }
            catch (InvalidOperationException) { } // the window is closing
        });
        _programWatcher.Watch(ProgramEntries);
        _programWatcher.Start();
    }

    private void StopProgramWatcher()
    {
        _programWatcher?.Dispose();
        _programWatcher = null;
    }

    private void RemoveEndedPrograms(ProgramEntry[] gone)
    {
        // Compared by reference: an entry registered again after the check is a new object and stays.
        if (ProgramEntries.RemoveAll(p => gone.Contains(p)) > 0) OnProgramsChanged();
    }

    private void OnProgramsChanged()
    {
        if (!_offline) _settings.Save(); // right away, so a crash or update restart keeps the list
        _programWatcher?.Watch(ProgramEntries);
        RebuildProgramList();
    }

    /// <summary>Recreates the rows from <see cref="ProgramEntries"/> with the current fonts and DPI.</summary>
    private void RebuildProgramList()
    {
        if (_fonts is null) return;
        _programs.SuspendLayout();
        for (int i = _programList.Controls.Count - 1; i >= 0; i--) _programList.Controls[i].Dispose();
        _dumpButtons.Clear();

        _programs.Padding = Padding.Empty;
        _programsTitle.Font = _fonts.Header;
        int textLeft = (int)Math.Round(_fonts.Header.Height * 0.8) + S(5); // under the title text, past the globe column
        _programsTitle.Margin = new Padding(textLeft, 0, S(2), 0);
        // Same triangle size as the other sections.
        int glyph = Math.Max(S(8), (int)Math.Round(_fonts.Header.Height * 0.55));
        _programsToggle.Size = new Size(glyph + S(8), glyph + S(8));
        _programsToggle.Margin = Padding.Empty;
        _programsToggle.Invalidate(); // the theme colour
        _programList.Margin = new Padding(textLeft + S(16), 0, 0, 0); // the programs are indented under the title
        _programList.ColumnStyles.Clear();
        _programList.RowStyles.Clear();
        for (int i = 0; i < _programList.ColumnCount; i++) _programList.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        // One name with one PID: a single row. Several PIDs: the name on its own row, then a row per PID with an empty name cell.
        int row = 0;
        foreach (var group in ProgramEntries.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
        {
            var entries = group.ToArray();
            var name = new Label
            {
                AutoSize = true, Text = group.Key, Font = _fonts.Title, Anchor = AnchorStyles.Left, UseMnemonic = false,
                Margin = new Padding(0, S(4), S(8), 0),
            };
            _programList.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _programList.Controls.Add(name, 0, row);
            if (entries.Length == 1)
            {
                AddProgramCells(entries[0], row++);
                continue;
            }
            _programList.SetColumnSpan(name, _programList.ColumnCount);
            row++;
            foreach (var entry in entries)
            {
                _programList.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                AddProgramCells(entry, row++);
            }
        }
        _programList.RowCount = row;
        foreach (var c in AllControls(_programs)) c.ContextMenuStrip = _menu;
        _programs.ResumeLayout(true);
        FitToContent();
    }

    private static string PidText(ProgramEntry entry) => entry.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>PID (right-aligned), Dump and 전환 in columns 1-3 of the row.</summary>
    private void AddProgramCells(ProgramEntry entry, int row)
    {
        _programList.Controls.Add(new Label
        {
            AutoSize = true, Text = PidText(entry), ForeColor = Theme.MutedText,
            Anchor = AnchorStyles.Right, Margin = new Padding(0, S(4), S(6), 0),
        }, 1, row);
        var dump = new Button
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Font = _fonts!.Small,
            Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, S(4), 0, 0), Padding = new Padding(S(4), 0, S(4), 0),
            TabStop = false, AccessibleName = $"{entry.Name} ({entry.Pid}) 덤프",
        };
        Theme.ApplyTo(dump);
        SetDumpState(dump, _dumping.Contains(entry.Pid));
        dump.Click += (_, _) => _ = DumpProgramAsync(entry);
        _dumpButtons[entry.Pid] = dump;
        _programList.Controls.Add(dump, 2, row);

        var activate = new Button
        {
            Text = "전환", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Font = _fonts.Small,
            Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(S(4), S(4), 0, 0), Padding = new Padding(S(4), 0, S(4), 0),
            TabStop = false, AccessibleName = $"{entry.Name} ({entry.Pid}) 창으로 전환",
        };
        Theme.ApplyTo(activate);
        activate.Click += (_, _) => ActivateProgram(entry);
        _programList.Controls.Add(activate, 3, row);
    }

    private static void SetDumpState(Button button, bool dumping)
    {
        button.Text = dumping ? "Dumping…" : "Dump";
        button.Enabled = !dumping;
    }

    private async Task DumpProgramAsync(ProgramEntry entry)
    {
        if (_offline || !_dumping.Add(entry.Pid)) return;
        if (_dumpButtons.TryGetValue(entry.Pid, out var button)) SetDumpState(button, true);
        FitToContent();
        try
        {
            var path = await Task.Run(() => ProgramProcess.WriteDump(entry, DumpFolder));
            if (!IsDisposed) Process.Start("explorer.exe", $"/select,\"{path}\"")?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            if (!IsDisposed)
                MessageBox.Show(this, $"\"{entry.Name}\" ({entry.Pid})의 덤프를 만들지 못했습니다.\n{ex.Message}", Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _dumping.Remove(entry.Pid);
            if (!IsDisposed && _dumpButtons.TryGetValue(entry.Pid, out var current))
            {
                SetDumpState(current, false);
                FitToContent();
            }
        }
    }

    /// <summary>Brings the process's main window to the front (restored if minimized).</summary>
    private void ActivateProgram(ProgramEntry entry)
    {
        if (_offline) return;
        string? problem = null;
        if (!ProgramProcess.IsRunning(entry)) problem = "프로세스가 종료되었습니다.";
        else
        {
            try
            {
                using var process = Process.GetProcessById(entry.Pid);
                if (!ProgramProcess.BringToFront(process.MainWindowHandle)) problem = "전환할 수 있는 창이 없습니다.";
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
            {
                problem = ex.Message;
            }
        }
        if (problem is not null)
            MessageBox.Show(this, $"\"{entry.Name}\" ({entry.Pid})의 창으로 전환하지 못했습니다.\n{problem}", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    /// <summary>
    /// Drops the saved programs that ended while DeskInfo was not running (or whose PID now belongs to another
    /// process), before the list is first shown. The watcher thread takes over from there.
    /// </summary>
    private void PruneSavedPrograms()
    {
        if (!_offline && ProgramEntries.RemoveAll(p => !ProgramProcess.IsRunning(p)) > 0) _settings.Save();
    }

    private void ShowProgramsSample()
    {
        ProgramEntries.Clear();
        ProgramEntries.Add(new ProgramEntry { Name = "MyServer", Pid = 12345 });
        ProgramEntries.Add(new ProgramEntry { Name = "Worker", Pid = 2048 });
        ProgramEntries.Add(new ProgramEntry { Name = "Worker", Pid = 30112 });
        RebuildProgramList();
    }
}
