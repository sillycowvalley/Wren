using Wren.Emu;
using Wren.Script;
using Xunit;

namespace Wren.Link.Tests;

/// <summary>
/// The on-chip debugger against the emulated Thing through the simulated Pico: the chip runs
/// only while a test runs it, between the debugger's calls, as a real one runs between SWIM
/// requests.
/// </summary>
public class ThingDebuggerTests
{
    private static readonly Lazy<Kernel> SharedKernel = new(() =>
        Kernel.Assemble(Path.Combine(AppContext.BaseDirectory, "firmware")));

    private static Kernel Kernel => SharedKernel.Value;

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

    private static async Task<(OledThing Thing, ThingDebugger Debugger)> Ready()
    {
        var thing = new OledThing();
        var link = await ThingLink.ConnectAsync(new PicoLink(new FakePico(thing.Mcu)), "COM9");
        link.Link.Delay = _ => Task.CompletedTask;
        await link.Target.ConnectAsync();
        await link.Programmer.InstallKernelAsync(Kernel.Image);
        await link.Target.ConnectAsync();
        return (thing, new ThingDebugger(link, Kernel));
    }

    /// <summary>The same, through the simulated ST-LINK, which runs SWIM at high speed.</summary>
    private static async Task<(OledThing Thing, ThingDebugger Debugger, FakeStLink Fake)> ReadyOnStLink()
    {
        var thing = new OledThing();
        var fake = new FakeStLink(thing.Mcu);
        var link = await ThingLink.ConnectAsync(fake);
        link.Link.Delay = _ => Task.CompletedTask;
        await link.Target.ConnectAsync();
        await link.Programmer.InstallKernelAsync(Kernel.Image);
        await link.Target.ConnectAsync();
        Assert.True(link.Target.HighSpeed);
        return (thing, new ThingDebugger(link, Kernel), fake);
    }

    private static CompiledProgram Compile(string source)
    {
        var program = Compiler.Compile(source);
        Assert.True(program.Success, string.Join("\n", program.Errors));
        return program;
    }

    /// <summary>Runs the chip until the debugger reports a pause, as the IDE's tick does.</summary>
    private static async Task UntilPaused(OledThing thing, ThingDebugger d, double seconds = 1)
    {
        for (int i = 0; i < seconds / 0.002 && d.State != ThingRunState.Paused; i++)
        {
            thing.Mcu.Run(0.002);
            await d.PollAsync();
        }
        Assert.Equal(ThingRunState.Paused, d.State);
    }

    /// <summary>Runs the chip for a while, polling as the IDE's tick does.</summary>
    private static async Task RunPolling(OledThing thing, ThingDebugger d, double seconds)
    {
        for (int i = 0; i < seconds / 0.002; i++)
        {
            thing.Mcu.Run(0.002);
            await d.PollAsync();
        }
    }

    private static short Global(ThingDebugger d, string name) =>
        short.Parse(d.Globals().Single(v => v.Name == name).Value.Split(' ')[0]);

    [Fact]
    public async Task StartWithoutDebuggingUploadsAndRuns()
    {
        var (thing, d) = await Ready();
        await d.StartAsync(Compile(Source), debug: false);
        Assert.False(thing.Mcu.Debug.SwimActive);
        thing.Mcu.Run(0.1);
        int vars = Kernel.Symbol("VARS");
        Assert.Equal(11, (thing.Mcu.Read(vars + 2) << 8) | thing.Mcu.Read(vars + 3));   // b
    }

    [Fact]
    public async Task StartsUnderTheDebuggerThroughAnStLinkAtHighSpeed()
    {
        // The debug start rewrites SWIM_CSR; dropping its HS bit left the chip at low speed and
        // the ST-LINK at high, and the ST-LINK reported no response (seen on the bench).
        var (thing, d, fake) = await ReadyOnStLink();
        var program = Compile(Source);
        d.Breakpoints.Add(10);
        await d.StartAsync(program, debug: true);
        Assert.True(fake.HighSpeed);
        await UntilPaused(thing, d);
        Assert.Equal(10, d.CurrentLine);
        await d.StepIntoAsync();
        await UntilPaused(thing, d);
        Assert.Equal(11, d.CurrentLine);
        await d.StopAsync();
        Assert.False(thing.Mcu.Debug.SwimActive);
    }

