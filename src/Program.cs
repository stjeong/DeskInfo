using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace DeskInfo;

internal static class Program
{
    private const string HelpText = """
        Usage: DeskInfo.exe [option]

        With no options, start DeskInfo.

        --add-repo OWNER/REPO        Monitor GitHub Actions for a repository.
        --add-program NAME PID       List a running process under "Programs" (with a Dump button).
                                     It is removed when the process ends.
        --del-program PID            Remove a process from "Programs".
        --help                       Show this help and exit.
        --dpi-selftest [report.txt]  Run the DPI layout self-test.
        --dpi-selftest-syncthing [report.txt]
                                     Run the DPI layout self-test on the Syncthing popup.
        --dpi-selftest-asana [report.txt]
                                     Run the DPI layout self-test on the Asana task list.
        --follow-selftest [report.txt]
                                     Run the monitor-following self-test.
        --codex-local [report.txt]   Write a report from local Codex usage data.

        Example:
          DeskInfo.exe --add-repo stjeong/DeskInfo
          DeskInfo.exe --add-program "My Server" 1234

        Exit codes of the --add/--del options: 0 done, 1 failed or not registered,
        2 invalid arguments, 3 no running process with that PID.
        """;

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetStdHandle(int standardHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(uint processId);

    private static void WriteHelp()
    {
        const int stdout = -11;
        const uint parentProcess = uint.MaxValue;
        // WinExe has no console by default. Preserve redirected output if the caller supplied it.
        var output = GetStdHandle(stdout);
        if (output == IntPtr.Zero || output == new IntPtr(-1)) AttachConsole(parentProcess);
        Console.WriteLine(HelpText);
    }

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--help"])
        {
            WriteHelp();
            return 0;
        }

        // DeskInfo.exe --write-dump PID STARTTIME PATH: the child process that writes a Programs dump and exits,
        // so whatever dbghelp leaves open (e.g. the dumped .NET program's mscordaccore.dll) is released.
        if (args.Length > 0 && args[0] == ProgramProcess.DumpOption)
            return ProgramProcess.RunDumpCommand(args);

        // PerMonitorV2 is set by <ApplicationHighDpiMode> in the csproj and applied here.
        ApplicationConfiguration.Initialize();

        // DeskInfo.exe --dpi-selftest [report.txt]
        // Simulates 175% → 100% → 175% DPI changes on a window with sample data (no network) and checks the layout.
        if (args.Length > 0 && args[0] == "--dpi-selftest")
            return DpiSelfTest.Run(args.Length > 1 ? args[1] : "dpi-selftest.txt");
        if (args.Length > 0 && args[0] == "--dpi-selftest-syncthing")
            return DpiSelfTest.Run(args.Length > 1 ? args[1] : "dpi-selftest-syncthing.txt", syncthingPopup: true);
        if (args.Length > 0 && args[0] == "--dpi-selftest-asana")
            return AsanaDpiSelfTest.Run(args.Length > 1 ? args[1] : "dpi-selftest-asana.txt");

        // DeskInfo.exe --follow-selftest [report.txt]
        // Puts a virtual cursor on each monitor and checks the window lands flush in another monitor's top-right corner.
        if (args.Length > 0 && args[0] == "--follow-selftest")
            return FollowSelfTest.Run(args.Length > 1 ? args[1] : "follow-selftest.txt");

        // DeskInfo.exe --codex-local [report.txt]
        // Prints what the local Codex session logs say (no network), to check the fallback parser.
        if (args.Length > 0 && args[0] == "--codex-local")
        {
            var snap = CodexUsageSource.ReadLatestLocal();
            File.WriteAllText(args.Length > 1 ? args[1] : "codex-local.txt", snap?.ToString() ?? "no record");
            return snap is null ? 1 : 0;
        }

        InstanceCommand? command = null;
        if (args.Length > 0 && InstanceCommand.IsCommandOption(args[0]))
        {
            command = InstanceCommand.Parse(args);
            if (command is null) return 2;
            if (command.Kind == InstanceCommand.AddProgram && !MainForm.IsProcessRunning(command.Pid)) return 3;
        }

        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        var instanceName = $"DeskInfo.RepositoryCommands.{identity.User!.Value}.{process.SessionId}{(AppSettings.Profile is null ? "" : "." + AppSettings.Profile)}";
        using var instance = new Mutex(false, instanceName);
        bool primary;
        bool restarting = args is ["--restart-after-update"];
        try { primary = instance.WaitOne(restarting ? TimeSpan.FromSeconds(15) : TimeSpan.Zero); }
        catch (AbandonedMutexException) { primary = true; }

        if (!primary)
        {
            if (command is null) return restarting ? 1 : 0;
            return InstanceCommandPipe.SendAsync(instanceName, command).GetAwaiter().GetResult() ? 0 : 1;
        }

        try
        {
            // Nothing is running: a removal only edits the saved list instead of starting the window.
            if (command?.Kind == InstanceCommand.DeleteProgram)
                return MainForm.RemoveSavedProgram(AppSettings.Load(), command.Pid) ? 0 : 1;

            // Remove files a previous self-update replaced after its process releases them.
            _ = Task.Run(Updater.CleanupOldFiles);
            var form = new MainForm(AppSettings.Load());
            using var listener = new CancellationTokenSource();
            Task listening = Task.CompletedTask;
            form.Shown += (_, _) =>
            {
                listening = InstanceCommandPipe.ListenAsync(instanceName, form, form.Execute, listener.Token);
                if (command is not null) form.Execute(command);
            };
            form.FormClosing += (_, _) => listener.Cancel();
            try { Application.Run(form); }
            finally
            {
                listener.Cancel();
                listening.GetAwaiter().GetResult();
            }
            return 0;
        }
        finally { instance.ReleaseMutex(); }
    }
}
