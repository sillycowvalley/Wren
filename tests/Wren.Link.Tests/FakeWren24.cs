using Wren.Emu;
using Wren.Link;
using Wren.Script;

namespace Wren.Link.Tests;

/// <summary>
/// Wren 24 on a USB serial port, in software: an emulated board running the real Wren 24
/// kernel, its UART1 joined to the port. Time is the emulator's: a read waits by running the
/// board, so a timeout is emulated time, and DTR resets the chip as Wren 24's D2 does.
/// </summary>
public sealed class FakeWren24 : IKernelPort
{
    private static readonly Lazy<Kernel> SharedKernel = new(() =>
        Kernel.Assemble(Path.Combine(AppContext.BaseDirectory, "firmware"), Wren.Script.Board.Wren24));

    public static Kernel Kernel => SharedKernel.Value;

    public FakeWren24(CompiledProgram? program = null)
    {
        Board = new Wren24();
        Board.Mcu.Load(KernelInfo.ForEeprom(Kernel.Image, 640).Bytes);
        if (program != null) Board.Mcu.Load(StoreLayout.Version3.Plan(null, program.Image, reserved: KernelLink.ReservedBlocks).Bytes());
        Board.PowerOn();
        Board.Mcu.Run(0.15);            // the kernel's R, its window, then the program starts
        Board.ToComputer.Clear();
    }

    public Wren24 Board { get; }

    public string Name => "COM24";

    public bool Vanished { get; set; }

    public int Resets { get; private set; }

    /// <summary>The emulated time this port has run the board for: it goes on across the chip's resets.</summary>
    public long Milliseconds => (long)(clock * 1000);

    private double clock;

    public void Write(byte[] data) => Board.FromComputer(data);

    public int Read(byte[] buffer, int timeoutMs)
    {
        double waited = 0;
        while (Board.ToComputer.Count == 0 && waited < timeoutMs / 1000.0)
        {
            Board.Mcu.Run(0.0002);
            waited += 0.0002;
            clock += 0.0002;
            if (Board.Mcu.Cpu.Fault != null) throw new InvalidOperationException(Board.Mcu.Cpu.Fault);
        }
        int n = 0;
        while (n < buffer.Length && Board.ToComputer.Count > 0) buffer[n++] = Board.ToComputer.Dequeue();
        return n;
    }

    public void PulseReset()
    {
        Resets++;
        Board.Reset();
    }

    /// <summary>Lets the board run, as time passes between the debugger's calls.</summary>
    public void Pass(double seconds)
    {
        Board.Mcu.Run(seconds);
        clock += seconds;
        if (Board.Mcu.Cpu.Fault != null) throw new InvalidOperationException(Board.Mcu.Cpu.Fault);
    }

    public void Dispose() { }
}
