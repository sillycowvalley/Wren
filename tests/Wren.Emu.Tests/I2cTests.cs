using Wren.Emu;
using Xunit;

namespace Wren.Emu.Tests;

/// <summary>The emulated I2C peripheral as the OLED Thing's display driver uses it.</summary>
public class I2cTests
{
    private const int Cr1 = 0x5210, Cr2 = 0x5211, Freqr = 0x5212, Dr = 0x5216, Sr1 = 0x5217, Sr3 = 0x5219,
        Ccrl = 0x521B, Ccrh = 0x521C;
    private const int Period = 39;  // the kernel's 400 kHz: fast mode, CCR 13, 3 x 13 master cycles

    /// <summary>An OLED Thing with I2C set up as the kernel does it, at 400 kHz.</summary>
    private static Stm8Device FastMode()
    {
        var thing = new OledThing();
        var mcu = thing.Mcu;
        mcu.PowerOn();
        mcu.Write(Freqr, 16);
        mcu.Write(Ccrl, 13);
        mcu.Write(Ccrh, 0x80);
        mcu.Write(Cr1, 0x01);       // PE
        return mcu;
    }

    [Fact]
    public void AMasterTransmitterSeesTxeWithAddr()
    {
        var mcu = FastMode();
        mcu.Write(Cr2, 0x01);       // START
        mcu.I2c.Tick(Period);
        Assert.Equal(0x01, mcu.Read(Sr1) & 0x01);                 // SB
        mcu.Write(Dr, OledThing.OledAddress << 1);                // write address
        mcu.I2c.Tick(9 * Period);
        Assert.Equal(0x82, mcu.Read(Sr1) & 0x82);                 // ADDR and TXE together
    }

    [Fact]
    public void TheWireTakesItsTime()
    {
        var mcu = FastMode();
        mcu.Write(Cr2, 0x01);
        mcu.I2c.Tick(Period - 1);
        Assert.Equal(0, mcu.Read(Sr1) & 0x01);                    // START still going out
        mcu.I2c.Tick(1);
        Assert.Equal(0x01, mcu.Read(Sr1) & 0x01);
        mcu.Write(Dr, OledThing.OledAddress << 1);
        mcu.I2c.Tick(9 * Period - 1);
        Assert.Equal(0, mcu.Read(Sr1) & 0x02);                    // address: nine SCL periods
        mcu.I2c.Tick(1);
        Assert.Equal(0x02, mcu.Read(Sr1) & 0x02);
        mcu.Read(Sr3);                                            // clears ADDR

        // DR is double-buffered: the first byte goes straight out, the second waits in DR.
        mcu.Write(Dr, 0x00);
        Assert.Equal(0x80, mcu.Read(Sr1) & 0x84);                 // TXE, no BTF
        mcu.Write(Dr, 0xAE);
        Assert.Equal(0x00, mcu.Read(Sr1) & 0x84);                 // DR full
        mcu.I2c.Tick(9 * Period);
        Assert.Equal(0x80, mcu.Read(Sr1) & 0x84);                 // the second byte moved out of DR
        mcu.I2c.Tick(9 * Period);
        Assert.Equal(0x84, mcu.Read(Sr1) & 0x84);                 // both sent: BTF
    }
}
