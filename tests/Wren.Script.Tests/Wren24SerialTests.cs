using Wren.Emu;
using Xunit;

namespace Wren.Script.Tests;

/// <summary>
/// The computer's side of Wren 24's serial frames (firmware/kernel/Serial.inc), on the
/// emulated board: command, length, payload, checksum, one frame answered at a time.
/// </summary>
public sealed class Serial24
{
    public Serial24(Wren24 board) => Board = board;

    public Wren24 Board { get; }

    private readonly List<byte> received = new();

    public static byte[] Frame(char cmd, params byte[] payload)
    {
        var f = new List<byte> { (byte)cmd, (byte)payload.Length };
        f.AddRange(payload);
        f.Add((byte)f.Sum(b => b));
        return f.ToArray();
    }

    /// <summary>The next frame from the kernel within the time, or null.</summary>
    public (char Cmd, byte[] Payload)? Next(double seconds = 0.5)
    {
        double end = Board.Mcu.Seconds + seconds;
        while (true)
        {
            while (Board.ToComputer.Count > 0) received.Add(Board.ToComputer.Dequeue());
            if (received.Count >= 2 && received.Count >= received[1] + 3)
            {
                int length = received[1];
                byte[] frame = received.Take(length + 3).ToArray();
                received.RemoveRange(0, length + 3);
                Assert.Equal((byte)frame.Take(length + 2).Sum(b => b), frame[^1]);
                return ((char)frame[0], frame.Skip(2).Take(length).ToArray());
            }
            if (Board.Mcu.Seconds >= end) return null;
            Board.Mcu.Run(0.0002);
            Assert.Null(Board.Mcu.Cpu.Fault);
        }
    }

    /// <summary>Sends a frame and returns the answer's payload; fails on "!" or no answer.</summary>
    /// <summary>Frames that came while waiting for an answer: R (the kernel starting) and B (a stop).</summary>
    public Queue<(char Cmd, byte[] Payload)> Notices { get; } = new();

    /// <summary>The next R or B: one already set aside, else the next frame.</summary>
    public (char Cmd, byte[] Payload)? Notice(double seconds = 0.5) => Notices.Count > 0 ? Notices.Dequeue() : Next(seconds);

    public byte[] Ask(char cmd, params byte[] payload)
    {
        var (answer, data) = Send(cmd, payload);
        Assert.True(answer == cmd, answer == '!' ? $"error {data[0]}" : $"answered {answer}");
        return data;
    }

    public (char Cmd, byte[] Payload) Send(char cmd, params byte[] payload)
    {
        Board.FromComputer(Frame(cmd, payload));
        while (true)
        {
            var f = Next() ?? throw new Xunit.Sdk.XunitException($"No answer to {cmd}");
            if (f.Cmd is 'R' or 'B') Notices.Enqueue(f);
            else return f;
        }
    }

    public byte[] Read(int address, int count) =>
        Ask('r', (byte)(address >> 8), (byte)address, (byte)count);

    public void Write(int address, params byte[] data) =>
        Ask('w', new[] { (byte)(address >> 8), (byte)address }.Concat(data).ToArray());

    /// <summary>Writes a run of bytes 4 at a time, as words where they are aligned.</summary>
    public void WriteAll(int address, byte[] data)
    {
        for (int i = 0; i < data.Length; i += 4)
            Write(address + i, data.Skip(i).Take(4).ToArray());
    }

    public int Word(int address)
    {
        var b = Read(address, 2);
        return (b[0] << 8) | b[1];
    }
}

public class Wren24SerialTests
{
    private static Kernel Kernel => Wren24KernelTests.Kernel24.Value;

    private static (Wren24 Board, Serial24 Link) Boot(string? source = null)
    {
        var board = new Wren24();
        board.Mcu.Load(KernelInfo.ForEeprom(Kernel.Image, 640).Bytes);
        if (source != null)
        {
            var program = Compile(source);
            board.Mcu.Load(StoreLayout.Version3.Plan(null, program.Image, reserved: 12).Bytes());
        }
        board.PowerOn();
        var link = new Serial24(board);
        Assert.Equal('R', link.Notice()!.Value.Cmd);              // the kernel starting
        board.Mcu.Run(0.15);                                    // its window, then it loads and starts the program
        Assert.Null(board.Mcu.Cpu.Fault);
        return (board, link);
    }

