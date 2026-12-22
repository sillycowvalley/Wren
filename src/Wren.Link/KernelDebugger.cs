using Wren.Script;

namespace Wren.Link;

/// <summary>
/// Runs and debugs a BASIC program on Wren 24 over its USB serial port, with the kernel's
/// own debugging (firmware/kernel/Serial.inc) and no programmer:
/// <list type="bullet">
/// <item>A line breakpoint is the program address of the line's first statement in the
/// kernel's table, which it checks before each instruction: up to 8 lines.</item>
/// <item>A step runs one instruction at a time (t) until a statement starts. Stepping over
/// or out of a call sets a breakpoint on the call's return address and runs to it.</item>
/// <item>The variables are read from RAM while the program runs or is stopped: the kernel
/// answers from its receive interrupt.</item>
/// </list>
/// The kernel says when the program stops (its B frame); <see cref="PollAsync"/> reads it.
/// </summary>
public sealed class KernelDebugger : IThingDebugger
{
    public const int MaxBreakpoints = 8;

    private enum StepKind { None, Into, Over, Out }

    private readonly KernelLink link;
    private readonly Kernel kernel;
    private readonly ProgramView view;
    private readonly int vmFault;
    private readonly byte[] ram = new byte[1024];
    private CompiledProgram? program;
    private HashSet<int> statementStarts = new();
    private StepKind step;
    private int stepDepth;
    private int targetLine;
    private int returnBreak = -1;
    private bool pausedAtStatement;
    private bool started;

    public KernelDebugger(KernelLink link, Kernel kernel)
    {
        this.link = link;
        this.kernel = kernel;
        view = new ProgramView(kernel);
        vmFault = kernel.Symbol("vm_fault");
    }

    public event Action<string>? Progress
    {
        add => link.Progress += value;
        remove => link.Progress -= value;
    }

    public KernelLink Link => link;
    public HashSet<int> Breakpoints { get; } = new();
    public IReadOnlyList<int> ArmedBreakpoints { get; private set; } = Array.Empty<int>();
    public ThingRunState State { get; private set; }
    public bool Vanished => link.Port.Vanished;
    public string? PortName => link.Port.Name;
    public CompiledProgram? Program => program;

    // ---- Opening ----

    /// <summary>Opens a serial port and checks Wren 24's kernel answers on it.</summary>
    public static KernelDebugger Open(string portName, Kernel kernel) => Attach(new KernelLink(new SerialKernelPort(portName)), kernel);

    /// <summary>
    /// Finds Wren 24 on its own: the port that worked last, then the others (WCH's first),
    /// the first whose kernel answers. found names it. A board that answers but cannot be used
    /// (its kernel is another version, say) is named with the reason.
    /// </summary>
    public static KernelDebugger Find(Kernel kernel, string? last, out KernelPortInfo found)
    {
        var all = SerialKernelPort.Find();
        var order = all.Where(p => p.ToString() == last || p.Port == last).Concat(all.Where(p => p.ToString() != last && p.Port != last)).ToList();
        return Find(kernel, order, port => new SerialKernelPort(port), out found);
    }

    /// <summary>The first of the ports, in order, whose kernel answers and is this Wren's version.</summary>
    public static KernelDebugger Find(Kernel kernel, IEnumerable<KernelPortInfo> order, Func<string, IKernelPort> open, out KernelPortInfo found)
    {
        var tried = new List<string>();
        string? refused = null;
        foreach (var candidate in order)
        {
            KernelLink? link = null;
            bool answered = false;
            try
            {
                link = new KernelLink(open(candidate.Port)) { AnswerTimeout = 100 };
                link.Hello();
                answered = true;
                var debugger = Attach(link, kernel);
                link.AnswerTimeout = 250;
                found = candidate;
                return debugger;
            }
            catch (LinkException ex)
            {
                link?.Dispose();
                tried.Add(candidate.Port);
                if (answered) refused ??= $"on {candidate.Port}: {ex.Message}";
            }
        }
        if (refused != null) throw new LinkException(refused);
        throw new LinkException(tried.Count == 0
            ? "no serial port is listed: plug Wren 24 in (it shows in Device Manager under Ports as a USB-SERIAL CH343)."
            : $"Wren 24's kernel did not answer on {string.Join(", ", tried)}. Unplug its USB cable, plug it in again and try once more. " +
              "If it still does not answer, install the kernel over SWIM: Board → Wren 24, USB debugging, then Tools → Firmware….");
    }

    /// <summary>Checks the kernel on an open link is this Wren's Wren 24 kernel; closes the link if not.</summary>
    public static KernelDebugger Attach(KernelLink link, Kernel kernel)
    {
        try
        {
            var hello = link.Hello();
            if (hello.Board != Board.Wren24)
                throw new LinkException("this is not Wren 24: Things are debugged through a programmer.");
            if (hello.Info?.Layout != KernelLink.Store
                || hello.KernelVersion != kernel.Symbol("KERNEL_VERSION"))
                throw new LinkException("Wren 24 does not run this Wren's kernel: install it over SWIM with Tools → Firmware… first.");
            return new KernelDebugger(link, kernel);
        }
        catch
        {
            link.Dispose();
            throw;
        }
    }

