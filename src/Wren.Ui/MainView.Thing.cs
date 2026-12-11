using Avalonia.Threading;
using Wren.Link;
using Wren.Script;

namespace Wren;

/// <summary>
/// The real-board targets (Debug → Target → Thing on the programmer, or Wren 24 on USB): the
/// same keys as the emulator, carried out on the board by an <see cref="IThingDebugger"/>: a
/// <see cref="ThingDebugger"/> over SWIM, or a <see cref="KernelDebugger"/> over Wren 24's USB
/// serial port. Its calls take milliseconds, so they run one after another on a background
/// thread; what the debugger last read is kept in a <see cref="ThingView"/> for the window to show.
/// </summary>
public partial class MainView
{
    private IThingDebugger? thing;
    private Task thingWork = Task.CompletedTask;
    private int thingPending;
    private ThingView? thingView;
    private DateTime thingRefreshed;

    private sealed record ThingView(ThingRunState State, int Line, RoutineInfo? Routine, int Depth, int Fault, int EventValue,
        IReadOnlyList<Variable> Globals, IReadOnlyList<Variable> Locals, IReadOnlyList<int> Armed);

    private bool thingBusy => thingPending > 0;
    private string? thingSeen;
    private DateTime thingPortChecked;

    /// <summary>
    /// How the window reaches the Thing, all on its own: the programmer that worked last if it
    /// is there, else the first one found that answers (Platform.OpenThingAsync). A headless
    /// check of the window replaces it with one on the emulated Thing.
    /// </summary>
    internal static Func<Kernel, string?, Task<IThingDebugger>> OpenThing = async (k, last) =>
    {
        var (d, through) = await Host.Platform.OpenThingAsync(k, last);
        Dispatcher.UIThread.Post(() => SavedSettings.Current.LastProgrammer = through);
        return d;
    };

    /// <summary>How the window reaches Wren 24: the serial port that answered last, else the first whose kernel answers.</summary>
    internal static Func<Kernel, string?, Task<IThingDebugger>> OpenWren24 = async (k, last) =>
    {
        var (d, through) = await Host.Platform.OpenWren24Async(k, last);
        Dispatcher.UIThread.Post(() => SavedSettings.Current.LastWren24Port = through);
        return d;
    };

    /// <summary>A real board is the target: a Thing on the programmer, or Wren 24 on USB.</summary>
    private bool OnThingTarget => Target != RunTarget.Emulator;

    /// <summary>The real board, as a sentence names it.</summary>
    private string RealBoard => Target == RunTarget.Wren24Usb ? "Wren 24" : "the Thing";

    private static ThingView Snapshot(IThingDebugger d) => new(d.State, d.CurrentLine, d.CurrentRoutine, d.CallDepth, d.Fault,
        d.EventValue, d.Globals().ToList(), d.Locals().ToList(), d.ArmedBreakpoints.ToList());

    private static bool Expected(Exception ex) =>
        ex is LinkException or IOException or InvalidOperationException or UnauthorizedAccessException or TimeoutException;

    /// <summary>Queues work for the Thing; done runs on the UI thread with what the work returned.</summary>
    private void ThingQueue(Func<Task<IThingDebugger?>> work, Action<IThingDebugger?>? done = null)
    {
        if (shuttingDown) return;   // Wren is closing: ShutdownAsync no longer waits for new work
        thingPending++;
        thingWork = thingWork.ContinueWith(async _ =>
        {
            IThingDebugger? result = null;
            ThingView? view = null;
            string? error = null;
            try
            {
                result = await work();
                if (result != null) view = Snapshot(result);
            }
            catch (Exception ex) when (Expected(ex))
            {
                error = ex.Message;
            }
            Dispatcher.UIThread.Post(() =>
            {
                thingPending--;
                if (error != null) ThingFailed(error);
                else
                {
                    if (view != null) thingView = view;
                    done?.Invoke(result);
                    FollowThing();
                }
                shownLine = -1;
                UpdateView();
            });
        }, TaskScheduler.Default).Unwrap();
    }

    private void ThingDo(Func<IThingDebugger, Task> action, Action? done = null)
    {
        var d = thing;
        if (d == null) return;
        ThingQueue(async () =>
        {
            await action(d);
            return d;
        }, _ => done?.Invoke());
    }