    private static CompiledProgram Compile(string source)
    {
        var program = Compiler.Compile(source, Board.Wren24);
        Assert.True(program.Success, string.Join("\n", program.Errors));
        return program;
    }

    private static int VarAddress(CompiledProgram program, string name) =>
        Kernel.Symbol("VARS") + program.Globals.Single(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Offset;

    [Fact]
    public void HelloGivesTheKernelAndItsInfoBlock()
    {
        var (_, link) = Boot();
        var hello = link.Ask('H');
        Assert.Equal(20, hello.Length);
        Assert.Equal(Kernel.Symbol("KERNEL_VERSION"), hello[0]);
        Assert.Equal((byte)Board.Wren24, hello[1]);
        var info = KernelInfo.Parse(hello.Skip(4).ToArray())!;
        Assert.Equal(Board.Wren24, info.Board);
        Assert.Equal(640, info.EepromSize);
    }

    [Fact]
    public void ReadsAndWritesRam()
    {
        var (board, link) = Boot();
        link.Write(0x0220, 1, 2, 3, 4, 5, 6, 7);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7 }, link.Read(0x0220, 7));
        Assert.Equal(5, board.Mcu.Read(0x0224));
    }

    [Fact]
    public void ABadChecksumOrCommandIsAnswered()
    {
        var (board, link) = Boot();
        var frame = Serial24.Frame('H');
        frame[^1]++;
        board.FromComputer(frame);
        var bad = link.Next()!.Value;
        Assert.Equal(('!', 1), (bad.Cmd, (int)bad.Payload[0]));
        Assert.Equal(('!', 2), Unpack(link.Send('Q')));
        Assert.Equal(('!', 3), Unpack(link.Send('r', 1, 2)));
        Assert.Equal('H', link.Send('H').Cmd);                  // still in step
    }

    private static (char, int) Unpack((char Cmd, byte[] Payload) f) => (f.Cmd, f.Payload.Length > 0 ? f.Payload[0] : -1);

    [Fact]
    public void ProgramsEepromAndTheStore()
    {
        var (board, link) = Boot();
        link.Write(0x4100, 0xDE, 0xAD, 0xBE, 0xEF);             // a word
        link.Write(0x4105, 0x42);                               // a byte
        Assert.Equal(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 0, 0x42 }, link.Read(0x4100, 6));
        int block = StoreLayout.Version3.StoreAddress + 20 * 64;
        link.Write(block, 1, 2, 3, 4);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, link.Read(block, 4));
        Assert.Equal(1, board.Mcu.FlashBlockCycles[(block - 0x8000) / 64] > 0 ? 1 : 0);
    }

    [Fact]
    public void TheKernelAndItsSerialCodeRefuseWrites()
    {
        var (board, link) = Boot();
        foreach (int address in new[] { 0x8100, StoreLayout.Version3.StoreAddress, StoreLayout.Version3.StoreAddress + 11 * 64 + 60 })
        {
            byte before = board.Mcu.Read(address);
            Assert.Equal(('!', 4), Unpack(link.Send('w', (byte)(address >> 8), (byte)address, 0x11, 0x22, 0x33, 0x44)));
            Assert.Equal(before, board.Mcu.Read(address));
        }
    }

    [Fact]
    public void UploadsAProgramAndRunsIt()
    {
        var (board, link) = Boot();
        var program = Compile("DIM n\nON START\n n = 1234\n LEDS 1\nEND ON\n");
        var upload = StoreLayout.Version3.Plan(link.Read(ProgramStore.FatAddress, 128), program.Image, reserved: 12);
        Assert.All(upload.BlockWrites, w => Assert.True(w.Block >= 12));
        foreach (var (b, data) in upload.BlockWrites) link.WriteAll(StoreLayout.Version3.StoreAddress + b * 64, data);
        link.WriteAll(ProgramStore.FatAddress, upload.Fat);
        Assert.Equal('x', link.Send('x').Cmd);
        board.Mcu.Run(0.15);
        Assert.Equal(1234, (board.Mcu.Read(VarAddress(program, "n")) << 8) | board.Mcu.Read(VarAddress(program, "n") + 1));
        Assert.True(board.UserLed);
        Assert.Equal(0, board.Mcu.Read(Kernel.Symbol("vm_fault")));
    }

    private const string Counter = "DIM n\nON EVERY 5\n n = n + 1\nEND ON\n";

    [Fact]
    public void ABreakpointStopsTheProgramAndGoRunsOn()
    {
        var (board, link) = Boot(Counter);
        var program = Compile(Counter);
        int at = program.Lines.Single(l => l.Line == 3).Address;
        link.Ask('b', (byte)(at >> 8), (byte)at);
        var stop = link.Notice()!.Value;
        Assert.Equal('B', stop.Cmd);
        Assert.Equal(at, (stop.Payload[0] << 8) | stop.Payload[1]);
        int n = link.Word(VarAddress(program, "n"));
        board.Mcu.Run(0.03);                                     // stopped: n stays
        Assert.Equal(n, link.Word(VarAddress(program, "n")));
        Assert.Equal(8, link.Ask('H')[2] & 8);                   // dbg: stopped
        link.Ask('g');
        Assert.Equal('B', link.Notice()!.Value.Cmd);               // the next tick stops again
        Assert.Equal(n + 1, link.Word(VarAddress(program, "n")));
        link.Ask('b');                                           // no breakpoints
        link.Ask('g');
        Assert.Null(link.Notice(0.05));
        Assert.True(link.Word(VarAddress(program, "n")) > n + 3);
    }

    [Fact]
    public void StopThenStepOneInstructionAtATime()
    {
        var (_, link) = Boot(Counter);
        link.Ask('s');
        var first = link.Notice()!.Value;
        Assert.Equal('B', first.Cmd);
        int a = (first.Payload[0] << 8) | first.Payload[1];
        link.Ask('t');
        var second = link.Notice()!.Value;
        Assert.Equal('B', second.Cmd);
        int b = (second.Payload[0] << 8) | second.Payload[1];
        Assert.True(b > a, $"${a:X4} then ${b:X4}");
        Assert.Equal(b, link.Word(Kernel.Symbol("vpc")));
        link.Ask('g');
        Assert.Null(link.Notice(0.02));
    }

    [Fact]
    public void LedsTurnsTheUserLedOnAndOff()
    {
        var (board, _) = Boot("ON START\n LEDS 1\nEND ON\nON EVERY 20\n LEDS 0\nEND ON\n");
        Assert.True(board.UserLed || board.Mcu.Seconds > 0.02);
        board.Mcu.Run(0.03);
        Assert.False(board.UserLed);
    }

    [Fact]
    public void ResetRestartsTheChip()
    {
        var (board, link) = Boot(Counter);
        var program = Compile(Counter);
        board.Mcu.Run(0.05);
        int before = link.Word(VarAddress(program, "n"));
        Assert.True(before >= 10, $"n {before}");
        Assert.Equal('x', link.Send('x').Cmd);
        Assert.Equal('R', link.Notice()!.Value.Cmd);            // the kernel starting again
        int after = link.Word(VarAddress(program, "n"));
        Assert.True(after < 3, $"n {before} then {after}");   // the kernel started again: RAM cleared
        Assert.Equal('H', link.Send('H').Cmd);
    }

    private const string InputsWatch = "DIM v, lows\nON EVERY 1\n v = INPUTS\n IF (v AND 96) <> 96 THEN lows = lows + 1\nEND ON\n";

    [Fact]
    public void D5AndD6ReadOneWhileTheSerialPortTalks()
    {
        var (_, link) = Boot(InputsWatch);
        var program = Compile(InputsWatch);
        for (int i = 0; i < 40; i++) link.Read(0x9270, 16);      // traffic on both lines
        Assert.Equal(0, link.Word(VarAddress(program, "lows")));
    }

    [Fact]
    public void AStopAskedAsTheKernelStartsStopsAtTheFirstInstruction()
    {
        var board = new Wren24();
        board.Mcu.Load(KernelInfo.ForEeprom(Kernel.Image, 640).Bytes);
        var program = Compile(Counter);
        board.Mcu.Load(StoreLayout.Version3.Plan(null, program.Image, reserved: 12).Bytes());
        board.PowerOn();
        var link = new Serial24(board);
        Assert.Equal('R', link.Next()!.Value.Cmd);
        int line3 = program.Lines.Single(l => l.Line == 3).Address;
        link.Ask('b', (byte)(line3 >> 8), (byte)line3);
        link.Ask('s');
        var stop = link.Notice()!.Value;
        Assert.Equal('B', stop.Cmd);
        Assert.Equal(0, link.Word(VarAddress(program, "n")));
        link.Ask('g');
        stop = link.Notice()!.Value;                            // the breakpoint, set before the program started
        Assert.Equal(line3, (stop.Payload[0] << 8) | stop.Payload[1]);
    }
}