    [Theory]
    [InlineData(StLink.ErrorPolls + 2, false)]   // the SRST answered no response for longer than its polls wait
    [InlineData(2, true)]                         // the SRST left the chip at low speed
    public async Task StartsUnderTheDebuggerThroughAnStLinkWhoseResetIsSlowOrDropsHighSpeed(int noResponsePolls, bool dropsHighSpeed)
    {
        var (thing, d, fake) = await ReadyOnStLink();
        fake.ResetNoResponsePolls = noResponsePolls;
        fake.ResetDropsHighSpeed = dropsHighSpeed;
        d.Breakpoints.Add(10);
        await d.StartAsync(Compile(Source), debug: true);
        Assert.True(fake.HighSpeed);
        await UntilPaused(thing, d);
        Assert.Equal(10, d.CurrentLine);
        await d.StopAsync();
        Assert.False(thing.Mcu.Debug.SwimActive);
    }

    [Fact]
    public async Task ADebugStartFailsWhenTheThingNeverAnswersAfterTheReset()
    {
        var (_, d, fake) = await ReadyOnStLink();
        fake.SilentAfterReset = true;
        var ex = await Assert.ThrowsAsync<LinkException>(() => d.StartAsync(Compile(Source), debug: true));
        Assert.StartsWith("SWIM: the target did not answer", ex.Message);
    }

    [Fact]
    public async Task StartsAgainThroughAnStLinkWhenTheThingHoldsTheProgram()
    {
        var (thing, d, _) = await ReadyOnStLink();
        var program = Compile(Source);
        await d.StartAsync(program, debug: true, stopAtFirst: true);
        await UntilPaused(thing, d);
        Assert.Equal(3, d.CurrentLine);
        await d.StartAsync(program, debug: true, stopAtFirst: true);     // the second F5: nothing uploaded
        await UntilPaused(thing, d);
        Assert.Equal(3, d.CurrentLine);
    }

    [Fact]
    public async Task StartsWithoutDebuggingThroughAnStLink()
    {
        var (thing, d, _) = await ReadyOnStLink();
        await d.StartAsync(Compile(Source), debug: false);
        Assert.False(thing.Mcu.Debug.SwimActive);
        thing.Mcu.Run(0.1);
        int vars = Kernel.Symbol("VARS");
        Assert.Equal(11, (thing.Mcu.Read(vars + 2) << 8) | thing.Mcu.Read(vars + 3));   // b
    }

    [Fact]
    public async Task StepsStatementByStatementIntoSubs()
    {
        var (thing, d) = await Ready();
        await d.StartAsync(Compile(Source), debug: true, stopAtFirst: true);
        await UntilPaused(thing, d);
        var lines = new List<int> { d.CurrentLine };
        for (int i = 0; i < 6; i++)
        {
            await d.StepIntoAsync();
            await UntilPaused(thing, d);
            lines.Add(d.CurrentLine);
        }
        Assert.Equal(new[] { 3, 4, 9, 10, 11, 5, 6 }, lines);   // END SUB and END ON are stops too
    }