    /// <summary>A failure the app caught at its last line of defence (App), shown in the Messages pane.</summary>
    public void Report(string text) => Say(text);

    private void Say(string text) => Dispatcher.UIThread.Post(() =>
    {
        messages.Add(text);
        UpdateView();
    });

    private void ThingFailed(string error)
    {
        messages.Add($"{(Target == RunTarget.Wren24Usb ? "Wren 24" : "The Thing")}: {error}");
        var d = thing;
        thing = null;
        thingView = null;
        TellProgrammerWindow();
        if (d != null) Task.Run(() =>
        {
            try { d.Dispose(); }
            catch (Exception ex) when (Expected(ex)) { }
        });
        SetMode(Mode.Design);
    }

    /// <summary>Tells the Firmware window whether this window holds the Thing.</summary>
    private void TellProgrammerWindow() => firmwareView?.HeldByMainWindow(thing is ThingDebugger, () =>
    {
        ThingStop();
        UpdateView();
    });

    /// <summary>The window's mode follows the debugger's state after each call.</summary>
    private void FollowThing()
    {
        if (thing == null || thingView == null) return;
        var v = thingView;
        string seen = $"{v.State} line {v.Line} depth {v.Depth} fault {v.Fault} armed [{string.Join(", ", v.Armed)}]";
        if (seen != thingSeen) DiagnosticLog.Write($"Thing: {seen}");
        thingSeen = seen;
        if (thingView.State == ThingRunState.Paused) mode = Mode.Paused;
        else if (thingView.State == ThingRunState.Stepping) mode = Mode.Stepping;
        else if (mode != Mode.Design) mode = Mode.Debugging;
    }

    /// <summary>
    /// F5 or Ctrl+F5 from a stopped program: builds if needed, takes the
    /// programmer (from the Firmware window too), uploads the program only if the Thing holds
    /// something else, and starts it, under the debugger or on its own.
    /// </summary>
    private void ThingStart(bool debug)
    {
        if (kernel == null || thing != null) return;
        bool usb = Target == RunTarget.Wren24Usb;
        if (usb && boardChoice != BoardChoice.Wren24)
        {
            messages.Add(boardChoice == BoardChoice.Wren24Inputs
                ? "Wren 24 with 8 inputs runs the OLED Thing's kernel, which has no USB link: choose Target → Thing on the programmer, or Board → Wren 24, USB debugging."
                : "The target is Wren 24 on USB: choose Board → Wren 24, USB debugging, so the program is built for it.");
            return;
        }
        if (!BuildIfNeeded()) return;
        var program = built!;
        var k = kernel;
        string? last = usb ? SavedSettings.Current.LastWren24Port : SavedSettings.Current.LastProgrammer;
        var open = usb ? OpenWren24 : OpenThing;
        var lines = session?.Breakpoints.ToList() ?? new List<int>();
        var firmware = usb ? null : firmwareView;
        var released = firmwareReleasing;
        messages.Add(debug ? $"Starting the program on {RealBoard}, with the debugger…" : $"Starting the program on {RealBoard}…");
        SetMode(debug ? Mode.Debugging : Mode.Design);
        thingView = null;
        ThingQueue(async () =>
        {
            // The Firmware window lets go of the programmer first, or finishes letting go as it closed.
            if (firmware != null) await Dispatcher.UIThread.InvokeAsync(firmware.ReleaseThingAsync);
            if (!usb) await released;
            var d = await open(k, last);
            try
            {
                d.Progress += Say;
                d.Breakpoints.UnionWith(lines);
                await d.StartAsync(program, debug);
            }
            catch
            {
                d.Dispose();
                throw;
            }
            if (debug) return d;
            d.Dispose();
            return null;
        }, d =>
        {
            thing = d;
            TellProgrammerWindow();
            if ((usb ? SavedSettings.Current.LastWren24Port : SavedSettings.Current.LastProgrammer) is string through) messages.Add($"Through {through}.");
            if (!debug) messages.Add($"{(usb ? "Wren 24" : "The Thing")} is running the program.");
            else WarnIfTooManyBreakpoints();
        });
    }

