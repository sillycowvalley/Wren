using Wren.Asm;
using Wren.Emu;
using Wren.Script;
using Xunit;

namespace Wren.Link.Tests;

/// <summary>Telling the boards apart, and Install kernel's checks and the program table's new layout.</summary>
public class BoardAndLayoutTests
{
    private static readonly Lazy<Kernel> SharedKernel = new(() =>
        Kernel.Assemble(Path.Combine(AppContext.BaseDirectory, "firmware")));

    private static Kernel Kernel => SharedKernel.Value;

    private static readonly Lazy<Kernel> SharedLedKernel = new(() =>
        Kernel.Assemble(Path.Combine(AppContext.BaseDirectory, "firmware"), Board.LedThing));

    private static Kernel LedKernel => SharedLedKernel.Value;

    private static readonly MemoryImage[] BothKernels = { SharedKernel.Value.Image, SharedLedKernel.Value.Image };

    private static MemoryImage Digicool(byte[] vectors) => DigicoolStandIn.Image(vectors);

    private static async Task<ThingLink> Connect(Stm8Device mcu)
    {
        var link = await ThingLink.ConnectAsync(new PicoLink(new FakePico(mcu)), "COM9");
        link.Link.Delay = _ => Task.CompletedTask;
        await link.Target.ConnectAsync();
        return link;
    }

    /// <summary>A chip with no OLED on its I2C pins, as on an LED Thing.</summary>
    private static Stm8Device LedThingChip() => new(DeviceInfo.Stm8s003f3);

    [Fact]
    public async Task ABlankOledThingIsFoundByItsDisplay()
    {
        var thing = new OledThing();
        var found = await (await Connect(thing.Mcu)).Programmer.DetectBoardAsync();
        Assert.Equal(Board.OledThing, found.Board);
        Assert.Contains("answered", found.How);
    }

    [Fact]
    public async Task ABlankChipWithNoDisplayIsNotTakenForAnOledThing()
    {
        var found = await (await Connect(LedThingChip())).Programmer.DetectBoardAsync();
        Assert.Equal(Board.Unknown, found.Board);
    }

    [Fact]
    public async Task DigicoolsFirmwareNamesItsBoard()
    {
        var oled = new OledThing();
        oled.Mcu.Load(Digicool(DigicoolStandIn.OledV11).Bytes);
        Assert.Equal(Board.OledThing, (await (await Connect(oled.Mcu)).Programmer.DetectBoardAsync()).Board);

        var older = LedThingChip();                          // no display answering: known by its firmware alone
        older.Load(Digicool(DigicoolStandIn.OledV10).Bytes);
        Assert.Equal(Board.OledThing, (await (await Connect(older)).Programmer.DetectBoardAsync()).Board);

        var led = LedThingChip();
        led.Load(Digicool(DigicoolStandIn.Led).Bytes);
        Assert.Equal(Board.LedThing, (await (await Connect(led)).Programmer.DetectBoardAsync()).Board);
    }

    [Fact]
    public async Task InstallPutsTheLedKernelOnAnLedThing()
    {
        var led = new LedThing();
        led.Mcu.Load(Digicool(DigicoolStandIn.Led).Bytes);
        var link = await Connect(led.Mcu);
        await link.Programmer.InstallKernelAsync(BothKernels);
        await link.Target.ConnectAsync();
        Assert.Equal(Board.LedThing, (await link.Programmer.ReadInfoAsync())!.Board);
        Assert.Equal(FlashContents.WrenKernel, (await link.Programmer.ReadStatusAsync(LedKernel.Image)).Flash);
        Assert.Equal(FlashContents.OtherFirmware, (await link.Programmer.ReadStatusAsync(Kernel.Image)).Flash);

        // The LED kernel runs with no program: the two end LEDs.
        await link.Programmer.RunAsync();
        led.Mcu.Run(0.05);
        led.TakeBrightness();
        led.Mcu.Run(0.02);
        var seen = led.TakeBrightness();
        Assert.True(seen[0] > 0.05 && seen[7] > 0.05 && seen[3] < 0.01, string.Join(" ", seen.Select(v => v.ToString("F2"))));
    }

    [Fact]
    public async Task InstallRefusesABoardItCannotTell()
    {
        var blank = LedThingChip();                          // no firmware, no display
        var link = await Connect(blank);
        var ex = await Assert.ThrowsAsync<LinkException>(() => link.Programmer.InstallKernelAsync(BothKernels));
        Assert.Contains("Write image", ex.Message);
        Assert.Equal(0, blank.Read(0x8000));                 // nothing written
    }

    [Fact]
    public async Task TheDebuggerAsksForTheThingsBoard()
    {
        var led = new LedThing();
        led.Mcu.Load(Digicool(DigicoolStandIn.Led).Bytes);
        var link = await Connect(led.Mcu);
        await link.Programmer.InstallKernelAsync(BothKernels);
        var ex = await Assert.ThrowsAsync<LinkException>(async () => await ThingDebugger.AttachAsync(await Connect(led.Mcu), Kernel));
        Assert.Contains("Board → LED Thing", ex.Message);
    }

