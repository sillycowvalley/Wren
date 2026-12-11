using Wren.Asm;
using Wren.Emu;
using Wren.Script;
using Xunit;

namespace Wren.Link.Tests;

/// <summary>The programmer's jobs on a Thing (read-out protection, writing images, backup, wear), through the simulated Pico.</summary>
public class ProgrammerTests
{
    private static readonly Lazy<Kernel> SharedKernel = new(() =>
        Kernel.Assemble(Path.Combine(AppContext.BaseDirectory, "firmware")));

    private static Kernel Kernel => SharedKernel.Value;

    private static async Task<(OledThing Thing, FakePico Fake, ThingLink Link)> Connect()
    {
        var thing = new OledThing();
        var fake = new FakePico(thing.Mcu);
        var link = await ThingLink.ConnectAsync(new PicoLink(fake), "COM6");
        link.Link.Delay = _ => Task.CompletedTask;
        await link.Target.ConnectAsync();
        return (thing, fake, link);
    }

    [Fact]
    public async Task BacksUpTheWholeChip()
    {
        var (_, _, link) = await Connect();
        Assert.Equal(0x2000 + 128 + 11, (await link.Programmer.ReadEverythingAsync()).Count);
    }

    [Fact]
    public async Task AReadOutProtectedThingConnectsAndSaysSo()
    {
        var thing = new OledThing();
        var fake = new FakePico(thing.Mcu) { ReadOutProtected = true };
        var link = await ThingLink.ConnectAsync(new PicoLink(fake), "COM7");
        link.Link.Delay = _ => Task.CompletedTask;
        await link.Target.ConnectAsync();
        Assert.True(link.Target.NoAccess);
        await Assert.ThrowsAsync<LinkException>(() => link.Programmer.ReadStatusAsync());
    }

    [Fact]
    public async Task RemovingTheProtectionLeavesABlankUnprotectedChipThatTakesAnImage()
    {
        var thing = new OledThing();
        thing.Mcu.Load(new[] { new KeyValuePair<int, byte>(0x8000, 0x82), new(0x8001, 0x00), new(0x4800, 0xAA), new(0x4010, 0x55) });
        var fake = new FakePico(thing.Mcu) { ReadOutProtected = true };
        var link = await ThingLink.ConnectAsync(new PicoLink(fake), "COM7");
        link.Link.Delay = _ => Task.CompletedTask;
        await link.Target.ConnectAsync();
        Assert.True(link.Target.NoAccess);

        await link.Programmer.RemoveReadOutProtectionAsync();
        Assert.False(link.Target.NoAccess);
        var status = await link.Programmer.ReadStatusAsync(Kernel.Image);
        Assert.False(status.ReadOutProtected);
        Assert.Equal(FlashContents.Empty, status.Flash);
        Assert.Equal(0, thing.Mcu.Read(0x4010));
        Assert.Equal(ThingProgrammer.DefaultOptions, await link.Target.ReadAsync(0x4801, 10));

        // A factory-style image: flash only, no option bytes.
        var image = new MemoryImage();
        image.Write(0x8000, Enumerable.Range(0, 300).Select(i => (byte)(i == 0 ? 0x82 : i * 3)).ToArray());
        int written = await link.Programmer.WriteImageAsync(image, "factory firmware");
        Assert.Equal(5, written);
        Assert.Equal(0x00, thing.Mcu.Read(0x4800)); // still unprotected
        Assert.Equal(FlashContents.OtherFirmware, (await link.Programmer.ReadStatusAsync(Kernel.Image)).Flash);
    }

    private static MemoryImage Factory => DigicoolStandIn.Image(DigicoolStandIn.OledV11);

