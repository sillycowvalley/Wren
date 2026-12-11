using Xunit;

namespace Wren.Script.Tests;

/// <summary>
/// The emulated Thing runs at the board's speed: instructions take PM0044's cycles, with the
/// wait for the next bytes after a jump, and the OLED's I2C takes the wire's time.
/// programs/OledThing/Timing.bas shows the same figures on a real Thing; a change to the kernel's
/// VM or drawing, or to the code the compiler makes, moves them.
/// </summary>
public class SpeedTests
{
    private const string Program = """
        DIM i, s, t0, looped, shown
        ON START
          t0 = MILLIS
          FOR i = 1 TO 1000
            s = s + i
          NEXT
          looped = MILLIS - t0
          t0 = MILLIS
          FOR i = 1 TO 10
            SHOW
          NEXT
          shown = MILLIS - t0
        END ON
        """;

    [Fact]
    public void ABasicLoopTakesTheBoardsTime()
    {
        var run = Run.Start(Program, seconds: 1);
        Assert.InRange(run.Global("looped"), 49, 54);        // kernel 6 on a real Thing: 53 ms before the compiler's tighter loops
    }

    [Fact]
    public void ShowTakesTheWiresTime()
    {
        var run = Run.Start(Program, seconds: 1);
        Assert.InRange(run.Global("shown"), 57, 62);         // 268 bytes at 400 kHz: 5.9 ms each
    }
}
