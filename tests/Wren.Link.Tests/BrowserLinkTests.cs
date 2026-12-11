using Wren.Emu;

namespace Wren.Link.Tests;

/// <summary>
/// The browser's link: a WebUSB read that times out cannot be cancelled (PatientReader), and the
/// Firmware window lets its Thing go once however many ask (LinkHold).
/// </summary>
public class BrowserLinkTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(100);

    [Fact]
    public async Task AReadThatTimedOutHandsItsTransferToTheNextRead()
    {
        var transfers = new List<(int Length, TaskCompletionSource<byte[]?> Done)>();
        var reader = new PatientReader(length =>
        {
            var done = new TaskCompletionSource<byte[]?>();
            transfers.Add((length, done));
            return done.Task;
        }, Short);

        var ex = await Assert.ThrowsAsync<LinkException>(() => reader.ReadAsync(new byte[8]));
        Assert.Contains("did not answer", ex.Message);
        Assert.True(reader.HasWaitingTransfer);

        // The next command's reply lands in the transfer still waiting: the next read takes it.
        transfers[0].Done.SetResult(new byte[] { 3, 0 });
        var buffer = new byte[2];
        await reader.ReadAsync(buffer);
        Assert.Equal(new byte[] { 3, 0 }, buffer);
        Assert.Single(transfers);
        Assert.False(reader.HasWaitingTransfer);

        // After that, each read starts its own transfer.
        var next = reader.ReadAsync(buffer);
        Assert.Equal(2, transfers.Count);
        transfers[1].Done.SetResult(new byte[] { 5, 6 });
        await next;
        Assert.Equal(new byte[] { 5, 6 }, buffer);
    }

    [Fact]
    public async Task AWaitingTransferTheBrowserDroppedIsPassedOver()
    {
        var transfers = new List<TaskCompletionSource<byte[]?>>();
        var reader = new PatientReader(_ =>
        {
            var done = new TaskCompletionSource<byte[]?>();
            transfers.Add(done);
            return done.Task;
        }, Short);
        await Assert.ThrowsAsync<LinkException>(() => reader.ReadAsync(new byte[8]));
        transfers[0].SetException(new LinkException("The transfer was cancelled."));
        var buffer = new byte[2];
        var read = reader.ReadAsync(buffer);
        Assert.Equal(2, transfers.Count);
        transfers[1].SetResult(new byte[] { 1, 2 });
        await read;
        Assert.Equal(new byte[] { 1, 2 }, buffer);
    }

    [Fact]
    public async Task AStallAndARefusalAreReportedWithTheRead()
    {
        var reader = new PatientReader(_ => Task.FromResult<byte[]?>(null), Short);
        Assert.Equal("reading 2 bytes: the ST-LINK stalled", (await Assert.ThrowsAsync<LinkException>(() => reader.ReadAsync(new byte[2]))).Message);
        reader = new PatientReader(_ => Task.FromException<byte[]?>(new LinkException("NetworkError")), Short);
        Assert.Equal("reading 2 bytes: NetworkError", (await Assert.ThrowsAsync<LinkException>(() => reader.ReadAsync(new byte[2]))).Message);
    }

    [Fact]
    public async Task AReplyInChunksIsGathered()
    {
        var chunks = new Queue<byte[]>(new[] { new byte[] { 1, 2 }, new byte[] { 3, 4, 9 } });
        var reader = new PatientReader(_ => Task.FromResult<byte[]?>(chunks.Dequeue()), Short);
        var buffer = new byte[4];
        await reader.ReadAsync(buffer);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, buffer);
    }

    [Fact]
    public async Task ACloneThatNeverAnswersTheVoltageStillConnectsInTheBrowser()
    {
        var thing = new OledThing();
        var pipe = new WebUsbLikePipe(new FakeStLink(thing.Mcu), Short) { SilentOn = StLink.GetVdd };
        var link = await ThingLink.ConnectAsync(pipe);
        Assert.Contains(link.About, line => line.StartsWith("Target voltage: not measured"));
        link.Link.Delay = _ => Task.CompletedTask;
        await link.Target.ConnectAsync();
        Assert.True(pipe.Fake.Connected);
        Assert.Equal(1, pipe.TransfersHandedOver);
    }

    [Fact]
    public async Task EveryAskerAwaitsTheOneLettingGo()
    {
        var hold = new LinkHold<Probe>();
        var probe = new Probe();
        hold.Take(probe);
        var letGo = new TaskCompletionSource();
        int lettingGo = 0;
        Task LetGo(Probe p)
        {
            lettingGo++;
            return letGo.Task;
        }
        var first = hold.ReleaseAsync(LetGo);
        var second = hold.ReleaseAsync(LetGo);
        Assert.Same(first, second);
        Assert.Null(hold.Link);                        // nothing new starts on it meanwhile
        Assert.True(hold.Releasing);
        await WaitFor(() => lettingGo == 1);
        Assert.False(probe.Disposed);
        letGo.SetResult();
        await first;
        Assert.Equal(1, lettingGo);
        Assert.True(probe.Disposed);
        Assert.False(hold.Releasing);
        Assert.Same(first, hold.ReleaseAsync(LetGo));   // nothing held: the same, finished letting go
    }

    [Fact]
    public async Task LettingGoWaitsForTheJobInHand()
    {
        var hold = new LinkHold<Probe>();
        var probe = new Probe();
        hold.Take(probe);
        var jobGoesOn = new TaskCompletionSource();
        var steps = new List<string>();
        var job = hold.Run(async () =>
        {
            await jobGoesOn.Task;
            steps.Add("job");
        });
        var release = hold.ReleaseAsync(p =>
        {
            steps.Add(p.Disposed ? "let go after dispose" : "let go");
            return Task.CompletedTask;
        });
        await Task.Delay(50);
        Assert.Empty(steps);
        jobGoesOn.SetResult();
        await release;
        Assert.Equal(new[] { "job", "let go" }, steps);
        Assert.True(probe.Disposed);
    }

    [Fact]
    public async Task AFailedLettingGoStillClosesTheLink()
    {
        var hold = new LinkHold<Probe>();
        var probe = new Probe();
        hold.Take(probe);
        await Assert.ThrowsAsync<LinkException>(() => hold.ReleaseAsync(_ => throw new LinkException("gone")));
        Assert.True(probe.Disposed);
    }

    [Fact]
    public async Task ALinkOpenedByAJobInHandIsLetGoWhenTheJobEnds()
    {
        var hold = new LinkHold<Probe>();
        var probe = new Probe();
        var connected = new TaskCompletionSource();
        _ = hold.Run(async () =>
        {
            await connected.Task;
            hold.Take(probe);
        });
        int lettingGo = 0;
        var release = hold.ReleaseAsync(_ =>
        {
            lettingGo++;
            return Task.CompletedTask;
        });
        Assert.False(release.IsCompleted);
        connected.SetResult();
        await release;
        Assert.Equal(1, lettingGo);
        Assert.True(probe.Disposed);
        Assert.Null(hold.Link);
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }

    private sealed class Probe : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    /// <summary>
    /// A FakeStLink reached as WebUSB reaches an ST-LINK: transfers in cannot be cancelled, so a
    /// reply that comes after a read timed out lands in that read's transfer. SilentOn names a
    /// command this ST-LINK never answers (a clone's GET_TARGET_VOLTAGE).
    /// </summary>
    private sealed class WebUsbLikePipe : IUsbPipe
    {
        private readonly PatientReader reader;
        private (int Length, TaskCompletionSource<byte[]?> Done)? waiting;
        private bool silent;

        public WebUsbLikePipe(FakeStLink fake, TimeSpan timeout)
        {
            Fake = fake;
            reader = new PatientReader(StartRead, timeout);
        }

        public FakeStLink Fake { get; }
        public byte? SilentOn { get; set; }
        public int TransfersHandedOver { get; private set; }

        public Task WriteAsync(ReadOnlyMemory<byte> data)
        {
            silent = data.Length == 16 && data.Span[0] == SilentOn;
            if (!silent) Fake.Write(data.Span);
            if (waiting is { } w && Fake.RepliesWaiting > 0)
            {
                waiting = null;
                TransfersHandedOver++;
                w.Done.SetResult(Take(w.Length));
            }
            return Task.CompletedTask;
        }

        public Task ReadAsync(Memory<byte> buffer) => reader.ReadAsync(buffer);

        private Task<byte[]?> StartRead(int length)
        {
            if (Fake.RepliesWaiting > 0) return Task.FromResult<byte[]?>(Take(length));
            var done = new TaskCompletionSource<byte[]?>();
            waiting = (length, done);
            return done.Task;
        }

        private byte[] Take(int length)
        {
            var bytes = new byte[Math.Min(length, Fake.RepliesWaiting)];
            Fake.Read(bytes);
            return bytes;
        }

        public Task ResetAsync() => Task.CompletedTask;    // clearing a halt cancels nothing

        public void Dispose() => Fake.Dispose();
    }
}
