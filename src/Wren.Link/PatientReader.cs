namespace Wren.Link;

/// <summary>
/// Reads an ST-LINK's IN endpoint where a transfer cannot be cancelled (the browser's WebUSB):
/// a read that times out stays waiting on the endpoint, and the reply to the next command would
/// land in it. So the next read takes that waiting transfer instead of starting another, and
/// replies stay in step with commands. A waiting transfer that the browser drops (a pipe reset,
/// say) is passed over and a fresh one started.
/// </summary>
public sealed class PatientReader
{
    private readonly Func<int, Task<byte[]?>> start;
    private Task<byte[]?>? waiting;

    /// <param name="start">
    /// Starts a transfer of up to the given number of bytes: the bytes, or null when the
    /// ST-LINK stalled. A transfer the browser refuses fails with a LinkException.
    /// </param>
    /// <param name="timeout">How long a transfer may take before the ST-LINK counts as silent.</param>
    public PatientReader(Func<int, Task<byte[]?>> start, TimeSpan timeout)
    {
        this.start = start;
        Timeout = timeout;
    }

    public TimeSpan Timeout { get; }

    /// <summary>A transfer timed out and still waits on the endpoint for the next reply.</summary>
    public bool HasWaitingTransfer => waiting != null;

    /// <summary>Reads exactly buffer.Length bytes; a chunk longer than what is left is cut short.</summary>
    public async Task ReadAsync(Memory<byte> buffer)
    {
        string what = $"reading {buffer.Length} bytes";
        int done = 0;
        while (done < buffer.Length)
        {
            bool handedOver = waiting != null;
            var transfer = waiting ?? start(buffer.Length - done);
            waiting = transfer;
            if (await Task.WhenAny(transfer, Task.Delay(Timeout)) != transfer)
                throw new LinkException($"{what}: the ST-LINK did not answer within {Timeout.TotalSeconds:0.#} s (unplugged?)");
            waiting = null;
            byte[]? chunk;
            try
            {
                chunk = await transfer;
            }
            catch (LinkException) when (handedOver)
            {
                continue;                                  // the abandoned transfer was dropped: start a fresh one
            }
            catch (LinkException ex)
            {
                throw new LinkException($"{what}: {ex.Message}", ex);
            }
            if (chunk == null) throw new LinkException($"{what}: the ST-LINK stalled");
            if (chunk.Length == 0) throw new LinkException($"{what}: the ST-LINK sent nothing");
            int take = Math.Min(chunk.Length, buffer.Length - done);
            chunk.AsMemory(0, take).CopyTo(buffer[done..]);
            done += take;
        }
    }
}
