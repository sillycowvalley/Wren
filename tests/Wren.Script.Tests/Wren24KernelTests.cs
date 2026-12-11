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
        int first = StoreLayout.Version3.StoreAddress, top = first + 12 * ProgramStore.BlockSize;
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
        Assert.Equal(StoreLayout.Version3.StoreAddress, info.StoreAddress);
    }

    [Fact]
    public void TheOptionBytesProtectTheSerialCodeToo()
    {
        var image = Kernel24.Value.Image;
        Assert.Equal(102, image[0x4801]);        // $8000-$997F: the kernel, its fonts and its serial code
        Assert.Equal(0xFF - 102, image[0x4802]);
    }

    [Fact]
    public void LedsIsInItsOpcodeTable()
    {
        Assert.Equal(Op.NextLocalLimit - Op.PushByte + 1, Kernel24.Value.Symbol("OP_COUNT"));
    }
}

public class ReserveKernelBlocksTests
{
    [Fact]
    public void AnUnformattedFatGetsTheKernelsBlocksAndNoProgram()
    {
        var fat = StoreLayout.Version3.ReserveKernelBlocks(null, 12)!;
        Assert.True(StoreLayout.Version3.IsFormatted(fat));
        Assert.Equal(ProgramStore.FreeBlock, fat[1]);
        for (int b = 0; b < StoreLayout.Version3.Blocks; b++)
            Assert.Equal(b < 12 ? ProgramStore.KernelBlock : ProgramStore.FreeBlock, fat[ProgramStore.ChainOffset + b]);
    }

    [Fact]
    public void AProgramClearOfTheBlocksStays()
    {
        var program = new byte[200];
        var upload = StoreLayout.Version3.Plan(null, program, reserved: 12);
        Assert.Null(StoreLayout.Version3.ReserveKernelBlocks(upload.Fat, 12));      // already so
        var plain = StoreLayout.Version3.Plan(null, program).Fat;                   // a Thing's FAT: blocks 0-3
        var fat = StoreLayout.Version3.ReserveKernelBlocks(plain, 12)!;
        Assert.Empty(StoreLayout.Version3.ProgramBlocks(fat));                      // it used them: gone
        Assert.Equal(StoreLayout.Version3.WriteCounts(plain), StoreLayout.Version3.WriteCounts(fat));
    }

    [Fact]
    public void ThePlannerNeverChoosesAKernelBlock()
    {
        var fat = StoreLayout.Version3.ReserveKernelBlocks(null, 12)!;
        var upload = StoreLayout.Version3.Plan(fat, new byte[26 * 64], reserved: 12);
        Assert.All(upload.BlockWrites, w => Assert.InRange(w.Block, 12, 37));
        Assert.Throws<ArgumentException>(() => StoreLayout.Version3.Plan(fat, new byte[27 * 64], reserved: 12));
    }
}

public class Wren24SessionTests
{
    [Fact]
    public void TheEmulatedWren24RunsAProgramAroundItsSerialCode()
    {
        var kernel = Wren24KernelTests.Kernel24.Value;
        var session = new ThingSession(kernel, Wren.Emu.DeviceInfo.Stm8s103f3);
        var serial = Enumerable.Range(StoreLayout.Version3.StoreAddress, 12 * 64).Select(a => kernel.Image[a]).ToArray();
        session.Upload(string.Concat(Enumerable.Range(0, 40).Select(i => $"DIM v{i}\n")) +
            "ON START\n" + string.Concat(Enumerable.Range(0, 40).Select(i => $" v{i} = {i}\n TEXT 0, 0, \"x\"\n")) + "END ON\n");
        session.PowerOn();
        session.Run(0.3);
        var after = Enumerable.Range(StoreLayout.Version3.StoreAddress, 12 * 64).Select(a => session.Mcu.Read(a)).ToArray();
        Assert.Equal(serial, after);
        Assert.Equal(0, session.Mcu.Read(kernel.Symbol("vm_fault")));
        int vars = kernel.Symbol("VARS");
        Assert.Equal(39, session.Mcu.Read(vars + 2 * 39 + 1));
    }

    [Fact]
    public void TheSessionIsWren24ItsSerialLinesReadOneAndLedsLightsTheUserLed()
    {
        var kernel = Wren24KernelTests.Kernel24.Value;
        var session = new ThingSession(kernel, Wren.Emu.DeviceInfo.Stm8s003f3);   // Wren 24 is always the S103
        Assert.NotNull(session.Wren24);
        Assert.Equal("STM8S103F3", session.Mcu.Info.Name);
        session.Upload("DIM v\nON EVERY 5\n v = INPUTS\n LEDS (v AND 1)\nEND ON\n");
        session.PowerOn();
        session.SetInputs(0x80);                               // D7 high, the rest low
        session.Run(0.2);
        int vars = kernel.Symbol("VARS");
        Assert.Equal(0xE0, session.Mcu.Read(vars + 1));       // D5 and D6 read 1, whatever is asked
        Assert.Equal(0xE0, session.Inputs);
        Assert.False(session.Wren24!.UserLed);
        session.SetInputs(0x81);                               // D0 high: LEDS 1 drives D7 low
        session.Run(0.1);
        Assert.True(session.Wren24.UserLed);
        session.SetInputs(0x00);                               // and a low on D7 from outside shows too
        session.Run(0.1);
        Assert.True(session.Wren24.UserLed);
        session.SetInputs(0x81);
        session.Run(0.1);
        session.Wren24.LedLinked = false;                      // J3 cut
        Assert.False(session.Wren24.UserLed);
    }

    [Fact]
    public void WithTheOledKernelWren24ReadsAllEightInputs()
    {
        var oled = Kernel.Assemble(Path.Combine(AppContext.BaseDirectory, "firmware"), Board.OledThing);
        var session = new ThingSession(oled, Wren.Emu.DeviceInfo.Stm8s103f3, wren24Board: true);
        Assert.NotNull(session.Wren24);
        Assert.False(session.Wren24!.SerialPort);
        session.Upload("DIM v\nON EVERY 5\n v = INPUTS\nEND ON\n");
        session.PowerOn();
        int vars = oled.Symbol("VARS");
        foreach (byte value in new byte[] { 0x00, 0xFF, 0x20, 0x40, 0x9F, 0xA5 })
        {
            session.SetInputs(value);
            session.Run(0.1);
            Assert.Equal(value, session.Mcu.Read(vars + 1));
        }
    }
}

public class PeripheralClockTests
{
    [Theory]
    [InlineData(Board.OledThing, 0x11, 0x08)]    // I2C, TIM4; the ADC
    [InlineData(Board.LedThing, 0x10, 0x00)]     // TIM4
    [InlineData(Board.Wren24, 0x15, 0x08)]       // I2C, UART1, TIM4; the ADC
    public void OnlyThePeripheralsTheKernelUsesAreClocked(Board board, int pckenr1, int pckenr2)
    {
        var kernel = Kernel.Assemble(Path.Combine(AppContext.BaseDirectory, "firmware"), board);
        var session = new ThingSession(kernel, Wren.Emu.DeviceInfo.Stm8s103f3);
        session.Upload("DIM n\nON EVERY 5\n n = n + 1\nEND ON\n");
        session.PowerOn();
        session.Run(0.3);
        Assert.Equal(pckenr1, session.Mcu.Read(0x50C7));
        Assert.Equal(pckenr2, session.Mcu.Read(0x50CA));
        Assert.True(session.Mcu.Read(kernel.Symbol("VARS") + 1) > 20);       // the tick still runs
    }
}
