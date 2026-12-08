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