    [Fact]
    public async Task StepOverAndStepOut()
    {
        var (thing, d) = await Ready();
        await d.StartAsync(Compile(Source), debug: true, stopAtFirst: true);
        await UntilPaused(thing, d);                       // 3
        await d.StepOverAsync(); await UntilPaused(thing, d);         // 4
        await d.StepOverAsync(); await UntilPaused(thing, d);
        Assert.Equal(5, d.CurrentLine);              // the SUB ran without stopping
        Assert.Equal(11, Global(d, "a"));

        var (thing2, d2) = await Ready();
        await d2.StartAsync(Compile(Source), debug: true, stopAtFirst: true);
        await UntilPaused(thing2, d2);
        await d2.StepIntoAsync(); await UntilPaused(thing2, d2);      // 4
        await d2.StepIntoAsync(); await UntilPaused(thing2, d2);      // 9, in the SUB
        Assert.Equal(1, d2.CallDepth);
        await d2.StepOutAsync(); await UntilPaused(thing2, d2);
        Assert.Equal(5, d2.CurrentLine);
    }

    [Fact]
    public async Task BreakpointsOnABlocksFirstAndLastBytesInAScatteredProgram()
    {
        // The VM reads the program through a window over blocks that sit in a row in flash; a
        // line breakpoint is a data read of the line's first byte. A loop of 6- and 5-byte lines in
        // blocks out of order, shifted until one line starts on a block's first byte and another
        // on a block's last.
        CompiledProgram program = null!;
        int first = 0, last = 0;
        for (int p = 0; p < 6 && first == 0; p++)
        {
            program = Compile("DIM i, u, v\nON START\n" + string.Concat(Enumerable.Repeat(" v = 1\n", p)) +
                " FOR i = 1 TO 3\n" + string.Concat(Enumerable.Repeat("  u = u + 1000\n  v = v + 100\n", 20)) + " NEXT\n u = -u\nEND ON\n");
            var body = program.Lines.Where(l => l.Line >= p + 4 && l.Line < p + 44).ToList();
            var atFirst = body.Where(l => l.Address % 64 == 0).ToList();
            var atLast = body.Where(l => l.Address % 64 == 63).ToList();
            if (atFirst.Count > 0 && atLast.Count > 0) (first, last) = (atFirst[0].Line, atLast[0].Line);
        }
        Assert.NotEqual(0, first);

        var (thing, d) = await Ready();
        var layout = StoreLayout.Version3;
        int[] order = { 30, 7, 20, 21, 2, 15, 9, 33 };
        var fat = layout.Empty();
        for (int b = 0; b < layout.Blocks; b++) fat[layout.CountsOffset + b] = 200;
        for (int i = 0; i < order.Length; i++) fat[layout.CountsOffset + order[i]] = (byte)i;
        thing.Mcu.Load(fat.Select((value, i) => KeyValuePair.Create(ProgramStore.FatAddress + i, value)));
        d.Breakpoints.Add(first);
        d.Breakpoints.Add(last);
        await d.StartAsync(program, debug: true);
        Assert.Equal(order.Take(program.Blocks), layout.ProgramBlocks(ReadFat(thing)));

        var stops = new List<(int Line, short I)>();
        for (int round = 0; round < 6; round++)
        {
            await UntilPaused(thing, d);
            stops.Add((d.CurrentLine, Global(d, "i")));
            await d.ContinueAsync();
        }
        var (early, late) = first < last ? (first, last) : (last, first);
        Assert.Equal(new[] { (early, (short)1), (late, (short)1), (early, (short)2), (late, (short)2), (early, (short)3), (late, (short)3) }, stops);
        await RunPolling(thing, d, 0.05);
        await d.RefreshAsync();
        Assert.Equal(ThingRunState.Running, d.State);
        Assert.Equal(unchecked((short)-60000), Global(d, "u"));
    }

    private static byte[] ReadFat(OledThing thing) =>
        Enumerable.Range(0, ProgramStore.FatSize).Select(i => thing.Mcu.Read(ProgramStore.FatAddress + i)).ToArray();

