using Wren.Emu;
using Xunit;

namespace Wren.Script.Tests;

/// <summary>The bring-up programs in programs/Wren24 (docs/Wren24_BringUp.md).</summary>
public class Wren24ProgramTests
{
    private static string Program(string name) => Run.ProgramText(Path.Combine("Wren24", name));

    [Fact]
    public void OrientationFramesTheScreenAndMarksItsTopLeft()
    {
        var run = Run.Start(Program("Orientation.bas"), seconds: 0.2);
        Assert.Equal(0, run.VmFault);
        var oled = run.Thing.Oled;
        foreach (var (x, y) in new[] { (0, 0), (63, 0), (0, 31), (63, 31), (32, 0), (0, 16) })
            Assert.True(oled.Pixel(x, y), $"the frame has no pixel at ({x}, {y})");
        Assert.True(oled.Pixel(6, 6), "no arrow into the top-left corner");
        Assert.False(oled.Pixel(57, 6), "the top-right corner should be empty inside the frame");
        Assert.True(Lit(oled, 14, 3, 20, 8), "no TOP");
        Assert.True(Lit(oled, 46, 22, 14, 8), "no inputs in hex");
    }

    [Fact]
    public void OrientationBuildsForBothWren24Kernels()
    {
        Assert.True(Compiler.Compile(Program("Orientation.bas"), Board.OledThing).Success);
        Assert.True(Compiler.Compile(Program("Orientation.bas"), Board.Wren24).Success);
    }

    [Fact]
    public void BlinkCountsAndBlinksTheUserLedEveryHalfSecond()
    {
        var kernel = Wren24KernelTests.Kernel24.Value;
        var session = new ThingSession(kernel, DeviceInfo.Stm8s103f3);
        var program = session.Upload(Program("Blink.bas"));
        Assert.True(program.Success, string.Join("\n", program.Errors));
        session.SetInputs(0xFF);                    // D0-D7 open: the kernel's pull-ups
        session.PowerOn();
        session.Run(0.3);
        Assert.Equal(0, Count(session, program));
        Assert.False(session.Wren24!.UserLed);
        session.Run(0.5);                           // 0.8 s: one tick
        Assert.Equal(1, Count(session, program));
        Assert.True(session.Wren24.UserLed);
        Assert.Equal(0x7F, Global(session, program, "seen"));    // D7 driven low by LEDS 1; D5 and D6 read 1
        session.Run(0.5);                           // 1.3 s: two
        Assert.Equal(2, Count(session, program));
        Assert.False(session.Wren24.UserLed);
        Assert.Equal(0xFF, Global(session, program, "seen"));
        Assert.Equal(0, session.Fault);
    }

    [Fact]
    public void BlinkNeedsWren24sKernel() =>
        Assert.False(Compiler.Compile(Program("Blink.bas"), Board.OledThing).Success);

    private static int Count(ThingSession session, CompiledProgram program) => Global(session, program, "count");

    private static int Global(ThingSession session, CompiledProgram program, string name)
    {
        int at = session.Kernel.Symbol("VARS") + program.Globals.Single(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Offset;
        return (session.Mcu.Read(at) << 8) | session.Mcu.Read(at + 1);
    }

    private static bool Lit(Ssd1315 oled, int x, int y, int w, int h)
    {
        for (int i = x; i < x + w; i++)
            for (int j = y; j < y + h; j++)
                if (oled.Pixel(i, j)) return true;
        return false;
    }
}