    /// <summary>Shift+F5: the debugger lets go, and the Thing runs the program on its own.</summary>
    private void ThingStop(Action? then = null)
    {
        var d = thing;
        if (d == null)
        {
            SetMode(Mode.Design);
            then?.Invoke();
            return;
        }
        thing = null;
        ThingQueue(async () =>
        {
            try
            {
                await d.StopAsync();
            }
            finally
            {
                d.Dispose();                           // the port is closed whatever Stop met
            }
            return null;
        }, _ =>
        {
            messages.Add($"Debugging stopped: {RealBoard} runs the program on its own.");
            thingView = null;
            TellProgrammerWindow();
            SetMode(Mode.Design);
            then?.Invoke();
        });
    }

    /// <summary>Every tick while a program runs or steps on the Thing: check for a stop, and read the variables a few times a second.</summary>
    private void ThingTick()
    {
        if (thing == null || thingBusy) return;
        if (DateTime.Now - thingPortChecked > TimeSpan.FromSeconds(1))
        {
            thingPortChecked = DateTime.Now;
            if (thing.Vanished)
            {
                ThingFailed(Target == RunTarget.Wren24Usb
                    ? $"Wren 24 on {thing.PortName} was unplugged. Plug it in again and press F5."
                    : $"the programmer on {thing.PortName} was unplugged. Plug it in again and press F5.");
                UpdateView();
                return;
            }
        }
        if (mode == Mode.Debugging && DateTime.Now - thingRefreshed > TimeSpan.FromMilliseconds(250))
        {
            thingRefreshed = DateTime.Now;
            ThingDo(d => d.RefreshAsync());
        }
        else if (mode is Mode.Debugging or Mode.Stepping) ThingDo(d => d.PollAsync());
    }

    private void ThingBreakpointsChanged()
    {
        if (thing == null || session == null) return;
        var lines = session.Breakpoints.ToList();
        ThingDo(d =>
        {
            d.Breakpoints.Clear();
            d.Breakpoints.UnionWith(lines);
            return d.UpdateBreakpointsAsync();
        }, WarnIfTooManyBreakpoints);
    }

    private void WarnIfTooManyBreakpoints()
    {
        var program = built;
        if (session == null || program == null || thingView == null) return;
        int withStatements = session.Breakpoints.Count(l => program.Lines.Any(p => p.Line == l));
        int held = thing is KernelDebugger ? KernelDebugger.MaxBreakpoints - 1 : 2;
        if (withStatements > held)
            messages.Add(thing is KernelDebugger
                ? $"Wren 24's kernel holds {held} breakpoints: it stops at lines {string.Join(", ", thingView.Armed)}. The emulator stops at them all."
                : $"The Thing has two hardware breakpoints: it stops at line{(thingView.Armed.Count == 1 ? "" : "s")} " +
                  $"{string.Join(" and ", thingView.Armed)}. The emulator stops at them all.");
    }

    // ---- What the window shows on the Thing target ----

    private string ThingNow(int current)
    {
        var v = thingView;
        if (thingBusy && v == null) return $"Talking to {RealBoard}…";
        if (v == null) return "";
        if (v.Fault != 0)
        {
            string what = v.Fault < FaultNames.Length ? FaultNames[v.Fault] : $"fault {v.Fault}";
            return $"The program stopped: {what} (ERR {v.Fault}).";
        }
        if (mode == Mode.Debugging) return $"Running on {RealBoard}.";
        if (current == 0) return $"Waiting for an event on {RealBoard}.";
        string where = v.Routine == null ? "" : $"In {v.Routine.Name}";
        if (v.Routine != null && v.Routine.Name.StartsWith("ON ") && v.Depth == 0) where += $", VALUE = {v.EventValue} (${v.EventValue:X2})";
        if (v.Depth > 0) where += $", {v.Depth} call{(v.Depth == 1 ? "" : "s")} deep";
        return $"{where} (on {RealBoard}).\nNext: line {current}.";
    }

    private string ThingVariables()
    {
        var v = thingView;
        if (v == null) return "";
        var lines = v.Globals.Select(g => $"{g.Name} = {g.Value}").ToList();
        if (lines.Count == 0) lines.Add("(no global variables)");
        if (mode == Mode.Paused && v.Locals.Count > 0 && v.Routine != null)
        {
            lines.Add("");
            lines.Add($"In {v.Routine.Name}:");
            lines.AddRange(v.Locals.Select(l => $"  {l.Name} = {l.Value}"));
        }
        return string.Join("\n", lines);
    }
}
