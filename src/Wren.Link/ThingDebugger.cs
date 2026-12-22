using Wren.Script;

namespace Wren.Link;

/// <summary>Where a program on a real Thing stands.</summary>
public enum ThingRunState { Running, Paused, Stepping }

/// <summary>
/// Runs and debugs a BASIC program on a real Thing over SWIM, with the chip's debug module
/// (UM0470 chapter 4) and no kernel code:
/// <list type="bullet">
/// <item>A line breakpoint is a data-read breakpoint on the line's first bytecode in flash,
/// where the VM fetches it. The chip has two, so at most two lines at a time.</item>
/// <item>Stepping and pausing use an instruction breakpoint on the kernel's vm_next, the
/// start of every VM instruction, and stop at the next statement as the emulator does.</item>
/// <item>The variables are read from RAM while the CPU is stalled; a running program is
/// stalled briefly for each read, with the 1 ms tick frozen meanwhile (DM_ENFCTR).</item>
/// </list>
/// The CPU is stalled for every read and decision, so its calls are slow (milliseconds);
/// call them off the UI thread.
/// </summary>
public sealed class ThingDebugger : IThingDebugger
{
    private const int DmBk1 = 0x7F90, DmBk2 = 0x7F93, DmCr1 = 0x7F96, DmCsr1 = 0x7F98, DmCsr2 = 0x7F99, DmEnfctr = 0x7F9A;
    private const int CpuX = 0x7F04;
    private const byte Stall = 0x08, BreakFlags = 0x06;
    private const byte DataReadOnEither = 0x24, InstructionFetchOnEither = 0x28;
    private const int CpuPc = 0x7F01;
    private const byte CsrDebug = 0xA0;            // SAFE_MASK, SWIM_DM; PRI clear so reads do not stall the CPU (HS added at high speed)

    private enum StepKind { None, Into, Over, Out }

    private readonly ThingLink link;
    private readonly Kernel kernel;
    private readonly ProgramView view;
    private readonly int vmNext;
    private readonly int vmDone;
    private readonly byte[] ram = new byte[1024];
    private CompiledProgram? program;
    private IReadOnlyList<int> blocks = Array.Empty<int>();
    private StoreLayout store = StoreLayout.Version3;
    private HashSet<int> statementStarts = new();
    private StepKind step;
    private int stepDepth;
    private int targetLine;
    private int skipVpc = -1;
    private bool pausedAtStatement;
    private bool pausedBeforeFetch;
    private bool started;

    public ThingDebugger(ThingLink link, Kernel kernel)
    {
        this.link = link;
        this.kernel = kernel;
        view = new ProgramView(kernel);
        vmNext = kernel.Symbol("vm_next");
        vmDone = kernel.Symbol("vm_done");
    }

    /// <summary>Messages for the user as the work goes.</summary>
    public event Action<string>? Progress
    {
        add => link.Programmer.Progress += value;
        remove => link.Programmer.Progress -= value;
    }

    /// <summary>Source lines with a breakpoint. Call UpdateBreakpoints after changing them.</summary>
    public HashSet<int> Breakpoints { get; } = new();

    /// <summary>The breakpoints the chip holds now: the first two lines with a statement.</summary>
    public IReadOnlyList<int> ArmedBreakpoints { get; private set; } = Array.Empty<int>();

    public ThingRunState State { get; private set; }

    /// <summary>The programmer's serial port has gone: it was unplugged.</summary>
    public bool Vanished => link.Vanished;

    /// <summary>The programmer's serial port; null for an ST-LINK.</summary>
    public string? PortName => link.PortName;
    public CompiledProgram? Program => program;

    /// <summary>
    /// Opens the programmer, connects to the Thing (its CPU stalled) and checks it runs this
    /// Wren's kernel: one whose info block says the current program store, for the kernel's board.
    /// </summary>
    public static async Task<ThingDebugger> OpenAsync(ProgrammerInfo programmer, Kernel kernel) => await AttachAsync(await ThingLink.OpenAsync(programmer), kernel);

