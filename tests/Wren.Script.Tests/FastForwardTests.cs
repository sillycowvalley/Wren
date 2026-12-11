using Wren.Emu;
using Xunit;

namespace Wren.Script.Tests;

/// <summary>
/// The emulator counts the passes of the kernel's idle loop instead of running them: the
/// Thing must come out exactly as if every instruction had run.
/// </summary>
public class FastForwardTests
{
    [Theory]
    [InlineData("OledThing/OledThing.bas")]
    [InlineData("OledThing/Snake.bas")]
    [InlineData("OledThing/Timing.bas")]
    public void SkippingTheIdleLoopChangesNothing(string name)
    {
        Assert.Equal(States(name, fastForward: false), States(name, fastForward: true));
    }

    /// <summary>Registers, cycles, the clock, RAM and the panel every 10 ms for a second, inputs changing midway.</summary>
    private static List<string> States(string name, bool fastForward)
    {
        var program = Run.Compile(Run.ProgramText(name));
        var thing = new OledThing();
        thing.Mcu.Load(Run.Kernel.Image.Bytes);
        thing.Mcu.Load(StoreLayout.Version3.Plan(null, program.Image).Bytes());
        thing.Mcu.FastForward = fastForward;
        thing.PowerOn();
        var states = new List<string>();
        for (int i = 0; i < 100; i++)
        {
            if (i == 40) thing.SetInputs(0xF0);
            if (i == 70) thing.SetInputs(0xFF);
            thing.Mcu.Run(0.01);
            var c = thing.Mcu.Cpu;
            var ram = string.Concat(Enumerable.Range(0, 0x400).Select(a => thing.Mcu.Read(a).ToString("X2")));
            states.Add($"{c.PC:X} {c.A:X} {c.X:X} {c.Y:X} {c.SP:X} {c.CC:X} {c.Cycles} {thing.Mcu.HsiTicks} {ram} {thing.Oled.PanelText()}");
        }
        return states;
    }
}
