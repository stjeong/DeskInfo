using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DeskInfo;

/// <summary>A program registered with <c>--add-program</c>, shown under "Programs".</summary>
public sealed class ProgramEntry
{
    public string Name { get; set; } = "";
    public int Pid { get; set; }

    /// <summary>Process creation time (FILETIME, UTC). Tells a reused PID apart from the registered process.</summary>
    public long StartTime { get; set; }
}

/// <summary>Process checks and dumps through Win32, so they work without opening the process more than needed.</summary>
internal static class ProgramProcess
{
    public const int MaxNameLength = 100;

    public static bool IsValidName(string name) =>
        name.Length is > 0 and <= MaxNameLength && name.Trim().Length == name.Length && !name.Any(char.IsControl);

    /// <summary>Creation time of a running process, or null if no process has this PID.</summary>
    /// <exception cref="Win32Exception">The process exists but cannot be queried (e.g. a protected process).</exception>
    public static long? GetStartTime(int pid)
    {
        using var process = OpenProcess(ProcessQueryLimitedInformation | Synchronize, false, pid);
        if (process.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            if (error == ErrorInvalidParameter) return null;
            throw new Win32Exception(error);
        }
        if (WaitForSingleObject(process, 0) == WaitObject0) return null; // exited, but a handle keeps it around
        return GetProcessTimes(process, out long created, out _, out _, out _) ? created : throw new Win32Exception();
    }

    /// <summary>False only when the registered process is known to be gone: no such PID, it exited, or the PID was reused.</summary>
    public static bool IsRunning(ProgramEntry entry)
    {
        try { return GetStartTime(entry.Pid) is long start && start == entry.StartTime; }
        catch (Win32Exception) { return true; } // can't tell; keep it listed
    }

    /// <summary>Restores the window if minimized and makes it the foreground window. False if there is none.</summary>
    public static bool BringToFront(IntPtr window)
    {
        if (window == IntPtr.Zero || !IsWindow(window)) return false;
        if (IsIconic(window)) ShowWindow(window, SwRestore);
        // Allowed: DeskInfo is the foreground process while its button is being clicked.
        return SetForegroundWindow(window);
    }