    /// <summary>
    /// Finds the programmer on its own: tries the one that worked last, then every other one
    /// found (Raspberry Pi boards and ST-LINKs first), and uses the first that answers as a
    /// programmer; ports that are something else are passed over. Found says which it was.
    /// </summary>
    public static async Task<(ThingDebugger Debugger, ProgrammerInfo Found)> FindAsync(Kernel kernel, string? last)
    {
        var all = ThingLink.Find(out _).Where(p => p is not Wren24PortInfo).ToList();   // its own USB port is no programmer
        int preferred = ThingLink.Preferred(all, last);
        var order = preferred < 0 ? all.ToList() : all.Skip(preferred).Take(1).Concat(all.Where((_, i) => i != preferred)).ToList();
        var tried = new List<string>();
        foreach (var programmer in order)
        {
            ThingLink link;
            try
            {
                link = await ThingLink.OpenAsync(programmer);
            }
            catch (LinkException ex) when (!ex.Message.Contains("already open in Wren", StringComparison.Ordinal))
            {
                tried.Add(programmer.ToString()!);
                continue;
            }
            return (await AttachAsync(link, kernel), programmer);
        }
        throw new LinkException(tried.Count == 0
            ? "no programmer is plugged in (a Pico shows in Device Manager under Ports, an ST-LINK under Universal Serial Bus devices)."
            : $"no programmer answered on {string.Join(", ", tried)}.");
    }

