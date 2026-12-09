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

    private static ThingLink Connect(Stm8Device mcu)
    {
        var link = new ThingLink(new PicoLink(new FakePico(mcu)), "COM9");
        link.Link.Sleep = _ => { };
        link.Target.Connect();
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

    private static int RunAndReadFirstVariable(OledThing thing, ThingLink link)
    {
        link.Programmer.Run();
        thing.Mcu.Run(0.1);
        int vars = Kernel.Symbol("VARS");
        return (thing.Mcu.Read(vars) << 8) | thing.Mcu.Read(vars + 1);
    }

    private static byte[] Eeprom(OledThing thing) =>
        Enumerable.Range(ProgramStore.FatAddress, ProgramStore.FatSize).Select(a => thing.Mcu.Read(a)).ToArray();

    [Fact]
    public void AProgramAboveTheFontBlocksStaysWhereItIs()
    {
        var program = Program();
        int[] blocks = Enumerable.Range(20, (program.Length + 63) / 64).ToArray();
        var thing = OldBoard(program, blocks);
        var link = Connect(thing.Mcu);
        Assert.Null(link.Programmer.CurrentStore());                             // the old layout: Install kernel first
        Assert.Throws<LinkException>(() => link.Programmer.UploadProgram(program));

        link.Programmer.InstallKernel(Kernel.Image);
        link.Target.Connect();
        var wear = link.Programmer.ReadWear();
        Assert.Equal(blocks.Select(b => b - ProgramStore.FontBlocks), wear.ProgramBlocks);   // the same addresses
        Assert.Equal(Enumerable.Range(ProgramStore.FontBlocks, V3.Blocks).Select(b => b % 5), wear.WriteCounts);   // no block written
        Assert.Equal(7, wear.Uploads);
        Assert.Equal(1, wear.Installs);
        Assert.Equal(V3, link.Programmer.CurrentStore());
        Assert.Equal(90, thing.Mcu.ProtectedBlocks);                              // the fonts are locked with the kernel
        Assert.Equal(4321, RunAndReadFirstVariable(thing, link));
    }

    [Fact]
    public void AProgramAmongTheFontBlocksMovesAboveThem()
    {
        var program = Program();
        int count = (program.Length + 63) / 64;
        int[] blocks = Enumerable.Range(14, count).ToArray();                    // 14, 15 become fonts; 16 up stay
        var thing = OldBoard(program, blocks);
        var link = Connect(thing.Mcu);
        link.Programmer.InstallKernel(Kernel.Image);
        link.Target.Connect();

        var wear = link.Programmer.ReadWear();
        Assert.Equal(count, wear.ProgramBlocks.Count);
        Assert.Equal(Enumerable.Range(0, count - 2), wear.ProgramBlocks.Skip(2)); // the blocks above the fonts, in place
        Assert.Equal(7, wear.Uploads);
        Assert.True(link.Programmer.HoldsProgram(program));
        Assert.Equal(program, wear.Program);                                     // read back, in program order, for the block stripes
        Assert.Equal(4321, RunAndReadFirstVariable(thing, link));
    }

    [Fact]
    public void A128ByteEepromKeepsItsSettingsAndGainsMore()
    {
        var thing = OldBoard(Program(), new[] { 30, 31, 32, 33, 34, 35, 36, 37, 38 }[..((Program().Length + 63) / 64)]);
        var link = Connect(thing.Mcu);
        link.Programmer.InstallKernel(Kernel.Image);
        var fat = Eeprom(thing);
        Assert.Equal(Enumerable.Range(0xA0, 12).Select(b => (byte)b), fat[V3.SettingsOffset..(V3.SettingsOffset + 12)]);
        Assert.All(fat[(V3.SettingsOffset + 12)..], b => Assert.Equal(0, b));    // the new ones start at 0
        Assert.Equal(43, V3.SettingsSize);
        link.Target.Connect();
        Assert.Equal(ProgramStore.FatAddress + V3.SettingsOffset, link.Programmer.ReadInfo()!.SettingsAddress);
    }

    [Fact]
    public void A640ByteEepromKeepsItsSettingsWhereTheyAre()
    {
        var thing = OldBoard(Program(), new[] { 30, 31, 32, 33, 34, 35, 36, 37, 38 }[..((Program().Length + 63) / 64)], DeviceInfo.Stm8s103f3);
        for (int i = 0; i < 512; i++) thing.Mcu.Load(new[] { new KeyValuePair<int, byte>(0x4080 + i, (byte)(i * 7)) });
        var link = Connect(thing.Mcu);
        link.Programmer.InstallKernel(Kernel.Image);
        Assert.All(Enumerable.Range(0, 512), i => Assert.Equal((byte)(i * 7), thing.Mcu.Read(0x4080 + i)));
        link.Target.Connect();
        Assert.Equal(0x4080, link.Programmer.ReadInfo()!.SettingsAddress);
    }

    [Fact]
    public void WornBlocksThatWouldHoldTheFontsRefuseTheInstallBeforeAnythingIsWritten()
    {
        var program = Program();
        var thing = OldBoard(program, Enumerable.Range(20, (program.Length + 63) / 64).ToArray(),
            tweak: fat => fat[V2.CountsOffset + 5] = ThingProgrammer.MaxFontBlockWrites + 1);
        var flash = Enumerable.Range(0x8000, 0x2000).Select(a => thing.Mcu.Read(a)).ToArray();
        var eeprom = Eeprom(thing);
        var link = Connect(thing.Mcu);
        var ex = Assert.Throws<LinkException>(() => link.Programmer.InstallKernel(Kernel.Image));
        Assert.Contains("Nothing was written", ex.Message);
        Assert.Equal(flash, Enumerable.Range(0x8000, 0x2000).Select(a => thing.Mcu.Read(a)).ToArray());
        Assert.Equal(eeprom, Eeprom(thing));
    }

    [Fact]
    public void InstallsAreCountedAndAMigrationRunsAgainAfterADowngrade()
    {
        var thing = new OledThing();
        var link = Connect(thing.Mcu);
        link.Programmer.InstallKernel(Kernel.Image);
        link.Programmer.InstallKernel(Kernel.Image);
        link.Target.Connect();
        Assert.Equal(2, link.Programmer.ReadWear().Installs);
        Assert.Equal(0, link.Programmer.ReadWear().ProgramLength);

        // An older Wren puts its kernel back and uploads into the old store's first blocks.
        var program = Program();
        var old = OldBoard(program, Enumerable.Range(0, (program.Length + 63) / 64).ToArray());
        foreach (int a in Enumerable.Range(0x4000, 128).Concat(Enumerable.Range(0x9270, 0xA000 - 0x9270)).Append(0x4801).Append(0x4802))
            thing.Mcu.Load(new[] { new KeyValuePair<int, byte>(a, old.Mcu.Read(a)) });
        link.Target.Connect();
        Assert.Null(link.Programmer.CurrentStore());

        link.Programmer.InstallKernel(Kernel.Image);
        link.Target.Connect();
        Assert.Equal(V3, link.Programmer.CurrentStore());
        Assert.True(link.Programmer.HoldsProgram(program));
        Assert.Equal(4321, RunAndReadFirstVariable(thing, link));
    }

    [Fact]
    public void Wren24sSerialCodeMovesAProgramOutOfItsBlocks()
    {
        var thing = new OledThing(DeviceInfo.Stm8s103f3);
        var link = Connect(thing.Mcu);
        link.Programmer.InstallKernel(Kernel.Image);                              // the OLED kernel: all 38 blocks
        var program = Program();
        link.Programmer.UploadProgram(program);
        Assert.Contains(0, link.Programmer.ReadWear().ProgramBlocks);              // the least-written: from block 0

        string firmware = Path.Combine(AppContext.BaseDirectory, "firmware");
        var kernels = new[] { Board.OledThing, Board.LedThing, Board.Wren24 }.Select(b => Wren.Script.Kernel.Assemble(firmware, b).Image).ToList();
        link.Programmer.InstallKernel(kernels, wren24: true);
        link.Target.Connect();
        var wear = link.Programmer.ReadWear();
        Assert.All(wear.ProgramBlocks, b => Assert.True(b >= Wren.Script.Kernel.ReservedBlocks(Board.Wren24), $"block {b}"));
        Assert.True(link.Programmer.HoldsProgram(program));
        var fat = link.Target.Read(ProgramStore.FatAddress, ProgramStore.FatSize);
        Assert.All(Enumerable.Range(0, 12), b => Assert.Equal(ProgramStore.KernelBlock, fat[ProgramStore.ChainOffset + b]));
        Assert.Equal(2, wear.Installs);
    }
}
