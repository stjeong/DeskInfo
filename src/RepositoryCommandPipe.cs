using System.IO.Pipes;
using System.Text;
using System.Text.RegularExpressions;

namespace DeskInfo;

internal static class RepositoryCommandPipe
{
    private const int MaxNameLength = 140;

    public static bool IsValidRepository(string value) =>
        value.Length <= MaxNameLength &&
        Regex.IsMatch(value, @"\A[a-zA-Z0-9]+(?:-[a-zA-Z0-9]+)*/[a-zA-Z0-9_.-]{1,100}\z") &&
        value.IndexOf('/') <= 39 &&
        !value.EndsWith("/.", StringComparison.Ordinal) && !value.EndsWith("/..", StringComparison.Ordinal);

    public static async Task<bool> SendAsync(string pipeName, string repository)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
            var packet = new byte[repository.Length + 1];
            packet[0] = (byte)repository.Length;
            Encoding.ASCII.GetBytes(repository, packet.AsSpan(1));
            await pipe.WriteAsync(packet, timeout.Token).ConfigureAwait(false);
            await pipe.ReadExactlyAsync(packet.AsMemory(0, 1), timeout.Token).ConfigureAwait(false);
            return packet[0] == 1;
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static async Task ListenAsync(string pipeName, MainForm form, CancellationToken cancellationToken)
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
                var packet = new byte[MaxNameLength];
                await pipe.ReadExactlyAsync(packet.AsMemory(0, 1), timeout.Token).ConfigureAwait(false);
                int length = packet[0];
                if (length == 0 || length > packet.Length) continue;
                await pipe.ReadExactlyAsync(packet.AsMemory(0, length), timeout.Token).ConfigureAwait(false);
                var repository = Encoding.ASCII.GetString(packet, 0, length);
                if (!IsValidRepository(repository)) continue;
                await form.InvokeAsync(() => form.AddGitHubRepository(repository), timeout.Token)
                    .WaitAsync(timeout.Token).ConfigureAwait(false);
                packet[0] = 1;
                await pipe.WriteAsync(packet.AsMemory(0, 1), timeout.Token).ConfigureAwait(false);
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
