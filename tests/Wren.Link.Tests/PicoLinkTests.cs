using Wren.Emu;
using Wren.Script;
using Xunit;

namespace Wren.Link.Tests;

public class PicoLinkTests
{
    private static readonly Lazy<Kernel> SharedKernel = new(() =>
        Kernel.Assemble(Path.Combine(AppContext.BaseDirectory, "firmware")));

    private static Kernel Kernel => SharedKernel.Value;

    private static async Task<(OledThing Thing, FakePico Fake, ThingLink Link)> Connect()
    {
        var thing = new OledThing();
        var fake = new FakePico(thing.Mcu);
        var link = await ThingLink.ConnectAsync(new PicoLink(fake), "COM9");
        link.Link.Delay = _ => Task.CompletedTask;
        await link.Target.ConnectAsync();
        return (thing, fake, link);
    }

    [Fact]
    public async Task ConnectsAsPicoSwimlibDoes()
    {
        var (_, fake, link) = await Connect();
        Assert.True(fake.Entered);
        Assert.False(fake.ResetHeld);
        Assert.False(fake.ResetLetGo); // NRST driven high, not let go
        Assert.Equal(1, fake.Srsts);   // an SRST after the entry
        Assert.Equal(16.0, ((PicoLink)link.Link).SyncMicroseconds);
        Assert.Contains("COM9", link.About[0]);
        Assert.Null(link.Version);
    }

    [Fact]
    public async Task InstallsTheKernelAndUploadsAProgramThatRuns()
    {
        var (thing, fake, link) = await Connect();
        await link.Programmer.InstallKernelAsync(Kernel.Image);
        var program = Compiler.Compile("DIM a\nON START\n a = 4321\nEND ON\n");
        Assert.True(program.Success);
        await link.Programmer.UploadProgramAsync(program.Image);
        Assert.Equal(program.Image.Length, (await link.Programmer.ReadStatusAsync()).ProgramLength);
        Assert.True(fake.LargestTransfer <= PicoLink.MaxChunk);

        await link.Programmer.RunAsync();
        Assert.False(fake.Entered);
        thing.Mcu.Run(0.1);
        Assert.Null(thing.Mcu.Cpu.Fault);
        int vars = Kernel.Symbol("VARS");
        Assert.Equal(4321, (thing.Mcu.Read(vars) << 8) | thing.Mcu.Read(vars + 1));
    }

    [Fact]
    public async Task UploadsOnlyWhenTheProgramChanged()
    {
        var (thing, _, link) = await Connect();
        await link.Programmer.InstallKernelAsync(Kernel.Image);
        var first = Compiler.Compile("DIM a\nON START\n a = 1\nEND ON\n").Image;
        Assert.False(await link.Programmer.HoldsProgramAsync(first));
        Assert.True(await link.Programmer.UploadIfChangedAsync(first));
        int[] writes = (int[])thing.Mcu.FlashWrites.Clone();
        Assert.True(await link.Programmer.HoldsProgramAsync(first));
        Assert.False(await link.Programmer.UploadIfChangedAsync(first));
        Assert.Equal(writes, thing.Mcu.FlashWrites);
        var second = Compiler.Compile("DIM a\nON START\n a = 2\nEND ON\n").Image;
        Assert.False(await link.Programmer.HoldsProgramAsync(second));
        Assert.True(await link.Programmer.UploadIfChangedAsync(second));
        Assert.True(await link.Programmer.HoldsProgramAsync(second));
    }

    [Fact]
    public async Task LongReadsAndWritesGoInPieces()
    {
        var (thing, fake, link) = await Connect();
        var data = Enumerable.Range(0, 200).Select(i => (byte)(i * 7)).ToArray();
        await link.Link.WriteMemoryAsync(0x0100, data);
        Assert.Equal(data, Enumerable.Range(0x100, 200).Select(a => thing.Mcu.Read(a)));
        Assert.Equal(data, await link.Target.ReadAsync(0x0100, 200));
        Assert.Equal(PicoLink.MaxChunk, fake.LargestTransfer);
    }

    [Fact]
    public async Task ReportsATargetThatDoesNotAnswer()
    {
        var thing = new OledThing();
        var fake = new FakePico(thing.Mcu) { SwimError = PicoLink.StatusNoAnswer };
        var link = await ThingLink.ConnectAsync(new PicoLink(fake), "COM9");
        link.Link.Delay = _ => Task.CompletedTask;
        var ex = await Assert.ThrowsAsync<LinkException>(() => link.Target.ConnectAsync());
        Assert.Contains("entry sequence", ex.Message);
    }

    [Fact]
    public async Task RefusesHighSpeed() =>
        await Assert.ThrowsAsync<LinkException>(() => new PicoLink(new MemoryStream()).SetHighSpeedAsync(true));
}
