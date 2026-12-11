using Wren.Script;
using Xunit;

namespace Wren.Link.Tests;

/// <summary>
/// Wren 24's debugger, through its kernel's serial frames, against the emulated board: the
/// board runs while the link waits for answers and while a test lets time pass.
/// </summary>
public class KernelDebuggerTests
{
    private static Kernel Kernel => FakeWren24.Kernel;

    private const string Source =
        "DIM a, b\n" +                  // 1
        "ON START\n" +                  // 2
        " a = 1\n" +                    // 3
        " Add 5\n" +                    // 4
        " b = a\n" +                    // 5
        "END ON\n" +                    // 6
        "SUB Add(n)\n" +                // 7
        " DIM t\n" +                    // 8
        " t = n * 2\n" +                // 9
        " a = a + t\n" +                // 10
        "END SUB\n";                    // 11

    private static CompiledProgram Compile(string source)
    {
        var program = Compiler.Compile(source, Board.Wren24);
        Assert.True(program.Success, string.Join("\n", program.Errors));
        return program;
    }

    private static (FakeWren24 Fake, KernelDebugger Debugger) Ready(CompiledProgram? already = null)
    {
        var fake = new FakeWren24(already);
        return (fake, KernelDebugger.Attach(new KernelLink(fake), Kernel));
    }

    private static void UntilPaused(FakeWren24 fake, KernelDebugger d, double seconds = 1)
    {
        for (int i = 0; i < seconds / 0.002 && d.State != ThingRunState.Paused; i++)
        {
            fake.Pass(0.002);
            d.Poll();
        }
        Assert.Equal(ThingRunState.Paused, d.State);
    }

    private static void RunPolling(FakeWren24 fake, KernelDebugger d, double seconds)
    {
        for (int i = 0; i < seconds / 0.002; i++)
        {
            fake.Pass(0.002);
            d.Poll();
        }
    }

    private static short Global(KernelDebugger d, string name)
    {
        string text = d.Globals().Single(v => v.Name == name).Value;
        return short.Parse(text.Split(' ')[0]);
    }

    [Fact]
    public async Task AttachChecksTheBoardAndKernel()
    {
        var link = new KernelLink(new FakeWren24());
        var hello = link.Hello();
        Assert.Equal(Board.Wren24, hello.Board);
        Assert.Equal(Kernel.Symbol("KERNEL_VERSION"), hello.KernelVersion);
        Assert.False(hello.Stopped);
        Assert.NotNull(KernelDebugger.Attach(link, Kernel));
    }

    [Fact]
    public async Task StartWithoutDebuggingUploadsAndRuns()
    {
        var (fake, d) = Ready();
        d.Start(Compile(Source), debug: false);
        fake.Pass(0.15);                              // the kernel's window after R, then the program
        int vars = Kernel.Symbol("VARS");
        Assert.Equal(11, (fake.Board.Mcu.Read(vars + 2) << 8) | fake.Board.Mcu.Read(vars + 3));   // b
        Assert.Equal(1, fake.Resets);
        Assert.All(StoreLayout.Version3.ProgramBlocks(Enumerable.Range(0, 128).Select(i => fake.Board.Mcu.Read(0x4000 + i)).ToArray()),
            b => Assert.True(b >= KernelLink.ReservedBlocks));
    }

    [Fact]
    public async Task StartingTheSameProgramAgainWritesNothing()
    {
        var program = Compile(Source);
        var (fake, d) = Ready(program);
        int cycles = fake.Board.Mcu.FlashBlockCycles.Sum();
        d.Start(program, debug: false);
        Assert.Equal(cycles, fake.Board.Mcu.FlashBlockCycles.Sum());
    }

    [Fact]
    public async Task StepsStatementByStatementIntoSubs()
    {
        var (fake, d) = Ready();
        d.Start(Compile(Source), debug: true, stopAtFirst: true);
        UntilPaused(fake, d);
        var lines = new List<int> { d.CurrentLine };
        for (int i = 0; i < 6; i++)
        {
            d.StepInto();
            UntilPaused(fake, d);
            lines.Add(d.CurrentLine);
        }
        Assert.Equal(new[] { 3, 4, 9, 10, 11, 5, 6 }, lines);
    }

