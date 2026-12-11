using Wren.Emu;
using Wren.Link;

namespace Wren.Link.Tests;

/// <summary>
/// An ST-LINK V2 in software: it takes the same USB packets and answers them by reading
/// and writing an emulated chip through its debug path, as SWIM does with the CPU stalled.
/// </summary>
public sealed class FakeStLink : IUsbPipe
{
    private readonly Queue<byte> replies = new();
    private byte[] readBuffer = Array.Empty<byte>();
    private int pendingAddress;
    private int pendingBytes;
    private byte swimCsr;

    public FakeStLink(Stm8Device device) => Device = device;

    public Stm8Device Device { get; }
    public byte Mode { get; private set; } = StLink.ModeDfu;
    public bool HighSpeed { get; private set; }
    public bool Connected { get; private set; }

    /// <summary>READSTATUS answers busy this many times before each OK, to exercise the polling.</summary>
    public int BusyPolls { get; set; }

    /// <summary>When set, READSTATUS answers this error (e.g. no response from the target).</summary>
    public byte? StatusError { get; set; }

    public List<string> Log { get; } = new();

    /// <summary>A clone that stalls GET_TARGET_VOLTAGE in every mode, not just DFU.</summary>
    public bool VoltageStalls { get; set; }

    /// <summary>When set, the command with this first byte stalls its reply.</summary>
    public byte? StallOn { get; set; }

    /// <summary>
    /// The IN pipe is stalled, as a real ST-LINK leaves it after a command it will not
    /// answer: every transfer fails until the pipes are reset.
    /// </summary>
    public bool Stalled { get; private set; }

    /// <summary>Reply bytes waiting to be read.</summary>
    public int RepliesWaiting => replies.Count;

    public int Resets { get; private set; }
    public bool Disposed { get; private set; }

    private const string StallMessage = "A device attached to the system is not functioning. (Win32 error 31)";

    private int busyLeft;
    private bool resetHeld;
    private bool noResponse;
    private int noResponseLeft;

    /// <summary>
    /// After an SRST that keeps SWIM, READSTATUS answers no response this many times before
    /// OK, while the chip resets. After one with SWIM_CSR.RST set, SWIM resets with the chip
    /// and the SRST is never acknowledged. Both as a real ST-LINK V2 shows them.
    /// </summary>
    public int ResetNoResponsePolls { get; set; } = 2;

    /// <summary>An SRST that keeps SWIM also clears SWIM_CSR's HS bit: the chip comes back at low speed.</summary>
    public bool ResetDropsHighSpeed { get; set; }

    /// <summary>After an SRST that keeps SWIM, the chip never answers again (a dead Thing).</summary>
    public bool SilentAfterReset { get; set; }

    private bool silent;

    public Task WriteAsync(ReadOnlyMemory<byte> data)
    {
        Write(data.Span);
        return Task.CompletedTask;
    }

    public Task ReadAsync(Memory<byte> buffer)
    {
        Read(buffer.Span);
        return Task.CompletedTask;
    }

    public Task ResetAsync()
    {
        Reset();
        return Task.CompletedTask;
    }

    public void Write(ReadOnlySpan<byte> data)
    {
        if (Stalled) throw new LinkException($"writing {data.Length} bytes to pipe 02: {StallMessage}");
        if (pendingBytes > 0)
        {
            // The rest of a WRITEMEM's data, after its command packet.
            foreach (byte b in data)
            {
                if (pendingAddress >= 0) WriteTarget(pendingAddress++, b);
                pendingBytes--;
            }
            return;
        }
        if (data.Length != 16) throw new InvalidOperationException($"A command packet is 16 bytes, not {data.Length}");
        Command(data.ToArray());
    }

    public void Read(Span<byte> buffer)
    {
        if (Stalled) throw new LinkException($"reading {buffer.Length} bytes from pipe 81: {StallMessage}");
        if (replies.Count < buffer.Length) throw new InvalidOperationException($"Read {buffer.Length} bytes, but only {replies.Count} are waiting");
        for (int i = 0; i < buffer.Length; i++) buffer[i] = replies.Dequeue();
    }

    public void Reset()
    {
        Resets++;
        Stalled = false;
        replies.Clear();
    }

    public void Dispose() => Disposed = true;

    private void Reply(params byte[] bytes)
    {
        foreach (byte b in bytes) replies.Enqueue(b);
    }

    private void Command(byte[] c)
    {
        if (c[0] == StallOn)
        {
            Stalled = true;
            return;
        }
        switch (c[0])
        {
            case StLink.GetVersion:
            {
                int v = (2 << 12) | (37 << 6) | 7;
                Reply((byte)(v >> 8), (byte)v, 0x83, 0x04, 0x48, 0x37);
                return;
            }
            case StLink.GetVdd: // 3.3 V: 2 x 1.2 V x 1375 / 1000
                if (Mode == StLink.ModeDfu || VoltageStalls)
                {
                    Stalled = true; // a real ST-LINK in DFU mode stalls this reply
                    return;
                }
                Reply(BitConverter.GetBytes(1000u).Concat(BitConverter.GetBytes(1375u)).ToArray());
                return;
            case StLink.GetCurrentMode:
                Reply(Mode, 0);
                return;
            case StLink.Dfu when c[1] == StLink.DfuExit:
            case StLink.Debug when c[1] == StLink.DebugExit:
                Mode = StLink.ModeMass;
                return;
            case StLink.Swim:
                Swim(c);
                return;
        }
        throw new InvalidOperationException($"Unknown command {c[0]:X2} {c[1]:X2}");
    }

