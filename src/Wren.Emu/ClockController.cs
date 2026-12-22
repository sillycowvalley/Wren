namespace Wren.Emu;

/// <summary>
/// The clock controller. Only the internal 16 MHz HSI is modelled (the Thing has no crystal).
/// CLK_CKDIVR sets the master clock (HSI / 1, 2, 4, 8) and the CPU clock (master / 1 to 128).
/// </summary>
public sealed class ClockController : Peripheral
{
    public const int Address = 0x50C0;
    public const int HsiFrequency = 16_000_000;

    private static readonly byte[] ResetValues =
    {
        0x03, // ICKR: HSI on and ready
        0x00, // ECKR
        0x00, // (reserved)
        0xE1, // CMSR: HSI selected
        0xE1, // SWR
        0x00, // SWCR
        0x18, // CKDIVR: HSI/8, CPU/1
        0xFF, // PCKENR1
        0x00, // CSSR
        0x00, // CCOR
        0xFF, // PCKENR2
        0x00, // (reserved)
        0x00, // HSITRIMR
        0x00, // SWIMCCR
    };

    private readonly byte[] values = new byte[ResetValues.Length];

    public ClockController() : base("CLK", Address, ResetValues.Length)
    {
        Reset();
    }

    public int Ckdivr => values[6];

    /// <summary>Master clock in Hz, which the peripherals run from.</summary>
    public int MasterFrequency => HsiFrequency >> MasterShift;

    /// <summary>The HSI divider for the master clock, as a shift (HSIDIV: 1, 2, 4 or 8).</summary>
    public int MasterShift => (Ckdivr >> 3) & 3;

    /// <summary>Master clock cycles per CPU cycle.</summary>
    public int CpuDivider => 1 << (Ckdivr & 7);

    /// <summary>
    /// Whether a peripheral's clock is on (CLK_PCKENR1/2; the bits are in the S003's and
    /// S103's datasheets, table 2): I2C, SPI, UART1 and TIM4 are PCKENR1 bits 0, 1, 3 and 4 (bit 2
    /// is reserved: it is UART1 only on the larger STM8S parts); AWU and ADC are PCKENR2 bits 2 and 3. A
    /// peripheral with its clock off neither counts nor takes register writes.
    /// </summary>
    public bool I2cClocked => (values[7] & 0x01) != 0;
    public bool Uart1Clocked => (values[7] & 0x08) != 0;
    public bool Tim4Clocked => (values[7] & 0x10) != 0;
    public bool AdcClocked => (values[10] & 0x08) != 0;

    public override byte Read(int offset) => values[offset];

    public override void Write(int offset, byte value)
    {
        switch (offset)
        {
            case 0: values[0] = (byte)((value & 0x3D) | 0x02); break; // keep HSIRDY
            case 3: break; // CMSR is read-only
            case 6: values[6] = (byte)(value & 0x1F); break;
            default: values[offset] = value; break;
        }
    }

    public override void Reset() => Array.Copy(ResetValues, values, values.Length);
}
