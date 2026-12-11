using Wren.Emu;
using Wren.Script;
using Xunit;

namespace Wren.Link.Tests;

/// <summary>
/// The emulator has no debug module, so these only check that the bench checks run to the
/// end, report, and never write flash or EEPROM. What they find matters only on a real Thing.
/// </summary>
public class DebugModuleChecksTests
{
    private static readonly Lazy<Kernel> SharedKernel = new(() =>
        Kernel.Assemble(Path.Combine(AppContext.BaseDirectory, "firmware")));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunToTheEndWithoutWritingFlashOrEeprom(bool stLink)
    {
        var thing = new OledThing();
        var link = stLink ? await ThingLink.ConnectAsync(new FakeStLink(thing.Mcu)) : await ThingLink.ConnectAsync(new PicoLink(new FakePico(thing.Mcu)), "COM9");
        link.Link.Delay = _ => Task.CompletedTask;
        await link.Target.ConnectAsync();
        await link.Programmer.InstallKernelAsync(SharedKernel.Value.Image);
        await link.Programmer.UploadProgramAsync(Compiler.Compile("DIM a\nON START\n a = 1\nEND ON\n").Image);
        await link.Target.ConnectAsync();
        int[] flash = (int[])thing.Mcu.FlashWrites.Clone(), eeprom = (int[])thing.Mcu.EepromWrites.Clone();

        var lines = new List<string>();
        var found = await new DebugModuleChecks(link.Target, SharedKernel.Value, lines.Add).RunAsync(hasProgram: true);

        Assert.Equal(flash, thing.Mcu.FlashWrites);
        Assert.Equal(eeprom, thing.Mcu.EepromWrites);
        Assert.Contains(lines, l => l.StartsWith("Done."));
        Assert.DoesNotContain(lines, l => l.Contains("The programmer failed"));
        Assert.False(found.ReadBreakpointOnFlash); // no debug module to stop the CPU
        Assert.NotNull(found.LiveReadsWhileIdle);
        Assert.NotNull(found.StallStopsTheCpu);
        Assert.NotNull(found.Tim4Freezes);
    }
}