    [Fact]
    public async Task ABreakpointShowsLocalsAndContinueRunsOn()
    {
        var (thing, d) = await Ready();
        d.Breakpoints.Add(10);
        await d.StartAsync(Compile(Source), debug: true);
        await UntilPaused(thing, d);
        Assert.Equal(10, d.CurrentLine);
        Assert.Equal("Add", d.CurrentRoutine!.Name);
        var locals = d.Locals().ToDictionary(v => v.Name, v => v.Value);
        Assert.Equal("5", locals["n"]);
        Assert.Equal("10  ($000A)", locals["t"]);
        Assert.Equal(1, Global(d, "a"));
        await d.ContinueAsync();
        thing.Mcu.Run(0.05);
        await d.RefreshAsync();
        Assert.Equal(ThingRunState.Running, d.State);
        Assert.Equal(11, Global(d, "b"));
    }

    [Fact]
    public async Task ABreakpointInALoopStopsEveryTimeRound()
    {
        var (thing, d) = await Ready();
        d.Breakpoints.Add(4);
        await d.StartAsync(Compile("DIM i, s\nON START\n FOR i = 1 TO 3\n  s = s + i\n NEXT\nEND ON\n"), debug: true);
        var seen = new List<short>();
        for (int round = 0; round < 3; round++)
        {
            await UntilPaused(thing, d);
            Assert.Equal(4, d.CurrentLine);
            seen.Add(Global(d, "i"));
            await d.ContinueAsync();
        }
        Assert.Equal(new short[] { 1, 2, 3 }, seen);
        thing.Mcu.Run(0.05);
        await d.RefreshAsync();
        Assert.Equal(6, Global(d, "s"));
    }

    /// <summary>
    /// A WHILE's test runs at the loop's bottom (docs/Bytecode.md, Code shape): its line's
    /// breakpoint, on the test's first byte, still stops before every test, the first one
    /// included, and a step still goes WHILE, body, WHILE.
    /// </summary>
    [Fact]
    public async Task AWhileStopsBeforeEveryTest()
    {
        const string loop = "DIM j, s\nON START\n j = 0\n WHILE j < 3\n  j = j + 1\n WEND\n s = j\nEND ON\n";
        var (thing, d) = await Ready();
        d.Breakpoints.Add(4);
        await d.StartAsync(Compile(loop), debug: true);
        var seen = new List<short>();
        for (int round = 0; round < 4; round++)
        {
            await UntilPaused(thing, d);
            Assert.Equal(4, d.CurrentLine);
            seen.Add(Global(d, "j"));
            await d.ContinueAsync();
        }
        Assert.Equal(new short[] { 0, 1, 2, 3 }, seen);
        await RunPolling(thing, d, 0.05);
        await d.RefreshAsync();
        Assert.Equal(ThingRunState.Running, d.State);
        Assert.Equal(3, Global(d, "s"));

        var (thing2, d2) = await Ready();
        await d2.StartAsync(Compile(loop), debug: true, stopAtFirst: true);
        await UntilPaused(thing2, d2);
        var lines = new List<int> { d2.CurrentLine };
        for (int i = 0; i < 9; i++)
        {
            await d2.StepIntoAsync();
            await UntilPaused(thing2, d2);
            lines.Add(d2.CurrentLine);
        }
        Assert.Equal(new[] { 3, 4, 5, 4, 5, 4, 5, 4, 7, 8 }, lines);
    }

    [Fact]
    public async Task AStepThenContinueDoesNotStopAgainOnTheSameLine()
    {
        var (thing, d) = await Ready();
        d.Breakpoints.Add(4);
        await d.StartAsync(Compile(Source), debug: true, stopAtFirst: true);
        await UntilPaused(thing, d);                       // 3, before its fetch
        await d.StepIntoAsync(); await UntilPaused(thing, d);         // 4, which has the breakpoint
        Assert.Equal(4, d.CurrentLine);
        await d.ContinueAsync();
        await RunPolling(thing, d, 0.05);
        await d.RefreshAsync();
        Assert.Equal(ThingRunState.Running, d.State);
        Assert.Equal(11, Global(d, "b"));
    }