    /// <summary>Connects to the Thing through an open programmer and checks its kernel; closes the programmer if that fails.</summary>
    public static async Task<ThingDebugger> AttachAsync(ThingLink link, Kernel kernel)
    {
        try
        {
            await link.Target.ConnectAsync();
            if (link.Target.NoAccess)
                throw new LinkException("The Thing refuses memory access (read-out protection?): see Tools → Firmware….");
            var info = await link.Programmer.ReadInfoAsync();
            if (info == null || await link.Programmer.CurrentStoreAsync() == null)
                throw new LinkException("The board does not run this Wren's kernel: install it with Tools → Firmware… first.");
            if (info.Board != kernel.Board)
                throw new LinkException(info.Board == Board.LedThing
                    ? "this is an LED Thing: choose Board → LED Thing, so the program is built for it."
                    : "this is an OLED Thing: choose Board → OLED Thing, so the program is built for it.");
            return new ThingDebugger(link, kernel);
        }
        catch
        {
            link.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Uploads the program if the Thing holds anything else, then starts it: under the
    /// debugger (reset with the debug module on, stopping at the first statement when
    /// stopAtFirst, or at line runTo), or on its own (debug false: the Thing is reset, left running, and this
    /// debugger is done).
    /// </summary>
    public async Task StartAsync(CompiledProgram compiled, bool debug, bool stopAtFirst = false, int runTo = 0)
    {
        program = compiled;
        statementStarts = compiled.Lines.Select(l => l.Address).ToHashSet();
        await link.Programmer.UploadIfChangedAsync(compiled.Image);
        store = StoreLayout.For(kernel.Board);
        blocks = store.ProgramBlocks(await link.Target.ReadAsync(ProgramStore.FatAddress, ProgramStore.FatSize));
        if (!debug)
        {
            Trace("Start: without debugging");
            await link.Programmer.RunAsync();
            return;
        }
        // A reset with SWIM kept: the debug module's registers return to their reset values
        // and the CPU waits at the reset vector (UM0470 4.3.1).
        Trace("Start: reset with the debug module on");
        await link.Target.ResetKeepingSwimAsync(CsrDebug);      // HS kept: an ST-LINK stays at high speed
        await link.Target.WriteByteAsync(DmEnfctr, 0xFE);         // TIM4 frozen while stalled: MILLIS and EVERY pause too
        skipVpc = -1;
        pausedAtStatement = pausedBeforeFetch = false;
        targetLine = runTo;
        started = true;
        Trace($"Start: debug, stopAtFirst {stopAtFirst}, runTo {runTo}, breakpoints [{string.Join(", ", Breakpoints.OrderBy(l => l))}], blocks [{string.Join(" ", blocks)}]");
        if (stopAtFirst) await GoAsync(StepKind.Into, 0, ThingRunState.Stepping);
        else await GoAsync(StepKind.None, 0, ThingRunState.Running);
    }

    // ---- Running ----

    /// <summary>Checks whether the program has stopped (a breakpoint or a step); call it often while running or stepping.</summary>
    public async Task PollAsync()
    {
        if (State == ThingRunState.Paused || await AsleepAsync()) return;
        if ((await link.Target.ReadByteAsync(DmCsr2) & Stall) != 0) await StoppedAsync();
    }

    /// <summary>
    /// Reads the variables while the program runs, without stopping it: SWIM reads RAM beside
    /// the running CPU (PRI clear), so the kernel's tick, and the LED Thing's scan, never pause.
    /// A word read as the program writes it can be torn; the next refresh puts it right.
    /// </summary>
    public async Task RefreshAsync()
    {
        if (State == ThingRunState.Paused || await AsleepAsync()) return;
        if ((await link.Target.ReadByteAsync(DmCsr2) & Stall) != 0)
        {
            await StoppedAsync();
            return;
        }
        await ReadRamAsync();
        if ((await link.Target.ReadByteAsync(DmCsr2) & Stall) != 0)
        {
            await StoppedAsync();                                 // a breakpoint came while reading
            return;
        }
        if (view.Fault(Read) != 0)
        {
            Trace($"Refresh: the program faulted (ERR {view.Fault(Read)}) at vpc ${Vpc:X4}");
            State = ThingRunState.Paused;              // the kernel idles, showing the fault (left running, so the LED Thing's scan goes on)
            pausedAtStatement = pausedBeforeFetch = false;
        }
    }

    public async Task ContinueAsync()
    {
        if (State != ThingRunState.Paused) return;
        await GoAsync(StepKind.None, 0, ThingRunState.Running);
    }

    public Task StepIntoAsync() => StepFromPauseAsync(StepKind.Into);
    public Task StepOverAsync() => StepFromPauseAsync(StepKind.Over);
    public Task StepOutAsync() => StepFromPauseAsync(StepKind.Out);

    /// <summary>Runs until line starts (or a breakpoint).</summary>
    public async Task RunToCursorAsync(int line)
    {
        if (State != ThingRunState.Paused) return;
        targetLine = line;
        await GoAsync(StepKind.None, 0, ThingRunState.Running);
    }

    /// <summary>Break All: stops the program at the next statement it starts.</summary>
    public async Task PauseAsync()
    {
        if (State == ThingRunState.Paused) return;
        Trace("Pause");
        await link.Target.WriteByteAsync(DmCsr2, Stall);
        if ((await link.Target.ReadByteAsync(DmCsr1) & BreakFlags) != 0)
        {
            await StoppedAsync();
            if (State == ThingRunState.Paused) return;
            await link.Target.WriteByteAsync(DmCsr2, Stall);
        }
        await ReadRamAsync();
        await GoAsync(StepKind.Into, 0, ThingRunState.Stepping);
    }

    /// <summary>
    /// Stops debugging: the debug module's breakpoints off, the Thing reset and left running
    /// its program on its own, and the programmer let go.
    /// </summary>
    public async Task StopAsync()
    {
        Trace("Stop");
        await link.Target.WriteByteAsync(DmCr1, 0x00);
        await link.Target.WriteByteAsync(DmEnfctr, 0xFF);
        await link.Programmer.RunAsync();
    }

    /// <summary>Call after changing Breakpoints: re-arms the chip if the program is running.</summary>
    public async Task UpdateBreakpointsAsync()
    {
        if (!started) return;
        Trace($"UpdateBreakpoints: [{string.Join(", ", Breakpoints.OrderBy(l => l))}] while {State}, step {step}");
        if (State == ThingRunState.Running && step == StepKind.None)
        {
            await link.Target.WriteByteAsync(DmCsr2, Stall);
            if ((await link.Target.ReadByteAsync(DmCsr1) & BreakFlags) != 0)
            {
                await StoppedAsync();
                return;
            }
            await ArmAsync();
            await link.Target.WriteByteAsync(DmCsr2, 0x00);
        }
        else ArmedBreakpoints = Lines(Breakpoints).Take(2).ToList();
    }

    private async Task StepFromPauseAsync(StepKind kind)
    {
        if (State != ThingRunState.Paused) return;
        await GoAsync(kind, CallDepth, ThingRunState.Stepping);
    }

    /// <summary>Arms the chip for the next stop and lets the CPU run.</summary>
    private async Task GoAsync(StepKind kind, int depth, ThingRunState state)
    {
        step = kind;
        stepDepth = depth;
        // Leaving a pause before a statement's first bytecode is fetched (a step stopped
        // there), the breakpoint on that bytecode must not stop the program again at once.
        skipVpc = State == ThingRunState.Paused && pausedBeforeFetch ? Vpc : -1;
        Trace($"Go: {kind}, depth {depth}, → {state}, skipVpc {(skipVpc < 0 ? "none" : $"${skipVpc:X4}")}");
        await ArmAsync();
        State = state;
        await link.Target.WriteByteAsync(DmCsr2, 0x00);
    }

    private async Task ArmAsync()
    {
        if (step != StepKind.None)
        {
            await WriteAddressAsync(DmBk1, vmNext);
            await WriteAddressAsync(DmBk2, vmDone);                // the handler finishing
            await link.Target.WriteByteAsync(DmCr1, InstructionFetchOnEither);
            Trace("Arm: instruction break on vm_next and vm_done (stepping)");
            return;
        }
        var lines = Lines(Breakpoints).ToList();
        if (targetLine > 0 && program!.Lines.Any(l => l.Line == targetLine)) lines.Insert(0, targetLine);
        var armed = lines.Distinct().Take(2).ToList();
        ArmedBreakpoints = Lines(Breakpoints).Take(2).ToList();
        if (armed.Count == 0)
        {
            await link.Target.WriteByteAsync(DmCr1, 0x00);
            Trace("Arm: no breakpoints");
            return;
        }
        await WriteAddressAsync(DmBk1, Physical(FirstAddress(armed[0])));
        await WriteAddressAsync(DmBk2, Physical(FirstAddress(armed[^1])));
        await link.Target.WriteByteAsync(DmCr1, DataReadOnEither);
        Trace($"Arm: data read at line {armed[0]} (${Physical(FirstAddress(armed[0])):X4}) and line {armed[^1]} (${Physical(FirstAddress(armed[^1])):X4})" +
            (targetLine > 0 ? $", run to line {targetLine}" : ""));
    }

    /// <summary>The CPU is stalled: decide whether this is a stop for the user, or go on.</summary>
    private async Task StoppedAsync()
    {
        await ReadRamAsync();
        int vpc = Vpc;
        bool atStatement = statementStarts.Contains(vpc);
        if (DiagnosticLog.Enabled)
            Trace($"Stalled: PC ${(await PcAsync()):X6}{((await PcAsync()) == vmNext ? " (vm_next)" : (await PcAsync()) == vmDone ? " (vm_done)" : "")}, vpc ${vpc:X4}" +
                $"{(atStatement ? $" (line {program!.LineAt(vpc)})" : "")}, depth {CallDepth}, step {step}/{stepDepth}");
        if (step != StepKind.None && (step == StepKind.Into || stepDepth > 0) && (await PcAsync()) == vmDone)
        {
            await link.Target.WriteByteAsync(DmCsr2, 0x00);       // a handler finished: F11 waits for the next statement anywhere
            Trace("  → the handler finished; the step waits for the next statement");
            return;
        }
        if (step != StepKind.None && (await PcAsync()) == vmDone)
        {
            // Stepped over or out of the end of an event handler: there is no caller, so the
            // program runs on, stopping only at breakpoints (as Visual Studio does).
            Trace("  → stepped off the end of the handler: runs on");
            step = StepKind.None;
            await ArmAsync();
            State = ThingRunState.Running;
            await link.Target.WriteByteAsync(DmCsr2, 0x00);
            return;
        }
        bool stop;
        if (step != StepKind.None)
        {
            // Stalled before vm_next: the VM is about to fetch the instruction at vpc.
            int line = atStatement ? program!.LineAt(vpc) : 0;
            int depth = CallDepth;
            stop = atStatement && (step switch
            {
                StepKind.Over => depth <= stepDepth,
                StepKind.Out => depth < stepDepth,
                _ => true,
            } || Breakpoints.Contains(line));
        }
        else
        {
            // Stalled after a data read of a breakpoint's address: a stop only if it was the
            // VM fetching that statement (not, say, the start-up check reading the program).
            byte[] x = await link.Target.ReadAsync(CpuX, 2);
            bool fetching = atStatement && ((x[0] << 8) | x[1]) == Physical(vpc);
            int line = fetching ? program!.LineAt(vpc) : 0;
            stop = fetching && vpc != skipVpc && (Breakpoints.Contains(line) || line == targetLine);
            if (fetching && vpc == skipVpc) skipVpc = -1;
        }
        Trace(stop ? $"  → paused at line {program!.LineAt(vpc)}" : "  → runs on");
        if (stop)
        {
            State = ThingRunState.Paused;
            pausedAtStatement = true;
            pausedBeforeFetch = step != StepKind.None;
            targetLine = 0;
            step = StepKind.None;
            skipVpc = -1;
            await ArmAsync();
            return;
        }
        await link.Target.WriteByteAsync(DmCsr2, 0x00);
    }

    /// <summary>
    /// The chip asleep in WFI (SWIM_CSR's NO_ACCESS): SWIM cannot reach its RAM or debug module
    /// (UM0470 3.8). Wren's kernel never sleeps for this reason; an older one did. A sleeping
    /// chip cannot have stopped at a breakpoint, so there is nothing to check.
    /// </summary>
    private async Task<bool> AsleepAsync() => (await link.Target.ReadByteAsync(SwimTarget.SwimCsr) & 0x40) != 0;

    // ---- Where the program is ----

    private int Vpc => view.Vpc(Read);

    /// <summary>Where the stalled CPU is (PCE, PCH, PCL at $7F01).</summary>
    private async Task<int> PcAsync()
    {
        byte[] pc = await link.Target.ReadAsync(CpuPc, 3);
        return (pc[0] << 16) | (pc[1] << 8) | pc[2];
    }

    /// <summary>The line about to run, when paused at a statement; 0 otherwise.</summary>
    public int CurrentLine => State == ThingRunState.Paused && pausedAtStatement && program != null ? program.LineAt(Vpc) : 0;

    public RoutineInfo? CurrentRoutine => CurrentLine > 0 ? program?.RoutineAt(Vpc) : null;
    public int CallDepth => view.CallDepth(Read);
    public int Fault => view.Fault(Read);
    public int EventValue => view.EventValue(Read);
    public IEnumerable<Variable> Globals() => program == null ? Enumerable.Empty<Variable>() : view.Globals(program, Read);
    public IEnumerable<Variable> Locals() => CurrentRoutine is { } routine ? view.Locals(routine, Read) : Enumerable.Empty<Variable>();

    private byte Read(int address) => address >= 0 && address < ram.Length ? ram[address] : (byte)0;

    /// <summary>Kernel variables and the call stack, the program's variables, the CPU stack with the values.</summary>
    private async Task ReadRamAsync()
    {
        foreach (var (start, length) in new[] { (0x000, 0x100), (0x200, 0x100), (0x300, 0x100) })
            Array.Copy(await link.Target.ReadAsync(start, length), 0, ram, start, length);
    }

    private IEnumerable<int> Lines(IEnumerable<int> lines) =>
        program == null ? Enumerable.Empty<int>() : lines.Where(l => program.Lines.Any(p => p.Line == l)).OrderBy(l => l);

    private int FirstAddress(int line) => program!.Lines.First(l => l.Line == line).Address;

    /// <summary>Where program address a sits in flash, through the program table's chain.</summary>
    private int Physical(int a) => store.BlockAddress(blocks[a / ProgramStore.BlockSize]) + a % ProgramStore.BlockSize;

    private async Task WriteAddressAsync(int register, int address)
    {
        await link.Target.WriteByteAsync(register, (byte)(address >> 16));
        await link.Target.WriteByteAsync(register + 1, (byte)(address >> 8));
        await link.Target.WriteByteAsync(register + 2, (byte)address);
    }

    private static void Trace(string text) => DiagnosticLog.Write($"Debugger: {text}");

    public void Dispose() => link.Dispose();
}
