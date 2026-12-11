using Wren.Asm;
using Wren.Emu;
using Wren.Script;
using Xunit;

namespace Wren.Link.Tests;

/// <summary>
/// Install kernel on an OLED board that the version 2 kernel left (store at $9280, 54 blocks):
/// the font tables take old blocks 0-15, the store moves to $9680, and the program, the
/// blocks' write counts and the settings come along.
/// </summary>
public class FontRegionTests
{
    private static readonly Lazy<Kernel> SharedKernel = new(() =>
        Kernel.Assemble(Path.Combine(AppContext.BaseDirectory, "firmware")));

    private static Kernel Kernel => SharedKernel.Value;

    private static readonly StoreLayout V2 = StoreLayout.Version2, V3 = StoreLayout.Version3;

    private static async Task<ThingLink> Connect(Stm8Device mcu)
    {
        var link = await ThingLink.ConnectAsync(new PicoLink(new FakePico(mcu)), "COM9");
        link.Link.Delay = _ => Task.CompletedTask;
        await link.Target.ConnectAsync();
        return link;
    }

    /// <summary>A program of several blocks that leaves 4321 in its first variable.</summary>
    private static byte[] Program()
    {
        var program = Compiler.Compile("DIM a\nON START\n a = 4321\nEND ON\n" +
            string.Concat(Enumerable.Range(0, 20).Select(i => $"SUB S{i}\n a = a + {i}\nEND SUB\n")));
        Assert.True(program.Success);
        Assert.True(program.Blocks >= 3);
        return program.Image;
    }

    /// <summary>
    /// An OLED board as the version 2 kernel left it: today's kernel code with that kernel's
    /// info block and UBC lock, a version 2 FAT, and the program in old store blocks; tweak
    /// changes the FAT before it is written.
    /// </summary>
    private static OledThing OldBoard(byte[] program, int[] blocks, DeviceInfo? chip = null, Action<byte[]>? tweak = null)
    {
        var thing = new OledThing(chip ?? DeviceInfo.Stm8s003f3);
        var image = new MemoryImage();
        foreach (var (address, value) in Kernel.Image.Bytes)
            if (address >= 0x8000 && address < KernelInfo.Address) image[address] = value;
        image.Write(KernelInfo.Address, new byte[] { (byte)'W', (byte)'R', (byte)'E', (byte)'N', 1, 2, 1, 2, 0x92, 0x80, 54, 2, 0x40, 0x74, 0, 12 });
        image.Write(0x4801, new byte[] { 74, unchecked((byte)~74) });
        for (int i = 0; i < program.Length; i++) image[V2.BlockAddress(blocks[i / 64]) + i % 64] = program[i];

        var fat = new byte[ProgramStore.FatSize];
        fat[0] = 2; fat[1] = (byte)blocks[0];
        fat[2] = (byte)(program.Length >> 8); fat[3] = (byte)program.Length;
        ushort crc = ProgramStore.Crc16(program);
        fat[4] = (byte)(crc >> 8); fat[5] = (byte)crc;
        fat[6] = 0; fat[7] = 7;                                                   // 7 uploads so far
        for (int b = 0; b < V2.Blocks; b++)
        {
            fat[ProgramStore.ChainOffset + b] = ProgramStore.FreeBlock;
            fat[V2.CountsOffset + b] = (byte)(b % 5);
        }
        for (int i = 0; i < blocks.Length; i++)
            fat[ProgramStore.ChainOffset + blocks[i]] = i + 1 < blocks.Length ? (byte)blocks[i + 1] : ProgramStore.LastBlock;
        for (int i = 0; i < V2.SettingsSize; i++) fat[V2.SettingsOffset + i] = (byte)(0xA0 + i);
        tweak?.Invoke(fat);
        image.Write(ProgramStore.FatAddress, fat);
        thing.Mcu.Load(image.Bytes);
        return thing;
    }

    private static async Task<int> RunAndReadFirstVariable(OledThing thing, ThingLink link)
    {
        await link.Programmer.RunAsync();
        thing.Mcu.Run(0.1);
        int vars = Kernel.Symbol("VARS");
        return (thing.Mcu.Read(vars) << 8) | thing.Mcu.Read(vars + 1);
    }