    [Fact]
    public async Task RunToCursorAndBreakAll()
    {
        var (thing, d) = await Ready();
        await d.StartAsync(Compile(Source), debug: true, stopAtFirst: true);
        await UntilPaused(thing, d);
        await d.RunToCursorAsync(10);
        await UntilPaused(thing, d);
        Assert.Equal(10, d.CurrentLine);

        var (thing2, d2) = await Ready();
        await d2.StartAsync(Compile("DIM n\nON EVERY 5\n n = n + 1\nEND ON\n"), debug: true);
        thing2.Mcu.Run(0.05);
        await d2.PauseAsync();
        await UntilPaused(thing2, d2);
        Assert.Equal(3, d2.CurrentLine);
    }

    [Fact]
    public async Task RefreshReadsAProgramWhileItRunsAndTheTickFreezesWhileStalled()
    {
        var (thing, d) = await Ready();
        await d.StartAsync(Compile("DIM n\nON EVERY 10\n n = n + 1\nEND ON\n"), debug: true);
        thing.Mcu.Run(0.105);
        await d.RefreshAsync();
        short first = Global(d, "n");
        Assert.InRange(first, 9, 11);
        thing.Mcu.Run(0.1);
        await d.RefreshAsync();
        Assert.InRange(Global(d, "n") - first, 9, 11);
    }

    [Fact]
    public async Task StopLeavesTheThingRunningOnItsOwn()
    {
        var (thing, d) = await Ready();
        d.Breakpoints.Add(10);
        await d.StartAsync(Compile(Source), debug: true);
        await UntilPaused(thing, d);
        await d.StopAsync();
        Assert.False(thing.Mcu.Debug.SwimActive);
        thing.Mcu.Run(0.1);
        int vars = Kernel.Symbol("VARS");
        Assert.Equal(11, (thing.Mcu.Read(vars + 2) << 8) | thing.Mcu.Read(vars + 3));   // ran to the end, no breakpoint
    }

    [Fact]
    public async Task OnlyTwoBreakpointsAreArmed()
    {
        var (thing, d) = await Ready();
        d.Breakpoints.UnionWith(new[] { 3, 4, 5, 6 });
        await d.StartAsync(Compile(Source), debug: true);
        await UntilPaused(thing, d);
        Assert.Equal(new[] { 3, 4 }, d.ArmedBreakpoints);   // 6 has no statement
    }

    [Fact]
    public async Task TheKernelNeverSleepsSoAnIdleProgramCanBeReadAndPaused()
    {
        // The program finishes ON START and waits for events; a kernel that slept in WFI
        // would be out of SWIM's reach now (the simulated Pico refuses it, as the chip does).
        var (thing, d) = await Ready();
        await d.StartAsync(Compile("DIM n, m\nON START\n n = 42\nEND ON\nON CHANGE\n m = VALUE\nEND ON\n"), debug: true);
        await RunPolling(thing, d, 0.05);
        Assert.Equal(CpuState.Running, thing.Mcu.Cpu.State);
        await d.RefreshAsync();
        Assert.Equal(ThingRunState.Running, d.State);
        Assert.Equal(42, Global(d, "n"));
        await d.PauseAsync();                                  // idle: it stops at the next statement to come
        thing.SetInputs(0x5A);
        await UntilPaused(thing, d);
        Assert.Equal(6, d.CurrentLine);
        Assert.Equal(0x5A, d.EventValue);
    }

    [Fact]
    public async Task SteppingOverTheEndOfAHandlerRunsOn()
    {
        var (thing, d) = await Ready();
        await d.StartAsync(Compile("DIM n\nON CHANGE\n n = n + 1\n n = n + 1\nEND ON\n"), debug: true, stopAtFirst: true);
        await UntilPaused(thing, d);                       // 3, in the CHANGE at start
        await d.StepOverAsync(); await UntilPaused(thing, d);
        Assert.Equal(4, d.CurrentLine);
        await d.StepOverAsync(); await UntilPaused(thing, d);
        Assert.Equal(5, d.CurrentLine);              // END ON
        await d.StepOverAsync();                                // off the end of the handler
        await RunPolling(thing, d, 0.02);
        Assert.Equal(ThingRunState.Running, d.State);
        thing.SetInputs(0x0F);                       // the next CHANGE: it runs, no stop
        await RunPolling(thing, d, 0.05);
        await d.RefreshAsync();
        Assert.Equal(ThingRunState.Running, d.State);
        Assert.Equal(4, Global(d, "n"));
    }

