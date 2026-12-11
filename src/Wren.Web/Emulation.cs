using System.Diagnostics;
using Wren.Emu;
using Wren.Script;

namespace Wren.Web;

/// <summary>
/// The emulated Thing on the page: a <see cref="ThingSession"/> run in steps between the
/// browser's frames. The browser has one thread, so each step stops after a few milliseconds
/// of work, and keeps count of how close to real time the emulator keeps up.
/// </summary>
public sealed class Emulation
{
    public static readonly string[] FaultNames =
    {
        "", "the value stack is full", "the value stack is empty", "too many nested calls",
        "an array index is out of range", "division by zero", "a bad instruction", "a jump outside the program",
    };

    private readonly Stopwatch clock = new();
    private double emulatedSum, wallSum;

    public Emulation(Kernel kernel) => Session = new ThingSession(kernel, DeviceInfo.Stm8s003f3);

    public ThingSession Session { get; }

    public bool Running { get; private set; }

    /// <summary>Emulated time over real time across the last second or so (1 = real time).</summary>
    public double Speed { get; private set; } = 1;

    /// <summary>The LEDs' brightness (0 to 1), on the LED Thing.</summary>
    public double[] LedLevels { get; private set; } = new double[8];

    public void Start(CompiledProgram program)
    {
        Session.Load(program);
        Running = true;
        Speed = 1;
        emulatedSum = wallSum = 0;
        clock.Restart();
    }

    public void Stop()
    {
        Running = false;
        LedLevels = new double[8];
    }

    /// <summary>Runs as much emulated time as real time has passed (at most 50 ms), within about 25 ms of work.</summary>
    public void Tick()
    {
        if (!Running) return;
        double owed = Math.Min(clock.Elapsed.TotalSeconds, 0.05);
        clock.Restart();
        var work = Stopwatch.StartNew();
        double done = 0;
        while (done < owed && work.ElapsedMilliseconds < 25)
        {
            double slice = Math.Min(0.005, owed - done);
            Session.RunFree(slice);
            done += slice;
            if (Session.Fault != 0 || Session.Mcu.Cpu.Fault != null)
            {
                Running = false;
                break;
            }
        }
        if (Session.Leds != null) LedLevels = Session.Leds.TakeBrightness();
        emulatedSum += done;
        wallSum += owed;
        if (wallSum >= 1)
        {
            Speed = emulatedSum / wallSum;
            emulatedSum = wallSum = 0;
        }
    }

    /// <summary>Why the program stopped, or null while it runs or stopped by hand.</summary>
    public string? Stopped()
    {
        if (Session.Mcu.Cpu.Fault is { } cpu) return $"The emulator stopped: {cpu}.";
        int fault = Session.Fault;
        if (fault == 0 || Session.Program == null) return null;
        int line = Session.Program.LineAt(Math.Max(0, Session.Vpc - 1));
        string what = fault < FaultNames.Length ? FaultNames[fault] : $"fault {fault}";
        return $"Stopped at line {line}: {what} (ERR {fault}).";
    }

    /// <summary>The OLED as an SVG path of its lit pixels, one unit a pixel, with a small gap between them.</summary>
    public string OledPath()
    {
        var oled = Session.Oled?.Oled;
        if (oled == null) return "";
        var path = new System.Text.StringBuilder();
        for (int y = 0; y < Ssd1315.PanelHeight; y++)
            for (int x = 0; x < Ssd1315.PanelWidth; x++)
                if (oled.Pixel(x, y)) path.Append($"M{x} {y}h0.84v0.84h-0.84z");
        return path.ToString();
    }
}
