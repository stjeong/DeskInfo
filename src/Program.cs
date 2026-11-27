namespace DeskInfo;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // PerMonitorV2 is set by <ApplicationHighDpiMode> in the csproj and applied here.
        ApplicationConfiguration.Initialize();

        // DeskInfo.exe --dpi-selftest [report.txt]
        // Simulates 175% → 100% → 175% DPI changes on a window with sample data (no network) and checks the layout.
        if (args.Length > 0 && args[0] == "--dpi-selftest")
            return DpiSelfTest.Run(args.Length > 1 ? args[1] : "dpi-selftest.txt");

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

        // Remove the files a previous self-update replaced (they stay locked until the old process exits).
        _ = Task.Run(Updater.CleanupOldFiles);

        Application.Run(new MainForm(AppSettings.Load()));
        return 0;
    }
}
