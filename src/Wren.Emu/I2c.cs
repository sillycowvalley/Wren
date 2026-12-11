namespace Wren.Emu;

/// <summary>A device on the I2C bus, such as the OLED's SSD1315.</summary>
public interface II2cDevice
{
    /// <summary>The device was addressed after a START. read is the R/W bit.</summary>
    void Start(bool read);

    /// <summary>A byte from the master. Returns true to acknowledge.</summary>
    bool Write(byte value);

    /// <summary>A byte for the master.</summary>
    byte Read();

    void Stop();
}

/// <summary>The I2C bus: devices by 7-bit address.</summary>
public sealed class I2cBus
{
    private readonly Dictionary<int, II2cDevice> devices = new();
    private II2cDevice? selected;

    public void Attach(int address7, II2cDevice device) => devices[address7] = device;

    /// <summary>Sends the address byte after a START. Returns true when a device acknowledges.</summary>
    public bool Address(byte addressByte)
    {
        selected?.Stop();
        selected = devices.GetValueOrDefault(addressByte >> 1);
        selected?.Start((addressByte & 1) != 0);
        return selected != null;
    }

    public bool Write(byte value) => selected?.Write(value) ?? false;

    public byte Read() => selected?.Read() ?? 0xFF;

    public void Stop()
    {
        selected?.Stop();
        selected = null;
    }
}

/// <summary>
/// The I2C peripheral in master mode, taking the wire's time: a START takes one SCL period,
/// and the address and each byte nine (eight bits and the acknowledge), at the rate CCR sets
/// (RM0016 21.7.11). DR is double-buffered as on the chip: a byte written while another is
/// going out waits in DR with TXE clear, and BTF is set once a byte has gone and DR is empty.
/// A byte the device does not acknowledge sets AF instead. Reading from a device takes no
/// time, and slave mode is not modelled.
/// </summary>
public sealed class I2cPeripheral : Peripheral
{
    public const int Address = 0x5210;

    // Offsets from 0x5210
    private const int Cr1 = 0, Cr2 = 1, Freqr = 2, Oarl = 3, Oarh = 4, Dr = 6, Sr1 = 7, Sr2 = 8, Sr3 = 9,
        Itr = 0xA, Ccrl = 0xB, Ccrh = 0xC, Triser = 0xD;

    // SR1
    private const byte Sb = 0x01, AddrFlag = 0x02, Btf = 0x04, Rxne = 0x40, Txe = 0x80;
    // SR2
    private const byte Af = 0x04;
    // SR3
    private const byte Msl = 0x01, Busy = 0x02, Tra = 0x04;

    private readonly byte[] regs = new byte[15];

    // The wire: what is going out and how many master clock cycles it has left.
    private enum Wire { Idle, Start, Address, Data }
    private Wire wire;
    private int wireLeft;
    private byte shifting;          // the address or data byte going out
    private bool dataWaiting;       // DR holds a byte to send after it

    private readonly InterruptController itc;

    public I2cPeripheral(InterruptController itc) : base("I2C", Address, 15)
    {
        this.itc = itc;
        itc.Connect(Irq.I2c, RequestingInterrupt);
        Reset();
    }

    public I2cBus Bus { get; } = new();

    private bool Enabled => (regs[Cr1] & 1) != 0;

    private bool RequestingInterrupt()
    {
        byte itr = regs[Itr];
        byte sr1 = regs[Sr1];
        bool events = (itr & 0x02) != 0 && ((sr1 & (Sb | AddrFlag | Btf | 0x10)) != 0
            || ((itr & 0x04) != 0 && (sr1 & (Txe | Rxne)) != 0));
        bool errors = (itr & 0x01) != 0 && (regs[Sr2] & 0x2F) != 0;
        return events || errors;
    }

    public override byte Read(int offset)
    {
        switch (offset)
        {
            case Dr:
            {
                byte v = regs[Dr];
                regs[Sr1] &= unchecked((byte)~(Rxne | Btf));
                bool receiving = (regs[Sr3] & (Msl | Tra)) == Msl;
                if (receiving && (regs[Cr2] & 0x04) != 0)
                {
                    // ACK set: the next byte is wanted.
                    regs[Dr] = Bus.Read();
                    regs[Sr1] |= Rxne;
                }
                return v;
            }
            case Sr3:
            {
                byte v = regs[Sr3];
                if ((regs[Sr1] & AddrFlag) != 0)
                {
                    // Reading SR1 then SR3 clears ADDR and starts the data phase.
                    regs[Sr1] &= unchecked((byte)~AddrFlag);
                    if ((regs[Sr3] & Tra) != 0) regs[Sr1] |= Txe;
                    else
                    {
                        regs[Dr] = Bus.Read();
                        regs[Sr1] |= Rxne;
                    }
                }
                return v;
            }
            default:
                return regs[offset];
        }
    }