    // ---- IThingDebugger: each call does its work before it returns (the serial port waits for its answers) ----

    public Task StartAsync(CompiledProgram compiled, bool debug, bool stopAtFirst = false, int runTo = 0) =>
        Done(() => Start(compiled, debug, stopAtFirst, runTo));
    public Task PollAsync() => Done(Poll);
    public Task RefreshAsync() => Done(Refresh);
    public Task ContinueAsync() => Done(Continue);
    public Task RunToCursorAsync(int line) => Done(() => RunToCursor(line));
    public Task PauseAsync() => Done(Pause);
    public Task StopAsync() => Done(Stop);
    public Task UpdateBreakpointsAsync() => Done(UpdateBreakpoints);

    private static Task Done(Action work)
    {
        work();
        return Task.CompletedTask;
    }

    // ---- Starting ----

    public void Start(CompiledProgram compiled, bool debug, bool stopAtFirst = false, int runTo = 0)
    {
        program = compiled;
        link.WarnIfAnotherBuild(kernel);
        statementStarts = compiled.Lines.Select(l => l.Address).ToHashSet();
        link.UploadIfChanged(compiled.Image, vmFault);
        returnBreak = -1;
        pausedAtStatement = false;
        if (!debug)
        {
            Trace("Start: without debugging");
            started = false;
            if (!link.Reset()) throw new LinkException("Wren 24 did not start again after its reset.");
            return;
        }
        targetLine = runTo;
        step = stopAtFirst ? StepKind.Into : StepKind.None;
        // A reset clears the kernel's breakpoints; it answers for 100 ms before the program starts.
        bool ok = link.Reset(() =>
        {
            link.SetBreakpoints(Armed());
            if (stopAtFirst) link.Stop();
        });
        if (!ok) throw new LinkException("Wren 24 did not start again after its reset.");
        started = true;
        State = stopAtFirst ? ThingRunState.Stepping : ThingRunState.Running;
        Trace($"Start: debug, stopAtFirst {stopAtFirst}, runTo {runTo}, breakpoints [{string.Join(", ", ArmedBreakpoints)}]");
    }

    // ---- Running ----

    public void Poll()
    {
        if (!started || State == ThingRunState.Paused) return;
        while (link.NextNotice(0) is { } notice)
        {
            if (notice.Cmd == 'B' && notice.Payload.Length == 2)
            {
                Stopped((notice.Payload[0] << 8) | notice.Payload[1]);
                if (State == ThingRunState.Paused) return;
            }
            else if (notice.Cmd == 'R')
            {
                Trace("Poll: the kernel started again by itself; its breakpoints went with its RAM");
                link.SetBreakpoints(Armed());
            }
        }
    }

    public void Refresh()
    {
        if (!started || State == ThingRunState.Paused) return;
        Poll();
        if (State == ThingRunState.Paused) return;
        ReadRam();
        if (view.Fault(Read) != 0)
        {
            Trace($"Refresh: the program faulted (ERR {view.Fault(Read)}) at vpc ${Vpc:X4}");
            State = ThingRunState.Paused;
            pausedAtStatement = false;
        }
    }

    public void Continue()
    {
        if (State != ThingRunState.Paused) return;
        step = StepKind.None;
        Run(ThingRunState.Running);
    }

    public void StepInto() => StepFromPause(StepKind.Into);
    public void StepOver() => StepFromPause(StepKind.Over);
    public void StepOut() => StepFromPause(StepKind.Out);
    public Task StepIntoAsync() => Done(StepInto);
    public Task StepOverAsync() => Done(StepOver);
    public Task StepOutAsync() => Done(StepOut);

    public void RunToCursor(int line)
    {
        if (State != ThingRunState.Paused) return;
        targetLine = line;
        step = StepKind.None;
        Run(ThingRunState.Running);
    }

    public void Pause()
    {
        if (!started || State == ThingRunState.Paused) return;
        Trace("Pause");
        step = StepKind.Into;
        State = ThingRunState.Stepping;
        link.Stop();
    }

    public void Stop()
    {
        Trace("Stop");
        started = false;
        link.SetBreakpoints(Array.Empty<int>());
        link.Go();
    }

    public void UpdateBreakpoints()
    {
        if (!started) return;
        Trace($"UpdateBreakpoints: [{string.Join(", ", Breakpoints.OrderBy(l => l))}] while {State}");
        var armed = Armed();
        if (returnBreak >= 0) armed.Add(returnBreak);
        link.SetBreakpoints(armed);
    }

