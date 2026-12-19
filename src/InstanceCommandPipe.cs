using System.IO.Pipes;
using System.Text;
using System.Text.RegularExpressions;

namespace DeskInfo;

/// <summary>A command line option (<c>--add-repo</c>, <c>--add-program</c>, <c>--del-program</c>) for the running instance.</summary>
internal sealed record InstanceCommand(string Kind, string[] Args)
{
    public const string AddRepository = "add-repo";
    public const string AddProgram = "add-program";
    public const string DeleteProgram = "del-program";

    /// <summary>Checks the option and its arguments, without looking at the processes or settings.</summary>
    public static InstanceCommand? Parse(string[] args) => args switch
    {
        ["--add-repo", var repo] when InstanceCommandPipe.IsValidRepository(repo) => new(AddRepository, [repo]),
        ["--add-program", var name, var pid] when ProgramProcess.IsValidName(name) && TryParsePid(pid, out _) => new(AddProgram, [name, pid]),
        ["--del-program", var pid] when TryParsePid(pid, out _) => new(DeleteProgram, [pid]),
        _ => null,
    };

    public static bool IsCommandOption(string arg) => arg is "--add-repo" or "--add-program" or "--del-program";

    public static bool TryParsePid(string text, out int pid) =>
        int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out pid) && pid > 0;

    public int Pid => int.Parse(Args[^1], System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// Passes command line options from a second DeskInfo process to the running one.
/// Packets: a repository name as [length 1..140][ASCII] (the original format, kept for <c>--add-repo</c>),
/// or any command as [0][length, 2 bytes][UTF-8 fields separated by '\n']. The reply is one byte: 1 done, 0 refused.
/// </summary>
internal static class InstanceCommandPipe
{
    private const int MaxNameLength = 140;
    private const int MaxPayload = 1024;

    public static bool IsValidRepository(string value) =>
        value.Length <= MaxNameLength &&
        Regex.IsMatch(value, @"\A[a-zA-Z0-9]+(?:-[a-zA-Z0-9]+)*/[a-zA-Z0-9_.-]{1,100}\z") &&
        value.IndexOf('/') <= 39 &&
        !value.EndsWith("/.", StringComparison.Ordinal) && !value.EndsWith("/..", StringComparison.Ordinal);

    private static byte[] Encode(InstanceCommand command)
    {
        if (command.Kind == InstanceCommand.AddRepository)
        {
            var repository = command.Args[0];
            var packet = new byte[repository.Length + 1];
            packet[0] = (byte)repository.Length;
            Encoding.ASCII.GetBytes(repository, packet.AsSpan(1));
            return packet;
        }
        var payload = Encoding.UTF8.GetBytes(string.Join('\n', command.Args.Prepend(command.Kind)));
        return [0, (byte)payload.Length, (byte)(payload.Length >> 8), .. payload];
    }

    public static async Task<bool> SendAsync(string pipeName, InstanceCommand command)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
            await pipe.WriteAsync(Encode(command), timeout.Token).ConfigureAwait(false);
            var reply = new byte[1];
            await pipe.ReadExactlyAsync(reply, timeout.Token).ConfigureAwait(false);
            return reply[0] == 1;
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static async Task<InstanceCommand?> ReadAsync(NamedPipeServerStream pipe, CancellationToken token)
    {
        var header = new byte[2];
        await pipe.ReadExactlyAsync(header.AsMemory(0, 1), token).ConfigureAwait(false);
        int length = header[0];
        if (length > 0)
        {
            var name = new byte[length];
            await pipe.ReadExactlyAsync(name, token).ConfigureAwait(false);
            var repository = Encoding.ASCII.GetString(name);
            return IsValidRepository(repository) ? new InstanceCommand(InstanceCommand.AddRepository, [repository]) : null;
        }

        await pipe.ReadExactlyAsync(header, token).ConfigureAwait(false);
        length = header[0] | header[1] << 8;
        if (length == 0 || length > MaxPayload) return null;
        var payload = new byte[length];
        await pipe.ReadExactlyAsync(payload, token).ConfigureAwait(false);
        string text;
        try { text = new UTF8Encoding(false, true).GetString(payload); }
        catch (DecoderFallbackException) { return null; }
        var fields = text.Split('\n');
        // Validate exactly as if the fields came from the command line.
        return InstanceCommand.Parse(["--" + fields[0], .. fields[1..]]);
    }

    /// <param name="execute">Runs the command on the UI thread; returns whether it was done.</param>
    public static async Task ListenAsync(string pipeName, Form form, Func<InstanceCommand, bool> execute, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                await pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var command = await ReadAsync(pipe, timeout.Token).ConfigureAwait(false);
                bool done = command is not null &&
                    await form.InvokeAsync(() => execute(command), timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
                await pipe.WriteAsync(new[] { (byte)(done ? 1 : 0) }, timeout.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException)
            {
                // A disconnected or timed-out sender must not stop the listener.
            }
            catch (InvalidOperationException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
        }
    }
}
