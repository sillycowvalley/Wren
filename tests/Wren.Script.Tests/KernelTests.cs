using Xunit;

namespace Wren.Script.Tests;

public class KernelTests
{
    [Fact]
    public void OpcodeTableMatchesTheCompiler()
    {
        Assert.Equal(Op.PushByte, Run.Kernel.Symbol("OP_FIRST"));
        Assert.Equal(Op.NextLocalLimit - Op.PushByte + 1, Run.Kernel.Symbol("OP_COUNT"));
    }

    [Fact]
    public void KernelEndsBelowItsInfoBlockAndTheFontsBelowTheStore()
    {
        Assert.True(Run.Kernel.Symbol("kernel_end") <= KernelInfo.Address, $"The kernel's code ends at ${Run.Kernel.Symbol("kernel_end"):X4}");
        Assert.Equal(KernelInfo.Address + KernelInfo.Size, Run.Kernel.Symbol("FontNormal") < Run.Kernel.Symbol("FontSmall") ? Run.Kernel.Symbol("FontNormal") : Run.Kernel.Symbol("FontSmall"));
        Assert.True(Run.Kernel.Symbol("fonts_end") <= StoreLayout.Version3.StoreAddress, $"The fonts end at ${Run.Kernel.Symbol("fonts_end"):X4}");
        int end = Run.Kernel.Image.Bytes.Max(kv => kv.Key);
        Assert.True(end < StoreLayout.Version3.StoreAddress, $"The kernel ends at ${end:X4}");
        Assert.Equal((StoreLayout.Version3.StoreAddress - 0x8000) / 64, Run.Kernel.Image[0x4801]);   // UBC locks the fonts too
    }

    [Fact]
    public void FatLayoutMatchesTheKernel()
    {
        Assert.Equal(StoreLayout.Version3.StoreAddress, Run.Kernel.Symbol("STORE"));
        Assert.Equal(StoreLayout.Version3.Blocks, Run.Kernel.Symbol("STORE_BLOCKS"));
        Assert.Equal(ProgramStore.FatAddress + StoreLayout.Version3.SettingsOffset, Run.Kernel.Symbol("SETTINGS"));
        Assert.Equal(StoreLayout.Version3.FatVersion, Run.Kernel.Symbol("FAT_FORMAT"));
        Assert.Equal(KernelInfo.Address, Run.Kernel.Symbol("INFO"));
    }

    [Theory]
    [InlineData(Board.OledThing, 7)]
    [InlineData(Board.LedThing, 4)]
    [InlineData(Board.Wren24, 7)]
    public void EachBoardsKernelIsTheVersionWrenUploadsTo(Board board, int version)
    {
        var kernel = Kernel.Assemble(Path.Combine(AppContext.BaseDirectory, "firmware"), board);
        Assert.Equal(version, kernel.Symbol("KERNEL_VERSION"));
        Assert.Equal(version, KernelInfo.CurrentVersion(board));
        Assert.True(KernelInfo.Of(kernel.Image)!.IsCurrent);
    }

    [Fact]
    public void TheInfoBlockDescribesTheKernel()
    {
        var info = KernelInfo.Of(Run.Kernel.Image)!;
        Assert.Equal(Board.OledThing, info.Board);
        Assert.Equal(Run.Kernel.Symbol("KERNEL_VERSION"), info.KernelVersion);
        Assert.Equal(StoreLayout.Version3.FatVersion, info.FatVersion);
        Assert.Equal(StoreLayout.Version3.StoreAddress, info.StoreAddress);
        Assert.Equal(StoreLayout.Version3.Blocks, info.StoreBlocks);
        Assert.Equal(128, info.EepromSize);
        Assert.Equal(ProgramStore.FatAddress + StoreLayout.Version3.SettingsOffset, info.SettingsAddress);
        Assert.Equal(StoreLayout.Version3.SettingsSize, info.SettingsSize);

        var large = KernelInfo.Of(KernelInfo.ForEeprom(Run.Kernel.Image, 640))!;
        Assert.Equal(640, large.EepromSize);
        Assert.Equal(0x4080, large.SettingsAddress);
        Assert.Equal(512, large.SettingsSize);
    }

    private static readonly Lazy<Kernel> LedKernel = new(() =>
        Kernel.Assemble(Path.Combine(AppContext.BaseDirectory, "firmware"), Board.LedThing));

    [Fact]
    public void TheLedKernelHasLedsAndNamesItsBoard()
    {
        var led = LedKernel.Value;
        Assert.Equal(Board.LedThing, led.Board);
        Assert.Equal(Op.NextLocalLimit - Op.PushByte + 1, led.Symbol("OP_COUNT"));
        var info = KernelInfo.Of(led.Image)!;
        Assert.Equal(Board.LedThing, info.Board);
        Assert.Equal(StoreLayout.Version2, info.Layout);
        Assert.True(led.Image.Bytes.Max(kv => kv.Key) < StoreLayout.Version2.StoreAddress);
        Assert.Equal(ProgramStore.FatAddress + StoreLayout.Version2.SettingsOffset, info.SettingsAddress);
        Assert.True(led.Symbol("kernel_end") < KernelInfo.Address);
        // The symbols the debugger reads are where the OLED kernel has them.
        foreach (string name in new[] { "vpc", "vip", "vphys", "vbase", "fp", "csp", "evt_id", "evt_value", "vm_fault", "VARS" })
            Assert.Equal(Run.Kernel.Symbol(name), led.Symbol(name));
        Assert.False(led.Assembly.Symbols.ContainsKey("oled_show"));
    }
}