    [Fact]
    public async Task ARemovedBreakpointInAHandlerStopsNoMore()
    {
        var (thing, d) = await Ready();
        d.Breakpoints.Add(3);
        await d.StartAsync(Compile("DIM n\nON CHANGE\n n = n + 1\nEND ON\n"), debug: true);
        await UntilPaused(thing, d);                       // the CHANGE at start
        Assert.Equal(3, d.CurrentLine);
        d.Breakpoints.Clear();                       // removed while paused
        await d.UpdateBreakpointsAsync();
        await d.ContinueAsync();
        await RunPolling(thing, d, 0.02);
        thing.SetInputs(0x0F);
        await RunPolling(thing, d, 0.05);
        thing.SetInputs(0xF0);
        await RunPolling(thing, d, 0.05);
        await d.RefreshAsync();
        Assert.Equal(ThingRunState.Running, d.State);
        Assert.Equal(3, Global(d, "n"));

        d.Breakpoints.Add(3);                        // set and removed again while running
        await d.UpdateBreakpointsAsync();
        thing.SetInputs(0x0F);
        await UntilPaused(thing, d);
        await d.ContinueAsync();
        await RunPolling(thing, d, 0.02);
        d.Breakpoints.Clear();
        await d.UpdateBreakpointsAsync();
        thing.SetInputs(0xF0);
        await RunPolling(thing, d, 0.05);
        await d.RefreshAsync();
        Assert.Equal(ThingRunState.Running, d.State);
        Assert.Equal(5, Global(d, "n"));
    }

    [Fact]
    public async Task TheDebuggerWorksOnAnLedThing()
    {
        var ledKernel = Kernel.Assemble(Path.Combine(AppContext.BaseDirectory, "firmware"), Board.LedThing);
        var thing = new LedThing();
        thing.Mcu.Load(DigicoolStandIn.Image(DigicoolStandIn.Led).Bytes);
        var link = await ThingLink.ConnectAsync(new PicoLink(new FakePico(thing.Mcu)), "COM9");
        link.Link.Delay = _ => Task.CompletedTask;
        await link.Target.ConnectAsync();
        await link.Programmer.InstallKernelAsync(new[] { Kernel.Image, ledKernel.Image });
        var d = await ThingDebugger.AttachAsync(link, ledKernel);
        var program = Compiler.Compile("DIM n\nON START\n n = 7\n LEDS n\nEND ON\n", Board.LedThing);
        Assert.True(program.Success, string.Join("\n", program.Errors));
        d.Breakpoints.Add(4);
        await d.StartAsync(program, debug: true);
        for (int i = 0; i < 500 && d.State != ThingRunState.Paused; i++)
        {
            thing.Mcu.Run(0.002);
            await d.PollAsync();
        }
        Assert.Equal(ThingRunState.Paused, d.State);
        Assert.Equal(4, d.CurrentLine);
        Assert.Equal("7", d.Globals().Single(v => v.Name == "n").Value.ToString());
        await d.ContinueAsync();
        for (int i = 0; i < 20; i++)
        {
            thing.Mcu.Run(0.002);
            await d.PollAsync();
        }
        thing.TakeBrightness();
        thing.Mcu.Run(0.02);
        var seen = thing.TakeBrightness();
        Assert.True(seen[0] > 0.05 && seen[1] > 0.05 && seen[2] > 0.05 && seen[3] < 0.01);
    }
}