    private void Swim(byte[] c)
    {
        Log.Add($"SWIM {c[1]:X2}");
        if (c[1] != StLink.SwimReadStatus && c[1] != StLink.SwimReadBuf) { noResponse = silent; noResponseLeft = 0; }
        if ((c[1] is StLink.SwimWriteMem or StLink.SwimReadMem or StLink.SwimGenRst) && Connected
            && HighSpeed != ((swimCsr & 0x10) != 0))
        {
            // The chip and the ST-LINK disagree on SWIM's speed (SWIM_CSR's HS bit against
            // SWIM_SPEED): the chip hears nothing it can decode and never answers, and the
            // real ST-LINK reports no response. A WRITEMEM's data packet is swallowed.
            noResponse = true;
            if (c[1] == StLink.SwimWriteMem) pendingBytes = Math.Max(0, ((c[2] << 8) | c[3]) - 8);
            pendingAddress = -1;
            busyLeft = 0;
            return;
        }
        switch (c[1])
        {
            case StLink.SwimEnter:                // a fresh SWIM session starts at low speed
                Mode = StLink.ModeSwim;
                HighSpeed = false;
                return;
            case StLink.SwimExit:
                Mode = StLink.ModeDfu;
                HighSpeed = false;
                Connected = false;
                return;
            case StLink.SwimReadBufSize:
                Reply(0x00, 0x18); // 6144
                return;
            case StLink.SwimReadCap:
                Reply(new byte[8]);
                return;
            case StLink.SwimReadStatus:
                if (StatusError is byte error) Reply(error, 0, 0, 0);
                else if (noResponse) Reply(StLink.StatusNoResponse, 0, 0, 0);
                else if (noResponseLeft > 0) { noResponseLeft--; Reply(StLink.StatusNoResponse, 0, 0, 0); }
                else if (busyLeft > 0) { busyLeft--; Reply(StLink.StatusBusy, 0, 0, 0); }
                else Reply(StLink.StatusOk, 0, 0, 0);
                return;
            case StLink.SwimAssertReset:
                resetHeld = true;
                break;
            case StLink.SwimDeassertReset:
                if (resetHeld) Device.Reset(); // NRST released: the chip restarts
                resetHeld = false;
                break;
            case StLink.SwimReset:
                break;
            case StLink.SwimEnterSeq:
                Connected = true;
                swimCsr = 0x02; // HSIT: high speed offered
                break;
            case StLink.SwimSpeed:
                HighSpeed = c[2] != 0;
                break;
            case StLink.SwimGenRst:
                if ((swimCsr & 0x20) != 0)                                  // SWIM_DM: SRST resets the chip
                {
                    bool swimLeaves = (swimCsr & 0x04) != 0;
                    if (swimLeaves) { swimCsr = 0; Device.Debug.SwimActive = false; }   // RST: SWIM leaves too
                    else if (ResetDropsHighSpeed) swimCsr &= 0xEF;
                    if (!swimLeaves && SilentAfterReset) silent = true;
                    Device.Reset();
                    busyLeft = BusyPolls;
                    if (swimLeaves) noResponse = true;                      // never acknowledged
                    else noResponseLeft = ResetNoResponsePolls;            // acknowledged once the chip is up
                    return;
                }
                break;
            case StLink.SwimWriteMem:
            {
                PeripheralsRun();
                int length = (c[2] << 8) | c[3];
                int address = (c[4] << 24) | (c[5] << 16) | (c[6] << 8) | c[7];
                int inPacket = Math.Min(8, length);
                for (int i = 0; i < inPacket; i++) WriteTarget(address + i, c[8 + i]);
                pendingAddress = address + inPacket;
                pendingBytes = length - inPacket;
                break;
            }
            case StLink.SwimReadMem:
            {
                PeripheralsRun();
                int length = (c[2] << 8) | c[3];
                int address = (c[4] << 24) | (c[5] << 16) | (c[6] << 8) | c[7];
                readBuffer = Enumerable.Range(address, length).Select(ReadTarget).ToArray();
                break;
            }
            case StLink.SwimReadBuf:
                Reply(readBuffer);
                return;
            default:
                throw new InvalidOperationException($"Unknown SWIM command {c[1]:X2}");
        }
        busyLeft = BusyPolls;
    }

    /// <summary>
    /// The chip's peripherals run on between the programmer's accesses, which take a USB round
    /// trip of about a millisecond: an I2C transfer started over SWIM has finished by the next.
    /// </summary>
    private void PeripheralsRun() => Device.I2c.Tick(16_000);

    private byte ReadTarget(int address) => address switch
    {
        SwimTarget.SwimCsr => swimCsr,
        _ => Device.Read(address),
    };

    private void WriteTarget(int address, byte value)
    {
        if (address == SwimTarget.SwimCsr)
        {
            swimCsr = (byte)((value & ~0x02) | (swimCsr & 0x02)); // HSIT is read-only
            Device.Debug.SwimActive = (swimCsr & 0x20) != 0;
        }
        else Device.DebugWrite(address, value);
    }
}