    [Fact]
    public async Task StepOverAndStepOut()
    {
        var (fake, d) = Ready();
        d.Start(Compile(Source), debug: true, stopAtFirst: true);
        UntilPaused(fake, d);                        // 3
        d.StepOver(); UntilPaused(fake, d);          // 4
        d.StepOver(); UntilPaused(fake, d);
        Assert.Equal(5, d.CurrentLine);              // the SUB ran without stopping
        Assert.Equal(11, Global(d, "a"));

        var (fake2, d2) = Ready();
        d2.Start(Compile(Source), debug: true, stopAtFirst: true);
        UntilPaused(fake2, d2);
        d2.StepInto(); UntilPaused(fake2, d2);       // 4
        d2.StepInto(); UntilPaused(fake2, d2);       // 9, in the SUB
        Assert.Equal(1, d2.CallDepth);
        d2.StepOut(); UntilPaused(fake2, d2);
        Assert.Equal(5, d2.CurrentLine);
    }

    [Fact]
    public async Task ABreakpointShowsLocalsAndContinueRunsOn()
    {
        var (fake, d) = Ready();
        d.Breakpoints.Add(10);
        d.Start(Compile(Source), debug: true);
        UntilPaused(fake, d);
        Assert.Equal(10, d.CurrentLine);
        Assert.Equal("Add", d.CurrentRoutine!.Name);
        var locals = d.Locals().ToDictionary(v => v.Name, v => v.Value);
        Assert.Equal("5", locals["n"]);
        Assert.Equal("10  ($000A)", locals["t"]);
        Assert.Equal(1, Global(d, "a"));
        d.Continue();
        fake.Pass(0.05);
        d.Refresh();
        Assert.Equal(ThingRunState.Running, d.State);
        Assert.Equal(11, Global(d, "b"));
    }

    [Fact]
    public async Task ABreakpointInALoopStopsEveryTimeRound()
    {
        var (fake, d) = Ready();
        d.Breakpoints.Add(4);
        d.Start(Compile("DIM i, s\nON START\n FOR i = 1 TO 3\n  s = s + i\n NEXT\nEND ON\n"), debug: true);
        var seen = new List<short>();
        for (int round = 0; round < 3; round++)
        {
            UntilPaused(fake, d);
            Assert.Equal(4, d.CurrentLine);
            seen.Add(Global(d, "i"));
            d.Continue();
        }
        Assert.Equal(new short[] { 1, 2, 3 }, seen);
        fake.Pass(0.05);
        d.Refresh();
        Assert.Equal(6, Global(d, "s"));
    }

    [Fact]
    public async Task RunToCursorAndBreakAll()
    {
        var (fake, d) = Ready();
        d.Start(Compile(Source), debug: true, stopAtFirst: true);
        UntilPaused(fake, d);
        d.RunToCursor(10);
        UntilPaused(fake, d);
        Assert.Equal(10, d.CurrentLine);

        var (fake2, d2) = Ready();
        d2.Start(Compile("DIM n\nON EVERY 5\n n = n + 1\nEND ON\n"), debug: true);
        fake2.Pass(0.05);
        d2.Pause();
        UntilPaused(fake2, d2);
        Assert.Equal(3, d2.CurrentLine);
    }

    [Fact]
    public async Task RefreshReadsAProgramWhileItRuns()
    {
        var (fake, d) = Ready();
        d.Start(Compile("DIM n\nON EVERY 10\n n = n + 1\nEND ON\n"), debug: true);
        fake.Pass(0.09);                              // inside the kernel's 100 ms window after R
        d.Refresh();
        Assert.Equal(0, Global(d, "n"));
        fake.Pass(0.11);
        d.Refresh();
        short first = Global(d, "n");
        Assert.InRange(first, 8, 12);
        fake.Pass(0.1);
        d.Refresh();
        Assert.InRange(Global(d, "n") - first, 8, 12);
    }

    [Fact]
    public async Task ABreakpointAddedWhileRunningStops()
    {
        var (fake, d) = Ready();
        d.Start(Compile("DIM n\nON EVERY 5\n n = n + 1\nEND ON\n"), debug: true);
        RunPolling(fake, d, 0.03);
        Assert.Equal(ThingRunState.Running, d.State);
        d.Breakpoints.Add(3);
        d.UpdateBreakpoints();
        UntilPaused(fake, d);
        Assert.Equal(3, d.CurrentLine);
        d.Breakpoints.Clear();
        d.UpdateBreakpoints();
        d.Continue();
        RunPolling(fake, d, 0.05);
        Assert.Equal(ThingRunState.Running, d.State);
    }

