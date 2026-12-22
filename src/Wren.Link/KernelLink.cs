using Wren.Script;

namespace Wren.Link;

/// <summary>What a Wren kernel's serial port says about itself (H).</summary>
public sealed record KernelHello(int KernelVersion, Board Board, byte DebugFlags, int Fault, KernelInfo? Info)
{
    /// <summary>The program is stopped, waiting for g or t.</summary>
    public bool Stopped => (DebugFlags & 0x08) != 0;
}

/// <summary>
/// What a Wren 24 holds, read over its serial port: how many of its kernel's flash blocks
/// differ from the kernel this Wren installs (0: the same build), and its program's length.
/// </summary>
public sealed record KernelStatus(KernelHello Hello, int KernelBlocksDiffering, int ProgramLength);

/// <summary>
/// Wren 24's kernel over its serial port (firmware/kernel/Serial.inc, docs/Wren24.md): one
/// frame at a time, each answered. A frame is a command, a length, the payload and a
/// checksum. The kernel's own frames, R (it is starting) and B (the program stopped), can
/// come at any time; they are kept in <see cref="Notices"/>. A frame not answered is sent
/// again after putting the kernel back in step (three zero bytes, answered "!" 2).
/// </summary>
public sealed class KernelLink : IDisposable
{
    public const int FrameMax = 16;
    public const int ReadMax = 128;
    public const int ReservedBlocks = 12;

    private readonly IKernelPort port;
    private readonly List<byte> received = new();
    private readonly byte[] buffer = new byte[512];

    public KernelLink(IKernelPort port) => this.port = port;

    public IKernelPort Port => port;

    /// <summary>How long a frame waits for its answer, in milliseconds.</summary>
    public int AnswerTimeout { get; set; } = 250;

    /// <summary>The kernel's R and B frames, oldest first.</summary>
    public Queue<(char Cmd, byte[] Payload)> Notices { get; } = new();

    /// <summary>Messages for the user as the work goes.</summary>
    public event Action<string>? Progress;

    private void Say(string message) => Progress?.Invoke(message);

    // ---- Frames ----

    public static byte[] Frame(char cmd, ReadOnlySpan<byte> payload)
    {
        if (payload.Length > FrameMax) throw new ArgumentException($"A frame carries at most {FrameMax} bytes", nameof(payload));
        var f = new byte[payload.Length + 3];
        f[0] = (byte)cmd;
        f[1] = (byte)payload.Length;
        payload.CopyTo(f.AsSpan(2));
        int sum = 0;
        for (int i = 0; i < f.Length - 1; i++) sum += f[i];
        f[^1] = (byte)sum;
        return f;
    }

    /// <summary>The next frame from the kernel within the time, or null. A frame with a bad checksum is dropped.</summary>
    public (char Cmd, byte[] Payload)? Receive(int timeoutMs)
    {
        var started = port.Milliseconds;
        while (true)
        {
            if (received.Count >= 2 && received.Count >= received[1] + 3)
            {
                int length = received[1];
                byte[] frame = received.Take(length + 3).ToArray();
                received.RemoveRange(0, length + 3);
                int sum = 0;
                for (int i = 0; i < length + 2; i++) sum += frame[i];
                if ((byte)sum == frame[^1]) return ((char)frame[0], frame.Skip(2).Take(length).ToArray());
                received.Clear();                 // out of step: what follows is not a frame
                continue;
            }
            int left = timeoutMs - (int)(port.Milliseconds - started);
            int n = port.Read(buffer, Math.Max(0, Math.Min(left, timeoutMs)));
            if (n > 0) received.AddRange(buffer.Take(n));
            else if (left <= 0 || timeoutMs == 0) return null;
        }
    }

    /// <summary>The next R or B: one already kept, else the next to come within the time.</summary>
    public (char Cmd, byte[] Payload)? NextNotice(int timeoutMs)
    {
        if (Notices.Count > 0) return Notices.Dequeue();
        var f = Receive(timeoutMs);
        return f is { Cmd: 'R' or 'B' } ? f : null;
    }