    private static byte[] Eeprom(OledThing thing) =>
        Enumerable.Range(ProgramStore.FatAddress, ProgramStore.FatSize).Select(a => thing.Mcu.Read(a)).ToArray();

    [Fact]
    public async Task AProgramAboveTheFontBlocksStaysWhereItIs()
    {
        var program = Program();
        int[] blocks = Enumerable.Range(20, (program.Length + 63) / 64).ToArray();
        var thing = OldBoard(program, blocks);
        var link = await Connect(thing.Mcu);
        Assert.Null(await link.Programmer.CurrentStoreAsync());                             // the old layout: Install kernel first
        await Assert.ThrowsAsync<LinkException>(() => link.Programmer.UploadProgramAsync(program));

        await link.Programmer.InstallKernelAsync(Kernel.Image);
        await link.Target.ConnectAsync();
        var wear = await link.Programmer.ReadWearAsync();
        Assert.Equal(blocks.Select(b => b - ProgramStore.FontBlocks), wear.ProgramBlocks);   // the same addresses
        Assert.Equal(Enumerable.Range(ProgramStore.FontBlocks, V3.Blocks).Select(b => b % 5), wear.WriteCounts);   // no block written
        Assert.Equal(7, wear.Uploads);
        Assert.Equal(1, wear.Installs);
        Assert.Equal(V3, await link.Programmer.CurrentStoreAsync());
        Assert.Equal(90, thing.Mcu.ProtectedBlocks);                              // the fonts are locked with the kernel
        Assert.Equal(4321, await RunAndReadFirstVariable(thing, link));
    }

    [Fact]
    public async Task AProgramAmongTheFontBlocksMovesAboveThem()
    {
        var program = Program();
        int count = (program.Length + 63) / 64;
        int[] blocks = Enumerable.Range(14, count).ToArray();                    // 14, 15 become fonts; 16 up stay
        var thing = OldBoard(program, blocks);
        var link = await Connect(thing.Mcu);
        await link.Programmer.InstallKernelAsync(Kernel.Image);
        await link.Target.ConnectAsync();

        var wear = await link.Programmer.ReadWearAsync();
        Assert.Equal(count, wear.ProgramBlocks.Count);
        Assert.Equal(Enumerable.Range(0, count - 2), wear.ProgramBlocks.Skip(2)); // the blocks above the fonts, in place
        Assert.Equal(7, wear.Uploads);
        Assert.True(await link.Programmer.HoldsProgramAsync(program));
        Assert.Equal(program, wear.Program);                                     // read back, in program order, for the block stripes
        Assert.Equal(4321, await RunAndReadFirstVariable(thing, link));
    }

    [Fact]
    public async Task A128ByteEepromKeepsItsSettingsAndGainsMore()
    {
        var thing = OldBoard(Program(), new[] { 30, 31, 32, 33, 34, 35, 36, 37, 38 }[..((Program().Length + 63) / 64)]);
        var link = await Connect(thing.Mcu);
        await link.Programmer.InstallKernelAsync(Kernel.Image);
        var fat = Eeprom(thing);
        Assert.Equal(Enumerable.Range(0xA0, 12).Select(b => (byte)b), fat[V3.SettingsOffset..(V3.SettingsOffset + 12)]);
        Assert.All(fat[(V3.SettingsOffset + 12)..], b => Assert.Equal(0, b));    // the new ones start at 0
        Assert.Equal(43, V3.SettingsSize);
        await link.Target.ConnectAsync();
        Assert.Equal(ProgramStore.FatAddress + V3.SettingsOffset, (await link.Programmer.ReadInfoAsync())!.SettingsAddress);
    }

    [Fact]
    public async Task A640ByteEepromKeepsItsSettingsWhereTheyAre()
    {
        var thing = OldBoard(Program(), new[] { 30, 31, 32, 33, 34, 35, 36, 37, 38 }[..((Program().Length + 63) / 64)], DeviceInfo.Stm8s103f3);
        for (int i = 0; i < 512; i++) thing.Mcu.Load(new[] { new KeyValuePair<int, byte>(0x4080 + i, (byte)(i * 7)) });
        var link = await Connect(thing.Mcu);
        await link.Programmer.InstallKernelAsync(Kernel.Image);
        Assert.All(Enumerable.Range(0, 512), i => Assert.Equal((byte)(i * 7), thing.Mcu.Read(0x4080 + i)));
        await link.Target.ConnectAsync();
        Assert.Equal(0x4080, (await link.Programmer.ReadInfoAsync())!.SettingsAddress);
    }

