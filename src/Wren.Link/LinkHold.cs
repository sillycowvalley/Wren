namespace Wren.Link;

/// <summary>
/// A window's hold on one open link (the Firmware window's on a Thing): jobs on it are tracked,
/// and letting it go happens once, after the job in hand, however many ask (Disconnect twice,
/// closing the window, the main window taking the programmer). Every asker gets the same task,
/// and the link is gone from <see cref="Link"/> as soon as the letting go starts, so nothing new
/// starts on it. The letting go needs no UI thread, so a host closing down can wait for it.
/// </summary>
public sealed class LinkHold<T> where T : class, IDisposable
{
    private readonly object gate = new();
    private T? link;
    private Task job = Task.CompletedTask;
    private Task release = Task.CompletedTask;

    /// <summary>The link held, or null.</summary>
    public T? Link
    {
        get { lock (gate) return link; }
    }

    /// <summary>A letting go is under way.</summary>
    public bool Releasing
    {
        get { lock (gate) return !release.IsCompleted; }
    }

    /// <summary>The letting go last started (complete when there was none).</summary>
    public Task Release
    {
        get { lock (gate) return release; }
    }

    /// <summary>Holds a newly opened link.</summary>
    public void Take(T opened)
    {
        lock (gate)
        {
            if (link != null) throw new InvalidOperationException("A link is held already");
            link = opened;
        }
    }

    /// <summary>Runs a job off the caller's thread; a letting go asked for meanwhile waits for it.</summary>
    public Task Run(Func<Task> work)
    {
        var task = Task.Run(work);
        lock (gate) job = task;
        return task;
    }

    /// <summary>
    /// Lets the link go: once the job in hand has ended, letGo runs on the link (starting the
    /// Thing, say), then the link is disposed whatever letGo met. Asked again while that runs, or
    /// with no link held and no job in hand, it returns the letting go already started.
    /// </summary>
    public Task ReleaseAsync(Func<T, Task> letGo)
    {
        lock (gate)
        {
            if (link == null)
            {
                // A job in hand may yet open one (Connect): it is let go once the job ends.
                if (!release.IsCompleted || job.IsCompleted) return release;
                release = ReleaseAfterJobAsync(job, letGo);
                return release;
            }
            var held = link;
            link = null;
            release = LetGoAsync(held, job, letGo);
            return release;
        }
    }

    /// <summary>Drops the link without letting it go first (its programmer was unplugged).</summary>
    public void Forget()
    {
        T? held;
        lock (gate)
        {
            held = link;
            link = null;
        }
        held?.Dispose();
    }

    private async Task ReleaseAfterJobAsync(Task inHand, Func<T, Task> letGo)
    {
        await Ended(inHand).ConfigureAwait(false);
        T? held;
        lock (gate)
        {
            held = link;
            link = null;
        }
        if (held != null) await LetGoAsync(held, Task.CompletedTask, letGo).ConfigureAwait(false);
    }

    /// <summary>A job's end, whatever it met: its own failure was reported by whoever ran it.</summary>
    private static async Task Ended(Task inHand)
    {
        try
        {
            await inHand.ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private static async Task LetGoAsync(T held, Task inHand, Func<T, Task> letGo)
    {
        try
        {
            await Ended(inHand).ConfigureAwait(false);
            await Task.Run(() => letGo(held)).ConfigureAwait(false);
        }
        finally
        {
            held.Dispose();
        }
    }
}