    private void StepFromPause(StepKind kind)
    {
        if (State != ThingRunState.Paused) return;
        stepDepth = CallDepth;
        if (kind == StepKind.Out && stepDepth == 0)
        {
            // Out of an event handler: there is no caller, so the program runs on.
            step = StepKind.None;
            Run(ThingRunState.Running);
            return;
        }
        step = kind;
        State = ThingRunState.Stepping;
        Trace($"Step {kind} from depth {stepDepth}");
        link.Step();
    }

    private void Run(ThingRunState state)
    {
        link.SetBreakpoints(Armed());
        State = state;
        link.Go();
    }

    /// <summary>The program stopped before the instruction at vpc: a stop for the user, or go on.</summary>
    private void Stopped(int vpc)
    {
        ReadRam();
        bool atStatement = statementStarts.Contains(vpc);
        int line = atStatement ? program!.LineAt(vpc) : 0;
        int depth = CallDepth;
        if (returnBreak >= 0 && vpc == returnBreak)
        {
            returnBreak = -1;
            link.SetBreakpoints(Armed());
        }
        Trace($"Stopped: vpc ${vpc:X4}{(atStatement ? $" (line {line})" : "")}, depth {depth}, step {step}/{stepDepth}");
        switch (step)
        {
            case StepKind.None:
                if (atStatement && (Breakpoints.Contains(line) || line == targetLine)) Paused();
                else link.Go();
                return;
            case StepKind.Into:
                if (atStatement) Paused();
                else link.Step();
                return;
            default:
                bool done = atStatement && (step == StepKind.Over ? depth <= stepDepth : depth < stepDepth);
                if (done || (atStatement && Breakpoints.Contains(line) && returnBreak < 0))
                {
                    Paused();
                    return;
                }
                bool inside = step == StepKind.Over ? depth > stepDepth : depth >= stepDepth;
                if (inside && returnBreak < 0)
                {
                    // In the call (or the routine stepped out of): run to where it returns.
                    int csp = Word(kernel.Symbol("csp"));
                    returnBreak = Word(csp);
                    var armed = Armed();
                    armed.Add(returnBreak);
                    link.SetBreakpoints(armed);
                    link.Go();
                    Trace($"  → runs to the return address ${returnBreak:X4}");
                    return;
                }
                link.Step();
                return;
        }
    }

    private void Paused()
    {
        Trace($"  → paused at line {program!.LineAt(Vpc)}");
        State = ThingRunState.Paused;
        pausedAtStatement = true;
        step = StepKind.None;
        targetLine = 0;
        if (returnBreak >= 0)
        {
            returnBreak = -1;
            link.SetBreakpoints(Armed());
        }
    }

    /// <summary>The program addresses to break at: the run-to line first, then the breakpoint lines; ArmedBreakpoints says which lines.</summary>
    private List<int> Armed()
    {
        if (program == null) return new List<int>();
        var lines = Breakpoints.Where(l => program.Lines.Any(p => p.Line == l)).OrderBy(l => l).ToList();
        int room = MaxBreakpoints - 1;                 // one kept for a step's return address
        var addresses = new List<int>();
        if (targetLine > 0 && program.Lines.Any(l => l.Line == targetLine))
        {
            addresses.Add(FirstAddress(targetLine));
            room--;
        }
        var armed = lines.Take(room).ToList();
        ArmedBreakpoints = armed;
        addresses.AddRange(armed.Select(FirstAddress));
        return addresses.Distinct().ToList();
    }

    private int FirstAddress(int line) => program!.Lines.First(l => l.Line == line).Address;

    // ---- Where the program is ----

    private int Vpc => view.Vpc(Read);

    public int CurrentLine => State == ThingRunState.Paused && pausedAtStatement && program != null ? program.LineAt(Vpc) : 0;
    public RoutineInfo? CurrentRoutine => CurrentLine > 0 ? program?.RoutineAt(Vpc) : null;
    public int CallDepth => view.CallDepth(Read);
    public int Fault => view.Fault(Read);
    public int EventValue => view.EventValue(Read);
    public IEnumerable<Variable> Globals() => program == null ? Enumerable.Empty<Variable>() : view.Globals(program, Read);
    public IEnumerable<Variable> Locals() => CurrentRoutine is { } routine ? view.Locals(routine, Read) : Enumerable.Empty<Variable>();

    private byte Read(int address) => address >= 0 && address < ram.Length ? ram[address] : (byte)0;

    private int Word(int address) => (Read(address) << 8) | Read(address + 1);

    /// <summary>Kernel variables and the call stack, the program's variables, the CPU stack with the values.</summary>
    private void ReadRam()
    {
        foreach (var (start, length) in new[] { (0x000, 0x100), (0x200, 0x100), (0x300, 0x100) })
            Array.Copy(link.Read(start, length), 0, ram, start, length);
    }

    private static void Trace(string text) => DiagnosticLog.Write($"Kernel debugger: {text}");

    public void Dispose() => link.Dispose();
}
