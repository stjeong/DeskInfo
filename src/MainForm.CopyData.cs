using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace DeskInfo;

/// <summary>
/// Lets other programs run <c>--add-program</c> / <c>--del-program</c> by sending WM_COPYDATA to the DeskInfo window.
/// COPYDATASTRUCT.dwData picks the command and lpData holds UTF-8 (or UTF-16LE) JSON:
/// <list type="bullet">
/// <item><see cref="CMD_ADD_PROGRAM"/>: <c>{ "name": "&lt;program_name&gt;", "pid": &lt;process_id&gt; }</c></item>
/// <item><see cref="CMD_DEL_PROGRAM"/>: <c>{ "pid": &lt;process_id&gt; }</c></item>
/// </list>
/// SendMessage returns 1 when the command was done, 0 when it was refused (bad data, no such process, PID not registered).
/// </summary>
public sealed partial class MainForm
{
    internal const int CMD_ADD_PROGRAM = 1;
    internal const int CMD_DEL_PROGRAM = 2;

    private const int WM_COPYDATA = 0x004A;
    private const int MaxCopyDataBytes = 4096;

    [StructLayout(LayoutKind.Sequential)]
    private struct COPYDATASTRUCT
    {
        public IntPtr dwData;
        public int cbData;
        public IntPtr lpData;
    }

    /// <summary>Handles WM_COPYDATA; false for other messages or a dwData that isn't one of the commands.</summary>
    private bool TryHandleCopyData(ref Message m)
    {
        if (m.Msg != WM_COPYDATA || m.LParam == IntPtr.Zero) return false;
        var data = Marshal.PtrToStructure<COPYDATASTRUCT>(m.LParam);
        var kind = (long)data.dwData;
        if (kind is not (CMD_ADD_PROGRAM or CMD_DEL_PROGRAM)) return false;

        var command = data.cbData is > 0 and <= MaxCopyDataBytes && data.lpData != IntPtr.Zero
            ? ParseCopyData(kind, ReadCopyDataText(data.lpData, data.cbData))
            : null;
        m.Result = command is not null && Execute(command) ? 1 : 0;
        return true;
    }

    private static string ReadCopyDataText(IntPtr pointer, int length)
    {
        var bytes = new byte[length];
        Marshal.Copy(pointer, bytes, 0, length);
        // JSON starts with an ASCII character, so a zero second byte means UTF-16LE.
        var text = length >= 2 && bytes[1] == 0 ? Encoding.Unicode.GetString(bytes) : Encoding.UTF8.GetString(bytes);
        return text.TrimEnd('\0').TrimStart('\uFEFF');
    }

    /// <summary>Turns the JSON into the same command the command line option makes, or null when it doesn't fit.</summary>
    internal static InstanceCommand? ParseCopyData(long kind, string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("pid", out var pidElement)
                || pidElement.ValueKind != JsonValueKind.Number
                || !pidElement.TryGetInt32(out var pid) || pid <= 0) return null;
            var pidText = pid.ToString(System.Globalization.CultureInfo.InvariantCulture);

            if (kind == CMD_DEL_PROGRAM) return InstanceCommand.Parse(["--del-program", pidText]);
            if (kind == CMD_ADD_PROGRAM
                && root.TryGetProperty("name", out var nameElement)
                && nameElement.ValueKind == JsonValueKind.String)
                return InstanceCommand.Parse(["--add-program", nameElement.GetString()!, pidText]);
            return null;
        }
        catch (JsonException) { return null; }
    }
}