    private const int SwRestore = 9;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);

    private static readonly Lock DumpLock = new(); // dbghelp is single-threaded

    /// <summary>Command line option of the child process that writes a dump: <c>--write-dump PID STARTTIME PATH</c>.</summary>
    public const string DumpOption = "--write-dump";

    /// <summary>
    /// Writes a full memory dump of the process and returns the file path. Blocks until the dump is written.
    /// The dump is written by a child DeskInfo process (<see cref="DumpOption"/>) that exits afterwards: dbghelp keeps
    /// files of the dumped process open (e.g. the mscordaccore.dll of a .NET program, which then can't be replaced or
    /// deleted) until the process that called MiniDumpWriteDump exits.
    /// </summary>
    public static string WriteDump(ProgramEntry entry, string folder)
    {
        Directory.CreateDirectory(folder);
        var safeName = string.Concat(entry.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var path = Path.Combine(folder, $"{safeName}_{entry.Pid}_{DateTime.Now:yyyyMMdd_HHmmss}.dmp");

        var start = new ProcessStartInfo(Environment.ProcessPath ?? throw new InvalidOperationException("DeskInfo.exe의 경로를 알 수 없습니다."))
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8,
        };
        start.ArgumentList.Add(DumpOption);
        start.ArgumentList.Add(entry.Pid.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add(entry.StartTime.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add(path);
        using var child = Process.Start(start) ?? throw new InvalidOperationException("덤프 프로세스를 시작하지 못했습니다.");
        var error = child.StandardError.ReadToEnd().Trim();
        child.WaitForExit();
        if (child.ExitCode != 0)
            throw new InvalidOperationException(error.Length > 0 ? error : $"덤프 프로세스가 실패했습니다 (종료 코드 {child.ExitCode}).");
        return path;
    }

    /// <summary>
    /// <c>DeskInfo.exe --write-dump PID STARTTIME PATH</c> (the child process of <see cref="WriteDump"/>).
    /// Returns 0 when the dump was written; otherwise writes the reason to stderr (UTF-8) and returns 1, or 2 for bad arguments.
    /// </summary>
    public static int RunDumpCommand(string[] args)
    {
        if (args is not [DumpOption, var pidText, var startText, var path] ||
            !int.TryParse(pidText, NumberStyles.None, CultureInfo.InvariantCulture, out int pid) || pid <= 0 ||
            !long.TryParse(startText, NumberStyles.None, CultureInfo.InvariantCulture, out long startTime) ||
            !Path.IsPathFullyQualified(path))
            return 2;
        try
        {
            WriteDumpFile(pid, startTime, path);
            return 0;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            try
            {
                using var stderr = Console.OpenStandardError();
                stderr.Write(Encoding.UTF8.GetBytes(ex.Message));
            }
            catch (IOException) { }
            return 1;
        }
    }

    /// <summary>Writes a full memory dump of the process to <paramref name="path"/> (a new file), in this process.</summary>
    private static void WriteDumpFile(int pid, long startTime, string path)
    {
        using var process = OpenProcess(ProcessQueryInformation | ProcessVmRead | ProcessDupHandle, false, pid);
        if (process.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            throw error == ErrorInvalidParameter ? new InvalidOperationException("프로세스가 종료되었습니다.") : new Win32Exception(error);
        }
        if (!GetProcessTimes(process, out long created, out _, out _, out _) || created != startTime)
            throw new InvalidOperationException("프로세스가 종료되었습니다.");

        bool written = false;
        try
        {
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            lock (DumpLock)
            {
                if (!MiniDumpWriteDump(process, pid, file.SafeFileHandle, DumpType, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero))
                    throw new Win32Exception(Marshal.GetLastWin32Error()); // an HRESULT here; FormatMessage reads both
            }
            written = true;
        }
        finally
        {
            if (!written) try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // Full memory with handles, threads and unloaded modules: what WinDbg / Visual Studio need for a full analysis.
    private const int DumpType = 0x2 /* FullMemory */ | 0x4 /* HandleData */ | 0x20 /* UnloadedModules */ |
                                 0x800 /* FullMemoryInfo */ | 0x1000 /* ThreadInfo */;

    private const int ProcessDupHandle = 0x0040;
    private const int ProcessQueryInformation = 0x0400;
    private const int ProcessVmRead = 0x0010;
    private const int ProcessQueryLimitedInformation = 0x1000;
    private const int Synchronize = 0x00100000;
    private const int ErrorInvalidParameter = 87;
    private const uint WaitObject0 = 0;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(int access, bool inherit, int pid);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long creation, out long exit, out long kernel, out long user);

    [DllImport("dbghelp.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MiniDumpWriteDump(SafeProcessHandle process, int pid, SafeFileHandle file, int type,
        IntPtr exceptionParam, IntPtr userStreamParam, IntPtr callbackParam);
}

/// <summary>
/// Checks the registered processes every 5 seconds on its own thread and reports the ones that are gone.
/// The list it checks is replaced as a whole by the UI thread, so the two threads never share a mutable list.
/// </summary>
internal sealed class ProgramWatcher : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    private readonly Thread _thread;
    private readonly ManualResetEventSlim _stop = new();
    private readonly Action<ProgramEntry[]> _exited;
    private volatile ProgramEntry[] _watched = [];

    /// <param name="exited">Called on the watcher thread with the processes that ended.</param>
    public ProgramWatcher(Action<ProgramEntry[]> exited)
    {
        _exited = exited;
        _thread = new Thread(Run) { IsBackground = true, Name = "DeskInfo program watcher" };
    }

    public void Start() => _thread.Start();

    public void Watch(IEnumerable<ProgramEntry> entries) => _watched = entries.ToArray();

    private void Run()
    {
        do
        {
            var gone = _watched.Where(e => !ProgramProcess.IsRunning(e)).ToArray();
            if (gone.Length > 0 && !_stop.IsSet) _exited(gone);
        }
        while (!_stop.Wait(Interval));
    }

    public void Dispose()
    {
        _stop.Set();
        if (_thread.IsAlive) _thread.Join();
        _stop.Dispose();
    }
}