    [Fact]
    public async Task WornBlocksThatWouldHoldTheFontsRefuseTheInstallBeforeAnythingIsWritten()
    {
        var program = Program();
        var thing = OldBoard(program, Enumerable.Range(20, (program.Length + 63) / 64).ToArray(),
            tweak: fat => fat[V2.CountsOffset + 5] = ThingProgrammer.MaxFontBlockWrites + 1);
        var flash = Enumerable.Range(0x8000, 0x2000).Select(a => thing.Mcu.Read(a)).ToArray();
        var eeprom = Eeprom(thing);
        var link = await Connect(thing.Mcu);
        var ex = await Assert.ThrowsAsync<LinkException>(() => link.Programmer.InstallKernelAsync(Kernel.Image));
        Assert.Contains("Nothing was written", ex.Message);
        Assert.Equal(flash, Enumerable.Range(0x8000, 0x2000).Select(a => thing.Mcu.Read(a)).ToArray());
        Assert.Equal(eeprom, Eeprom(thing));
    }

    [Fact]
    public async Task InstallsAreCountedAndAMigrationRunsAgainAfterADowngrade()
    {
        var thing = new OledThing();
        var link = await Connect(thing.Mcu);
        await link.Programmer.InstallKernelAsync(Kernel.Image);
        await link.Programmer.InstallKernelAsync(Kernel.Image);
        await link.Target.ConnectAsync();
        Assert.Equal(2, (await link.Programmer.ReadWearAsync()).Installs);
        Assert.Equal(0, (await link.Programmer.ReadWearAsync()).ProgramLength);

        // An older Wren puts its kernel back and uploads into the old store's first blocks.
        var program = Program();
        var old = OldBoard(program, Enumerable.Range(0, (program.Length + 63) / 64).ToArray());
        foreach (int a in Enumerable.Range(0x4000, 128).Concat(Enumerable.Range(0x9270, 0xA000 - 0x9270)).Append(0x4801).Append(0x4802))
            thing.Mcu.Load(new[] { new KeyValuePair<int, byte>(a, old.Mcu.Read(a)) });
        await link.Target.ConnectAsync();
        Assert.Null(await link.Programmer.CurrentStoreAsync());

        await link.Programmer.InstallKernelAsync(Kernel.Image);
        await link.Target.ConnectAsync();
        Assert.Equal(V3, await link.Programmer.CurrentStoreAsync());
        Assert.True(await link.Programmer.HoldsProgramAsync(program));
        Assert.Equal(4321, await RunAndReadFirstVariable(thing, link));
    }

    [Fact]
    public async Task Wren24sSerialCodeMovesAProgramOutOfItsBlocks()
    {
        var thing = new OledThing(DeviceInfo.Stm8s103f3);
        var link = await Connect(thing.Mcu);
        await link.Programmer.InstallKernelAsync(Kernel.Image);                              // the OLED kernel: all 38 blocks
        var program = Program();
        await link.Programmer.UploadProgramAsync(program);
        Assert.Contains(0, (await link.Programmer.ReadWearAsync()).ProgramBlocks);              // the least-written: from block 0

        string firmware = Path.Combine(AppContext.BaseDirectory, "firmware");
        var kernels = new[] { Board.OledThing, Board.LedThing, Board.Wren24 }.Select(b => Wren.Script.Kernel.Assemble(firmware, b).Image).ToList();
        await link.Programmer.InstallKernelAsync(kernels, wren24: true);
        await link.Target.ConnectAsync();
        var wear = await link.Programmer.ReadWearAsync();
        Assert.All(wear.ProgramBlocks, b => Assert.True(b >= Wren.Script.Kernel.ReservedBlocks(Board.Wren24), $"block {b}"));
        Assert.True(await link.Programmer.HoldsProgramAsync(program));
        var fat = await link.Target.ReadAsync(ProgramStore.FatAddress, ProgramStore.FatSize);
        Assert.All(Enumerable.Range(0, 12), b => Assert.Equal(ProgramStore.KernelBlock, fat[ProgramStore.ChainOffset + b]));
        Assert.Equal(2, wear.Installs);
    }
}