    [Fact]
    public async Task StopLeavesTheProgramRunningOnItsOwn()
    {
        var (fake, d) = Ready();
        d.Breakpoints.Add(3);
        d.Start(Compile("DIM n\nON EVERY 5\n n = n + 1\nEND ON\n"), debug: true);
        UntilPaused(fake, d);
        d.Stop();
        short before = Global(d, "n");
        fake.Pass(0.05);
        int vars = Kernel.Symbol("VARS");
        int n = (fake.Board.Mcu.Read(vars) << 8) | fake.Board.Mcu.Read(vars + 1);
        Assert.True(n > before + 5, $"{before} then {n}");
    }

    [Fact]
    public async Task EightBreakpointsAreArmed()
    {
        var program = Compile(string.Concat(Enumerable.Range(0, 12).Select(i => $"DIM v{i}\n")) + "ON START\n" +
            string.Concat(Enumerable.Range(0, 12).Select(i => $" v{i} = {i}\n")) + "END ON\n");
        var (fake, d) = Ready();
        for (int line = 14; line <= 25; line++) d.Breakpoints.Add(line);
        d.Start(program, debug: true);
        Assert.Equal(KernelDebugger.MaxBreakpoints - 1, d.ArmedBreakpoints.Count);
        UntilPaused(fake, d);
        Assert.Equal(14, d.CurrentLine);
    }

    [Fact]
    public async Task ALostByteIsGotOverByAResync()
    {
        var fake = new FakeWren24();
        var link = new KernelLink(fake);
        fake.Write(new byte[] { (byte)'r', 3, 0x02 });   // half a frame: the kernel waits for the rest
        Assert.Equal((byte)Board.Wren24, link.Read(0x9276, 1)[0]);   // the info block's board byte, after a resync
    }
}

public class Wren24InstallTests
{
    [Fact]
    public async Task InstallKernelPutsWren24sKernelOnAnOledBoardAndKeepsItsBlocks()
    {
        var board = new Wren.Emu.OledThing(Wren.Emu.DeviceInfo.Stm8s103f3);
        var link = await ThingLink.ConnectAsync(new PicoLink(new FakePico(board.Mcu)), "COM9");
        link.Link.Delay = _ => Task.CompletedTask;
        await link.Target.ConnectAsync();
        string firmware = Path.Combine(AppContext.BaseDirectory, "firmware");
        var kernels = new[] { Board.OledThing, Board.LedThing, Board.Wren24 }.Select(b => Kernel.Assemble(firmware, b).Image).ToList();
        await link.Programmer.InstallKernelAsync(kernels, wren24: true);
        var info = (await link.Programmer.ReadInfoAsync())!;
        Assert.Equal(Board.Wren24, info.Board);
        Assert.Equal(640, info.EepromSize);
        var fat = await link.Target.ReadAsync(ProgramStore.FatAddress, ProgramStore.FatSize);
        Assert.All(Enumerable.Range(0, 12), b => Assert.Equal(ProgramStore.KernelBlock, fat[ProgramStore.ChainOffset + b]));
        Assert.Equal(102, await link.Target.ReadByteAsync(ThingProgrammer.OptionUbc));
    }

    [Fact]
    public async Task InstallKernelPutsTheOledKernelBackForEightInputs()
    {
        var board = new Wren.Emu.OledThing(Wren.Emu.DeviceInfo.Stm8s103f3);
        var link = await ThingLink.ConnectAsync(new PicoLink(new FakePico(board.Mcu)), "COM9");
        link.Link.Delay = _ => Task.CompletedTask;
        await link.Target.ConnectAsync();
        string firmware = Path.Combine(AppContext.BaseDirectory, "firmware");
        var kernels = new[] { Board.OledThing, Board.LedThing, Board.Wren24 }.Select(b => Kernel.Assemble(firmware, b).Image).ToList();
        await link.Programmer.InstallKernelAsync(kernels, wren24: true);
        Assert.Equal(Board.Wren24, (await link.Programmer.ReadInfoAsync())!.Board);
        await link.Programmer.InstallKernelAsync(kernels, wren24: false);
        Assert.Equal(Board.OledThing, (await link.Programmer.ReadInfoAsync())!.Board);
    }
}
