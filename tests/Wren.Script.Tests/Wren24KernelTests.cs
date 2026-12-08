using Xunit;

namespace Wren.Script.Tests;

/// <summary>Wren 24's kernel: the OLED Thing's, with the serial code in the store's first 12 blocks.</summary>
public class Wren24KernelTests
{
    public static readonly Lazy<Kernel> Kernel24 = new(() =>
        Kernel.Assemble(Path.Combine(AppContext.BaseDirectory, "firmware"), Board.Wren24));

    [Fact]
    public void TheMainCodeEndsBelowTheInfoBlock()
    {
        var k = Kernel24.Value;
        Assert.True(k.Symbol("kernel_end") <= KernelInfo.Address, $"kernel_end ${k.Symbol("kernel_end"):X4}");
    }

    [Fact]
    public void TheSerialCodeFitsItsTwelveBlocks()
    {
        var k = Kernel24.Value;
        int first = ProgramStore.StoreAddress, top = first + 12 * ProgramStore.BlockSize;
        Assert.Equal(first, k.Symbol("LOADER"));
        Assert.Equal(12, Kernel.ReservedBlocks(Board.Wren24));
        int last = k.Image.Bytes.Max(kv => kv.Key);
        Assert.InRange(last, first, top - 1);
    }

    [Fact]
    public void TheInfoBlockNamesWren24()
    {
        var info = KernelInfo.Of(Kernel24.Value.Image)!;
        Assert.Equal(Board.Wren24, info.Board);
        Assert.Equal(ProgramStore.StoreAddress, info.StoreAddress);
    }

    [Fact]
    public void TheOptionBytesProtectTheSerialCodeToo()
    {
        var image = Kernel24.Value.Image;
        Assert.Equal(86, image[0x4801]);         // $8000-$957F
        Assert.Equal(0xFF - 86, image[0x4802]);
    }

    [Fact]
    public void LedsIsInItsOpcodeTable()
    {
        Assert.Equal(Op.Leds - Op.PushByte + 1, Kernel24.Value.Symbol("OP_COUNT"));
    }
}

public class ReserveKernelBlocksTests
{
    [Fact]
    public void AnUnformattedFatGetsTheKernelsBlocksAndNoProgram()
    {
        var fat = ProgramStore.ReserveKernelBlocks(null, 12)!;
        Assert.True(ProgramStore.IsFormatted(fat));
        Assert.Equal(ProgramStore.FreeBlock, fat[1]);
        for (int b = 0; b < ProgramStore.Blocks; b++)
            Assert.Equal(b < 12 ? ProgramStore.KernelBlock : ProgramStore.FreeBlock, fat[ProgramStore.ChainOffset + b]);
    }

    [Fact]
    public void AProgramClearOfTheBlocksStays()
    {
        var program = new byte[200];
        var upload = ProgramStore.Plan(null, program, reserved: 12);
        Assert.Null(ProgramStore.ReserveKernelBlocks(upload.Fat, 12));      // already so
        var plain = ProgramStore.Plan(null, program).Fat;                   // a Thing's FAT: blocks 0-3
        var fat = ProgramStore.ReserveKernelBlocks(plain, 12)!;
        Assert.Empty(ProgramStore.ProgramBlocks(fat));                      // it used them: gone
        Assert.Equal(ProgramStore.WriteCounts(plain), ProgramStore.WriteCounts(fat));
    }

    [Fact]
    public void ThePlannerNeverChoosesAKernelBlock()
    {
        var fat = ProgramStore.ReserveKernelBlocks(null, 12)!;
        var upload = ProgramStore.Plan(fat, new byte[42 * 64], reserved: 12);
        Assert.All(upload.BlockWrites, w => Assert.InRange(w.Block, 12, 53));
        Assert.Throws<ArgumentException>(() => ProgramStore.Plan(fat, new byte[43 * 64], reserved: 12));
    }
}

public class Wren24SessionTests
{
    [Fact]
    public void TheEmulatedWren24RunsAProgramAroundItsSerialCode()
    {
        var kernel = Wren24KernelTests.Kernel24.Value;
        var session = new ThingSession(kernel, Wren.Emu.DeviceInfo.Stm8s103f3);
        var serial = Enumerable.Range(ProgramStore.StoreAddress, 12 * 64).Select(a => kernel.Image[a]).ToArray();
        session.Upload(string.Concat(Enumerable.Range(0, 40).Select(i => $"DIM v{i}\n")) +
            "ON START\n" + string.Concat(Enumerable.Range(0, 40).Select(i => $" v{i} = {i}\n TEXT 0, 0, \"x\"\n")) + "END ON\n");
        session.PowerOn();
        session.Run(0.3);
        var after = Enumerable.Range(ProgramStore.StoreAddress, 12 * 64).Select(a => session.Mcu.Read(a)).ToArray();
        Assert.Equal(serial, after);
        Assert.Equal(0, session.Mcu.Read(kernel.Symbol("vm_fault")));
        int vars = kernel.Symbol("VARS");
        Assert.Equal(39, session.Mcu.Read(vars + 2 * 39 + 1));
    }
}