    /// <summary>Sends a frame and returns its answer's payload: tried three times, then a LinkException.</summary>
    public byte[] Ask(char cmd, ReadOnlySpan<byte> payload = default)
    {
        byte[] frame = Frame(cmd, payload);
        bool wrongLength = false;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (attempt > 0) Resync();
            port.Write(frame);
            while (Receive(AnswerTimeout) is { } answer)
            {
                if (answer.Cmd is 'R' or 'B')
                {
                    Notices.Enqueue(answer);
                    continue;
                }
                if (answer.Cmd == cmd) return answer.Payload;
                if (answer.Cmd == '!' && answer.Payload.Length == 1)
                {
                    if (answer.Payload[0] == 4) throw new LinkException("Wren 24 refused the write: those blocks hold its kernel.");
                    wrongLength = answer.Payload[0] == 3;
                    break;                        // a lost byte, which can look like a wrong length too: try again
                }
            }
        }
        if (wrongLength) throw new LinkException($"Wren 24 refused the frame {cmd}: wrong length.");
        throw new LinkException($"Wren 24 does not answer on {port.Name}: is it plugged in, and running Wren's Wren 24 kernel?");
    }

    /// <summary>Puts the kernel back in step: zero frames until one is answered "!" 2.</summary>
    public void Resync()
    {
        received.Clear();
        for (int i = 0; i < 6; i++)
        {
            port.Write(new byte[3]);
            while (Receive(AnswerTimeout) is { } f)
            {
                if (f.Cmd is 'R' or 'B') Notices.Enqueue(f);
                else if (f.Cmd == '!' && f.Payload.Length == 1 && f.Payload[0] == 2) return;
            }
        }
    }

    // ---- Memory ----

    public KernelHello Hello()
    {
        byte[] h = Ask('H');
        if (h.Length < 20) throw new LinkException("Wren 24's kernel answered hello with too few bytes.");
        return new KernelHello(h[0], (Board)h[1], h[2], h[3], KernelInfo.Parse(h.Skip(4).ToArray()));
    }

    public byte[] Read(int address, int length)
    {
        var result = new byte[length];
        for (int done = 0; done < length;)
        {
            int n = Math.Min(ReadMax, length - done);
            int a = address + done;
            byte[] part = Ask('r', new[] { (byte)(a >> 8), (byte)a, (byte)n });
            if (part.Length != n) throw new LinkException($"Wren 24 answered {part.Length} bytes for {n}.");
            part.CopyTo(result, done);
            done += n;
        }
        return result;
    }

    /// <summary>
    /// Writes bytes: RAM and registers 14 at a time; EEPROM and flash as 4-byte words where
    /// they line up (each word is one programming cycle), the ragged ends byte by byte.
    /// </summary>
    public void Write(int address, ReadOnlySpan<byte> data)
    {
        bool nvm = address >= 0x8000 || (address >= 0x4000 && address < 0x4800);
        int done = 0;
        while (done < data.Length)
        {
            int a = address + done;
            int n = nvm ? ((a & 3) == 0 && data.Length - done >= 4 ? 4 : 1) : Math.Min(FrameMax - 2, data.Length - done);
            var payload = new byte[n + 2];
            payload[0] = (byte)(a >> 8);
            payload[1] = (byte)a;
            data.Slice(done, n).CopyTo(payload.AsSpan(2));
            Ask('w', payload);
            done += n;
        }
    }

    // ---- Running ----

    public void SetBreakpoints(IEnumerable<int> programAddresses)
    {
        var list = programAddresses.Take(8).ToList();
        var payload = new byte[list.Count * 2];
        for (int i = 0; i < list.Count; i++)
        {
            payload[2 * i] = (byte)(list[i] >> 8);
            payload[2 * i + 1] = (byte)list[i];
        }
        Ask('b', payload);
    }

    public void Stop() => Ask('s');
    public void Step() => Ask('t');
    public void Go() => Ask('g');

    /// <summary>
    /// Resets the chip with a DTR pulse and waits for the kernel's R. The kernel then answers
    /// for 100 ms before it starts the program: then is the time for <paramref name="before"/>
    /// (a stop, breakpoints). False when no R came.
    /// </summary>
    public bool Reset(Action? before = null)
    {
        Notices.Clear();
        received.Clear();
        port.PulseReset();
        var started = port.Milliseconds;
        while (port.Milliseconds - started < 1000)
        {
            var f = Receive(100);
            if (f is { Cmd: 'R' })
            {
                before?.Invoke();
                return true;
            }
        }
        return false;
    }

    // ---- Programs ----

    public KernelInfo? ReadInfo() => Hello().Info;

    public byte[] ReadFat() => Read(ProgramStore.FatAddress, ProgramStore.FatSize);

    /// <summary>Wren 24's store: the OLED board's, its first 12 blocks the kernel's.</summary>
    public static StoreLayout Store => StoreLayout.For(Board.Wren24);

    /// <summary>
    /// How many of the kernel's 64-byte flash blocks the board holds differently from the kernel
    /// this Wren installs; 0 when it is the same build. Two builds can share a version number, so
    /// the bytes are compared: about 7 KB, under a second. Reads only.
    /// </summary>
    public int KernelBlocksDiffering(Kernel kernel) => KernelBlocksDiffering(kernel, Hello());

    private int KernelBlocksDiffering(Kernel kernel, KernelHello hello)
    {
        var image = KernelInfo.ForEeprom(kernel.Image, hello.Info?.EepromSize ?? 128);
        const int block = ProgramStore.BlockSize;
        int differing = 0;
        foreach (var group in image.Bytes.Where(kv => kv.Key >= 0x8000).GroupBy(kv => kv.Key / ReadMax * ReadMax).OrderBy(g => g.Key))
        {
            byte[] held = Read(group.Key, ReadMax);
            differing += group.GroupBy(kv => kv.Key / block).Count(b => b.Any(kv => held[kv.Key - group.Key] != kv.Value));
        }
        return differing;
    }

    /// <summary>
    /// Says so when the board's kernel is not the build this Wren installs, before a program is
    /// started on it. Only a warning: a kernel of the same version runs this Wren's programs.
    /// </summary>
    public void WarnIfAnotherBuild(Kernel kernel)
    {
        int differing = KernelBlocksDiffering(kernel);
        if (differing > 0)
            Say($"Warning: Wren 24's kernel is from another build of Wren ({differing} block{(differing == 1 ? "" : "s")} differ). " +
                "Install it again over SWIM with Tools → Firmware….");
    }

    /// <summary>What the board holds, for the Firmware window. The program runs on meanwhile. Reads only.</summary>
    public KernelStatus ReadStatus(Kernel kernel)
    {
        var hello = Hello();
        byte[] fat = ReadFat();
        bool program = Store.IsFormatted(fat) && fat[1] != ProgramStore.FreeBlock;
        return new KernelStatus(hello, KernelBlocksDiffering(kernel, hello), program ? (fat[2] << 8) | fat[3] : 0);
    }

    /// <summary>The store's wear as the kernel's program table records it, and the program's bytes. Reads only.</summary>
    public StoreWear ReadWear()
    {
        byte[] fat = ReadFat();
        bool formatted = Store.IsFormatted(fat);
        var blocks = Store.ProgramBlocks(fat);
        int length = formatted && fat[1] != ProgramStore.FreeBlock ? (fat[2] << 8) | fat[3] : 0;
        var program = new List<byte>();
        foreach (int block in blocks)
        {
            if (program.Count >= length) break;
            program.AddRange(Read(Store.BlockAddress(block), ProgramStore.BlockSize));
        }
        return new StoreWear(
            Store.WriteCounts(fat),
            blocks,
            formatted ? (fat[6] << 8) | fat[7] : 0,
            length,
            Store.StoreAddress,
            formatted ? fat[Store.InstallsOffset] : -1,
            program.Take(length).ToArray(),
            Board.Wren24);
    }

    /// <summary>True when the kernel's store already holds exactly this program.</summary>
    public bool HoldsProgram(byte[] program)
    {
        byte[] fat = ReadFat();
        if (!Store.IsFormatted(fat) || fat[1] == ProgramStore.FreeBlock || ((fat[2] << 8) | fat[3]) != program.Length) return false;
        var blocks = Store.ProgramBlocks(fat);
        if (blocks.Count * ProgramStore.BlockSize < program.Length) return false;
        for (int i = 0; i * ProgramStore.BlockSize < program.Length; i++)
        {
            int n = Math.Min(ProgramStore.BlockSize, program.Length - i * ProgramStore.BlockSize);
            byte[] held = Read(Store.BlockAddress(blocks[i]), n);
            if (!held.AsSpan().SequenceEqual(program.AsSpan(i * ProgramStore.BlockSize, n))) return false;
        }
        return true;
    }

    /// <summary>
    /// Uploads a program: the program parked (a stop, and vm_fault set, so no handler runs
    /// while its flash changes), the blocks written around the kernel's 12, the FAT last, all
    /// read back. The chip is not reset: the caller does that.
    /// </summary>
    public void UploadProgram(byte[] program, int vmFaultAddress)
    {
        var hello = Hello();
        if (hello.Info?.Layout != Store)
            throw new LinkException("Wren 24's kernel is older than this Wren's: install it again over SWIM.");
        Stop();
        Write(vmFaultAddress, new byte[] { 0xFF });
        byte[] fat = ReadFat();
        byte[] store = Read(Store.StoreAddress, Store.Blocks * ProgramStore.BlockSize);
        var upload = Store.Plan(fat, program, store, ReservedBlocks);
        foreach (var (block, data) in upload.BlockWrites)
        {
            int address = Store.BlockAddress(block);
            Say($"Program block {block} at ${address:X4}");
            Write(address, data);
        }
        Write(ProgramStore.FatAddress, upload.Fat);
        foreach (var (block, data) in upload.BlockWrites)
        {
            if (!Read(Store.BlockAddress(block), data.Length).AsSpan().SequenceEqual(data))
                throw new LinkException($"Program block {block} did not read back as written.");
        }
        if (!ReadFat().AsSpan().SequenceEqual(upload.Fat)) throw new LinkException("The program table did not read back as written.");
        Say(upload.Reused == 0
            ? $"Uploaded {program.Length} bytes in {upload.BlockWrites.Count} blocks"
            : $"Uploaded {program.Length} bytes: {upload.BlockWrites.Count} written, {upload.Reused} already in the store");
    }

    /// <summary>Uploads unless the program is already there. True when it uploaded.</summary>
    public bool UploadIfChanged(byte[] program, int vmFaultAddress)
    {
        if (HoldsProgram(program))
        {
            Say("Wren 24 already holds this program: nothing uploaded, no flash written.");
            return false;
        }
        UploadProgram(program, vmFaultAddress);
        return true;
    }

    public void Dispose() => port.Dispose();
}
