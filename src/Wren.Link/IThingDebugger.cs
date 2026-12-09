using Wren.Script;

namespace Wren.Link;

/// <summary>
/// Runs and debugs a BASIC program on a real board: a Thing over SWIM (<see cref="ThingDebugger"/>)
/// or Wren 24 over its USB serial port (<see cref="KernelDebugger"/>). Its calls talk to the
/// board and take milliseconds; call them off the UI thread.
/// </summary>
public interface IThingDebugger : IDisposable
{
    /// <summary>Messages for the user as the work goes.</summary>
    event Action<string>? Progress;

    /// <summary>Source lines with a breakpoint. Call UpdateBreakpoints after changing them.</summary>
    HashSet<int> Breakpoints { get; }

    /// <summary>The breakpoint lines the board holds now (it holds a limited number).</summary>
    IReadOnlyList<int> ArmedBreakpoints { get; }

    ThingRunState State { get; }

    /// <summary>The board's serial port has gone: it was unplugged.</summary>
    bool Vanished { get; }

    /// <summary>The serial port in use; null for an ST-LINK.</summary>
    string? PortName { get; }

    CompiledProgram? Program { get; }

    /// <summary>
    /// Uploads the program if the board holds anything else, then starts it: under the
    /// debugger (stopping at the first statement when stopAtFirst, or at line runTo), or on
    /// its own (debug false: left running, and this debugger is done).
    /// </summary>
    void Start(CompiledProgram compiled, bool debug, bool stopAtFirst = false, int runTo = 0);

    /// <summary>Checks whether the program has stopped; call it often while running or stepping.</summary>
    void Poll();

    /// <summary>Reads the variables while the program runs.</summary>
    void Refresh();

    void Continue();
    void StepInto();
    void StepOver();
    void StepOut();
    void RunToCursor(int line);

    /// <summary>Break All: stops the program at the next statement it starts.</summary>
    void Pause();

    /// <summary>Stops debugging, leaving the program running on its own.</summary>
    void Stop();

    /// <summary>Call after changing Breakpoints.</summary>
    void UpdateBreakpoints();

    /// <summary>The line about to run, when paused at a statement; 0 otherwise.</summary>
    int CurrentLine { get; }

    RoutineInfo? CurrentRoutine { get; }
    int CallDepth { get; }
    int Fault { get; }
    int EventValue { get; }
    IEnumerable<Variable> Globals();
    IEnumerable<Variable> Locals();
}