    [Theory]
    [InlineData(false, 128, 0x4055)]                    // the OLED board's FAT leaves 43 setting bytes from $4055
    [InlineData(true, 640, KernelInfo.LargeSettingsAddress)]
    public async Task InstallRecordsTheEepromInTheInfoBlock(bool developmentBoard, int eeprom, int settings)
    {
        var thing = new OledThing(developmentBoard ? DeviceInfo.Stm8s103f3 : DeviceInfo.Stm8s003f3);
        var link = await Connect(thing.Mcu);
        await link.Programmer.InstallKernelAsync(Kernel.Image);
        await link.Target.ConnectAsync();
        var info = (await link.Programmer.ReadInfoAsync())!;
        Assert.Equal(Board.OledThing, info.Board);
        Assert.Equal(eeprom, info.EepromSize);
        Assert.Equal(settings, info.SettingsAddress);
        Assert.Equal(Board.OledThing, (await link.Programmer.DetectBoardAsync()).Board);
        var status = await link.Programmer.ReadStatusAsync(Kernel.Image);
        Assert.Equal(info, status.Info);
        Assert.Equal(FlashContents.WrenKernel, status.Flash);     // compared as installed: with this Thing's EEPROM
        Assert.Equal(0, status.KernelBlocksDiffering);
    }

    [Fact]
    public async Task AnOldKernelsProgramSurvivesTheUpdate()
    {
        // A Thing as a kernel two layouts back left it: program table version 1 (47 blocks at
        // $9440), and a program in old blocks 2, 4, 6 ... (version 2's blocks 9, 11, 13 ...,
        // all among the 16 that now hold the font tables, so the install moves the program).
        var program = Compiler.Compile("DIM a\nON START\n a = 2468\nEND ON\n" +
            string.Concat(Enumerable.Range(0, 20).Select(i => $"SUB S{i}\n a = a + {i}\nEND SUB\n")));
        Assert.True(program.Success);
        Assert.True(program.Blocks >= 2);
        var thing = new OledThing();
        var image = new MemoryImage();
        int[] oldBlocks = Enumerable.Range(1, program.Blocks).Select(i => 2 * i).ToArray();
        for (int i = 0; i < program.Image.Length; i++) image[0x9440 + oldBlocks[i / 64] * 64 + i % 64] = program.Image[i];
        var v1 = new byte[128];
        v1[0] = 1; v1[1] = 2; v1[2] = (byte)(program.Image.Length >> 8); v1[3] = (byte)program.Image.Length;
        ushort crc = ProgramStore.Crc16(program.Image);
        v1[4] = (byte)(crc >> 8); v1[5] = (byte)crc; v1[7] = 3;
        for (int b = 0; b < 47; b++) v1[8 + b] = ProgramStore.FreeBlock;
        for (int i = 0; i < oldBlocks.Length; i++)
        {
            v1[8 + oldBlocks[i]] = i + 1 < oldBlocks.Length ? (byte)oldBlocks[i + 1] : ProgramStore.LastBlock;
            v1[55 + oldBlocks[i]] = (byte)(5 + i);
        }
        image.Write(0x4000, v1);
        image.Write(0x8000, new byte[] { 0x82, 0x00, 0x80, 0x81, 0x82, 0x00, 0x80, 0x80 });   // an old kernel's vectors
        thing.Mcu.Load(image.Bytes);

        var link = await Connect(thing.Mcu);
        var before = await link.Programmer.ReadStatusAsync(Kernel.Image);
        Assert.Equal(FlashContents.WrenKernelOlder, before.Flash);
        Assert.Equal(program.Image.Length, before.ProgramLength);
        Assert.Equal(oldBlocks.Select(b => b + 7), (await link.Programmer.ReadWearAsync()).ProgramBlocks);
        await Assert.ThrowsAsync<LinkException>(() => link.Programmer.UploadProgramAsync(program.Image));   // the old kernel's layout
        await link.Programmer.InstallKernelAsync(Kernel.Image);
        await link.Target.ConnectAsync();
        var wear = await link.Programmer.ReadWearAsync();
        Assert.Equal(StoreLayout.Version3.StoreAddress, wear.StoreAddress);
        Assert.Equal(Enumerable.Range(0, program.Blocks), wear.ProgramBlocks);   // the least-written blocks of the new store
        Assert.All(wear.ProgramBlocks, b => Assert.Equal(1, wear.WriteCounts[b]));
        Assert.Equal(3, wear.Uploads);                                            // moving it was not an upload
        Assert.Equal(1, wear.Installs);

        await link.Programmer.RunAsync();
        thing.Mcu.Run(0.1);
        int vars = Kernel.Symbol("VARS");
        Assert.Equal(2468, (thing.Mcu.Read(vars) << 8) | thing.Mcu.Read(vars + 1));
    }
}
