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
        Assert.InRange(run.Global("looped"), 13, 17);        // kernel 6 on a real OLED board: 51 ms; kernel 7's VM and NEXT: 15
    }

    [Fact]
    public void ShowTakesTheWiresTime()
    {
        var run = Run.Start(Program, seconds: 1);
        Assert.InRange(run.Global("shown"), 57, 62);         // 268 bytes at 400 kHz: 5.9 ms each
    }

    [Theory]
    [InlineData(OledLink.Fast, 30, 35)]                      // 760 kHz: 3.2 ms each
    [InlineData(OledLink.Fastest, 22, 26)]                   // 1.07 MHz: 2.4 ms each
    public void AFasterOledLinkShowsSooner(OledLink link, int low, int high)
    {
        var kernel = Kernel.Assemble(Path.Combine(AppContext.BaseDirectory, "firmware"), Board.OledThing, link);
        var program = Run.Compile(Program);
        var thing = new Wren.Emu.OledThing();
        thing.Mcu.Load(kernel.Image.Bytes);
        thing.Mcu.Load(StoreLayout.Version3.Plan(null, program.Image).Bytes());
        thing.PowerOn();
        thing.Mcu.Run(1);
        var shown = program.Globals.Single(g => g.Name == "shown");
        int at = kernel.Symbol("VARS") + shown.Offset;
        Assert.InRange((short)((thing.Mcu.Read(at) << 8) | thing.Mcu.Read(at + 1)), low, high);
    }

    [Fact]
    public void TheLinkSpeedChangesOnlyTheClockByte()
    {
        string firmware = Path.Combine(AppContext.BaseDirectory, "firmware");
        var standard = Kernel.Assemble(firmware, Board.OledThing).Image.Bytes.ToDictionary(kv => kv.Key, kv => kv.Value);
        var fast = Kernel.Assemble(firmware, Board.OledThing, OledLink.Fast).Image.Bytes.ToDictionary(kv => kv.Key, kv => kv.Value);
        Assert.Equal(standard.Keys.OrderBy(k => k), fast.Keys.OrderBy(k => k));
        Assert.Single(standard.Keys.Where(k => standard[k] != fast[k]));
    }
}