    [Fact]
    public async Task RestoresTheFactoryFirmwareOnAProtectedThing()
    {
        var thing = new OledThing();
        thing.Mcu.Load(new[] { new KeyValuePair<int, byte>(0x8000, 0x82), new(0x4800, 0xAA) });
        var fake = new FakePico(thing.Mcu) { ReadOutProtected = true };
        var link = await ThingLink.ConnectAsync(new PicoLink(fake), "COM7");
        link.Link.Delay = _ => Task.CompletedTask;
        await link.Target.ConnectAsync();

        await link.Programmer.ReplaceFirmwareAsync(Factory, "factory firmware");
        Assert.All(Factory.Bytes, kv => Assert.Equal(kv.Value, thing.Mcu.Read(kv.Key)));
        Assert.Equal(0x00, thing.Mcu.Read(0x4800));
        Assert.Equal(ThingProgrammer.DefaultOptions, await link.Target.ReadAsync(0x4801, 10));
    }

    [Fact]
    public async Task RefusesToUploadToAKernelOfAnotherVersion()
    {
        // A kernel of version 3 (before programs carried their glyphs) reads its handlers at
        // offset 3, so a program of today's format would run wrong on it.
        var older = new MemoryImage();
        foreach (var (a, v) in Kernel.Image.Bytes) older[a] = v;
        older[KernelInfo.Address + 5] = 3;
        var (_, _, link) = await Connect();
        await link.Programmer.InstallKernelAsync(older);

        Assert.Null(await link.Programmer.CurrentStoreAsync());
        var refused = await Assert.ThrowsAsync<LinkException>(() =>
            link.Programmer.UploadProgramAsync(Compiler.Compile("DIM a\nON START\n a = 1\nEND ON\n").Image));
        Assert.Contains("Install kernel", refused.Message);

        await link.Programmer.InstallKernelAsync(Kernel.Image);
        Assert.NotNull(await link.Programmer.CurrentStoreAsync());
    }

    [Fact]
    public async Task RestoresTheFactoryFirmwareOverWrensKernel()
    {
        var (thing, _, link) = await Connect();
        await link.Programmer.InstallKernelAsync(Kernel.Image);
        await link.Programmer.UploadProgramAsync(Compiler.Compile("DIM a\nON START\n a = 1\nEND ON\n").Image);

        await link.Programmer.ReplaceFirmwareAsync(Factory, "factory firmware");
        Assert.All(Factory.Bytes, kv => Assert.Equal(kv.Value, thing.Mcu.Read(kv.Key)));
        Assert.Equal(0, thing.Mcu.ProtectedBlocks);
        Assert.All(Enumerable.Range(0x4000, 128), a => Assert.Equal(0, thing.Mcu.Read(a)));
        Assert.Equal(FlashContents.OtherFirmware, (await link.Programmer.ReadStatusAsync(Kernel.Image)).Flash);

        // And it runs without faulting.
        await link.Programmer.RunAsync();
        thing.Mcu.Run(0.5);
        Assert.Null(thing.Mcu.Cpu.Fault);
    }

    [Fact]
    public async Task ReadsTheProgramStoresWearFromTheThing()
    {
        var (_, _, link) = await Connect();
        await link.Programmer.InstallKernelAsync(Kernel.Image);
        CompiledProgram big = null!;
        for (int i = 0; i < 3; i++)                                // each different in every block: none is reused
        {
            big = Compiler.Compile("DIM a\nON START\n" + string.Concat(Enumerable.Repeat($" a = a + {1234 + i}\n", 30)) + "END ON\n");
            Assert.True(big.Success);
            await link.Programmer.UploadProgramAsync(big.Image);
        }

        var wear = await link.Programmer.ReadWearAsync();
        Assert.Equal(3, wear.Uploads);
        Assert.Equal(big.Image.Length, wear.ProgramLength);
        int blocksPerUpload = (big.Image.Length + 63) / 64;
        Assert.Equal(blocksPerUpload, wear.ProgramBlocks.Count);
        Assert.Equal(3 * blocksPerUpload, wear.WriteCounts.Sum());
        Assert.All(wear.ProgramBlocks, b => Assert.True(wear.WriteCounts[b] >= 1));
    }
}
