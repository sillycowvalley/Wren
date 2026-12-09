namespace Wren.Emu;

/// <summary>
/// A board wired as the OLED Thing: the OLED Thing itself (or the development board), or
/// Wren 24. What the app and testbenches drive: the inputs, the mode and spare pins, the
/// analog levels, the OLED.
/// </summary>
public interface IOledBoard
{
    Stm8Device Mcu { get; }
    Ssd1315 Oled { get; }

    /// <summary>The value on b0-b7 as last set.</summary>
    byte Inputs { get; }

    /// <summary>Drives b0-b7 from a byte (bit 0 = b0). On Wren 24, b5 and b6 are its serial lines and are left alone.</summary>
    void SetInputs(byte value);

    void SetInput(int bit, PinDrive drive);

    bool HexLow { get; set; }
    bool BarLow { get; set; }
    bool InvLow { get; set; }
    bool Pd2Low { get; set; }
    bool Pd3Low { get; set; }
    int? AnalogPd2 { get; set; }
    int? AnalogPd3 { get; set; }

    void PowerOn();
    void Reset();
}