    public override void Write(int offset, byte value)
    {
        switch (offset)
        {
            case Cr1:
                regs[Cr1] = value;
                if (!Enabled)
                {
                    regs[Sr1] = 0;
                    regs[Sr3] = 0;
                }
                break;
            case Cr2:
                if ((value & 0x80) != 0) { Reset(); return; } // SWRST
                regs[Cr2] = (byte)(value & 0x0C);
                if (!Enabled) break;
                if ((value & 0x01) != 0)
                {
                    // START (or repeated START): SB once it is on the wire.
                    regs[Sr1] = 0;
                    regs[Sr3] |= Msl | Busy;
                    Send(Wire.Start, 0, 1);
                }
                if ((value & 0x02) != 0)
                {
                    // STOP
                    Bus.Stop();
                    regs[Sr1] = 0;
                    regs[Sr3] = 0;
                    wire = Wire.Idle;
                    dataWaiting = false;
                }
                break;
            case Dr:
                regs[Dr] = value;
                if (!Enabled) break;
                if ((regs[Sr1] & Sb) != 0)
                {
                    // Address phase: the address goes out, then ADDR or AF.
                    regs[Sr1] &= unchecked((byte)~Sb);
                    Send(Wire.Address, value, 9);
                }
                else if ((regs[Sr3] & (Msl | Tra)) == (Msl | Tra))
                {
                    regs[Sr1] &= unchecked((byte)~Btf);
                    if (wire == Wire.Idle)
                    {
                        Send(Wire.Data, value, 9);      // straight to the shift register: DR is empty again
                        regs[Sr1] |= Txe;
                    }
                    else
                    {
                        dataWaiting = true;             // waits in DR
                        regs[Sr1] &= unchecked((byte)~Txe);
                    }
                }
                break;
            case Sr1:
            case Sr3:
                break; // read-only
            case Sr2:
                regs[Sr2] &= value; // write 0 to clear
                break;
            default:
                regs[offset] = value;
                break;
        }
    }

    private void Send(Wire what, byte value, int periods)
    {
        wire = what;
        shifting = value;
        wireLeft = periods * SclPeriod;
    }

    /// <summary>Master clock cycles in one SCL period, from CCR (RM0016 21.7.11).</summary>
    private int SclPeriod
    {
        get
        {
            int ccr = ((regs[Ccrh] & 0x0F) << 8) | regs[Ccrl];
            if (ccr == 0) ccr = 1;
            if ((regs[Ccrh] & 0x80) == 0) return 2 * ccr;              // standard mode
            return (regs[Ccrh] & 0x40) != 0 ? 25 * ccr : 3 * ccr;       // fast mode, DUTY 16/9 or 2
        }
    }

    public override int CyclesUntilEvent => wire == Wire.Idle ? int.MaxValue : wireLeft;

    public override void Tick(int masterCycles)
    {
        if (wire == Wire.Idle) return;
        wireLeft -= masterCycles;
        if (wireLeft > 0) return;
        var done = wire;
        wire = Wire.Idle;
        itc.Invalidate();
        switch (done)
        {
            case Wire.Start:
                regs[Sr1] |= Sb;
                break;
            case Wire.Address:
                bool read = (shifting & 1) != 0;
                if (Bus.Address(shifting))
                {
                    // A master transmitter's data register is empty as the address is
                    // acknowledged: the chip sets TXE with ADDR (ST's library waits for both).
                    regs[Sr1] |= read ? AddrFlag : (byte)(AddrFlag | Txe);
                    regs[Sr3] = (byte)(read ? regs[Sr3] & ~Tra : regs[Sr3] | Tra);
                }
                else
                {
                    regs[Sr2] |= Af;
                }
                break;
            case Wire.Data:
                if (!Bus.Write(shifting))
                {
                    // Not acknowledged: AF, and neither TXE nor BTF (RM0016 21.4.6): a master
                    // that only waits for TXE waits for ever.
                    regs[Sr1] &= unchecked((byte)~(Txe | Btf));
                    regs[Sr2] |= Af;
                    dataWaiting = false;
                }
                else if (dataWaiting)
                {
                    dataWaiting = false;
                    Send(Wire.Data, regs[Dr], 9);
                    regs[Sr1] |= Txe;
                }
                else
                {
                    regs[Sr1] |= Btf;
                }
                break;
        }
    }

    public override void Reset()
    {
        wire = Wire.Idle;
        dataWaiting = false;
        Array.Clear(regs);
        regs[Triser] = 0x02;
        Bus.Stop();
    }
}
