namespace Wren.Emu;

/// <summary>
/// Wren 24 (docs/Wren24.md): an STM8S103F3 wired as the OLED Thing, with UART1 on a CH343P
/// USB-serial chip and a user LED on D7.
///
///   D0-D4  PC7, PC6, PC5, PC4, PC3     D7  PD4, the user LED: VCC, LED, 6.8 kOhm, J3, PD4
///   D5 RX  PD6, from the CH343P's TXD through 1 kOhm (it idles high)
///   D6 TX  PD5, to the CH343P's RXD through 1 kOhm
///   HEX    PA1   BAR PA2   INV PA3   PD2, PD3    (pull-ups in the kernel; no jumpers)
///   OLED   SCL PB4, SDA PB5 (pull-ups on the module), I2C address $3C
///   SWIM   PD1, NRST; DTR resets the chip through D2
///
/// <see cref="FromComputer"/> is the CH343P sending to the chip; <see cref="ToComputer"/>
/// holds what the chip sent.
/// </summary>
public sealed class Wren24 : IOledBoard
{
    public const int OledAddress = 0x3C;

    private static readonly (char Port, int Pin)[] InputPins =
    {
        ('C', 7), ('C', 6), ('C', 5), ('C', 4), ('C', 3), ('D', 6), ('D', 5), ('D', 4),
    };

    public Wren24()
    {
        Mcu = new Stm8Device(DeviceInfo.Stm8s103f3);
        Oled = new Ssd1315();
        Mcu.I2c.Bus.Attach(OledAddress, Oled);
        Mcu.PortB.SetExternal(4, PinDrive.High);
        Mcu.PortB.SetExternal(5, PinDrive.High);
        Mcu.PortD.SetExternal(6, PinDrive.High);    // the CH343P's TXD idles high
        Mcu.PortD.SetExternal(4, PinDrive.High);    // the LED and its resistor hold an open D7 near VCC
        Mcu.Uart1.Transmitted += b =>
        {
            ToComputer.Enqueue(b);
            transmitted++;
        };
    }

    public Stm8Device Mcu { get; }
    public Ssd1315 Oled { get; }

    /// <summary>Bytes the chip has sent on PD5, oldest first.</summary>
    public Queue<byte> ToComputer { get; } = new();

    /// <summary>Bytes from the computer, as the CH343P sends them on PD6.</summary>
    public void FromComputer(params byte[] data) => Mcu.Uart1.Receive(data);

    /// <summary>False once J3's trace is cut: the LED is off D7 for good.</summary>
    public bool LedLinked { get; set; } = true;

    /// <summary>The user LED (D6): lit while D7 (PD4) is low and J3 still joins them.</summary>
    public bool UserLed => LedLinked && !Mcu.PortD.Level(4);

    /// <summary>The value on D0-D7 as last set; D5 and D6 always 1 (the serial lines idle high).</summary>
    public byte Inputs { get; private set; } = 0x60;

    /// <summary>Drives D0-D4 and D7 from a byte (bit 0 = D0); D5 and D6 are the serial lines and are left alone.</summary>
    public void SetInputs(byte value)
    {
        for (int bit = 0; bit < 8; bit++)
            if (bit is not (5 or 6)) SetInput(bit, (value & (1 << bit)) != 0 ? PinDrive.High : PinDrive.Low);
    }

    /// <summary>Drives one of D0-D4 or D7; D5 and D6 are the serial lines, so a drive on them does nothing.</summary>
    public void SetInput(int bit, PinDrive drive)
    {
        if (bit is 5 or 6) return;
        var (port, pin) = InputPins[bit];
        if (drive == PinDrive.High) Inputs |= (byte)(1 << bit);
        else Inputs &= (byte)~(1 << bit);
        if (bit == 7 && drive == PinDrive.Floating && LedLinked) drive = PinDrive.High; // the LED's path to VCC
        Port(port).SetExternal(pin, drive);
    }

    /// <summary>PD2: true pulls it to GND.</summary>
    public bool Pd2Low { get => Low('D', 2); set => SetLow('D', 2, value); }

    /// <summary>PD3: true pulls it to GND.</summary>
    public bool Pd3Low { get => Low('D', 3); set => SetLow('D', 3, value); }

    /// <summary>An analog level (0-1023) on PD2 (AIN3), or null for its digital level.</summary>
    public int? AnalogPd2 { get => Mcu.AnalogLevels[3]; set => Mcu.AnalogLevels[3] = value; }

    /// <summary>An analog level (0-1023) on PD3 (AIN4), or null for its digital level.</summary>
    public int? AnalogPd3 { get => Mcu.AnalogLevels[4]; set => Mcu.AnalogLevels[4] = value; }

    /// <summary>The PWR LED: on while the board has power.</summary>
    public bool PowerLed => true;

    /// <summary>Bytes the chip has sent since the TX LED was last looked at: the CH343P lights it as they go.</summary>
    public int TakeTransmitted()
    {
        int n = transmitted;
        transmitted = 0;
        return n;
    }

    private int transmitted;

    /// <summary>HEX (PA1): true wires it to GND.</summary>
    public bool HexLow { get => Low('A', 1); set => SetLow('A', 1, value); }

    /// <summary>BAR (PA2): true wires it to GND.</summary>
    public bool BarLow { get => Low('A', 2); set => SetLow('A', 2, value); }

    /// <summary>INV (PA3): true wires it to GND.</summary>
    public bool InvLow { get => Low('A', 3); set => SetLow('A', 3, value); }

    private bool Low(char port, int pin) => Port(port).GetExternal(pin) == PinDrive.Low;

    private void SetLow(char port, int pin, bool low) =>
        Port(port).SetExternal(pin, low ? PinDrive.Low : PinDrive.Floating);

    private GpioPort Port(char letter) => letter switch
    {
        'A' => Mcu.PortA,
        'B' => Mcu.PortB,
        'C' => Mcu.PortC,
        _ => Mcu.PortD,
    };

    /// <summary>Power on: clears RAM, resets the chip and the OLED.</summary>
    public void PowerOn()
    {
        Oled.Reset();
        Mcu.PowerOn();
        ToComputer.Clear();
    }

    /// <summary>A DTR pulse (or NRST): the chip restarts, the OLED keeps its state.</summary>
    public void Reset() => Mcu.Reset();
}
