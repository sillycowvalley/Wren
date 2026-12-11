namespace Wren.Emu;

/// <summary>
/// UART1 (RM0016 section 22), asynchronous 8N1 only: what a USB-serial chip on PD5 (TX) and
/// PD6 (RX) needs. Registers at $5230: SR, DR, BRR1, BRR2, CR1, CR2, CR3, CR4, CR5, GTR, PSCR.
///
/// A byte takes 10 bit times on the line, a bit being UART_DIV master clocks (BRR1 holds
/// DIV[11:4], BRR2 DIV[15:12] and DIV[3:0]). Transmit: a write to DR moves the byte into the
/// shift register when it is free (TXE stays set), and the byte leaves on <see cref="Transmitted"/>
/// once its 10 bit times have passed, setting TC when nothing follows. Receive: bytes from the
/// outside (<see cref="Receive"/>) arrive one byte time apart; each sets RXNE, or OR if the last
/// one was not read. Reading DR clears RXNE, and OR after a read of SR.
/// IRQ 17 asks when TIEN and TXE, or TCIEN and TC; IRQ 18 when RIEN and RXNE or OR.
/// </summary>
public sealed class Uart1 : Peripheral
{
    public const int Address = 0x5230;

    private const byte Txe = 0x80, Tc = 0x40, Rxne = 0x20, Or = 0x08;
    private const byte Tien = 0x80, Tcien = 0x40, Rien = 0x20, Ten = 0x08, Ren = 0x04;

    private readonly byte[] regs = new byte[11];
    private byte sr;
    private byte dr;            // the received byte
    private byte txHolding;     // TDR, while TXE is clear
    private int txShifting = -1;
    private int txRemaining;    // master cycles left on the byte being sent
    private int rxRemaining;    // master cycles until the next received byte is in DR
    private bool srReadSinceOverrun;
    private readonly Queue<byte> incoming = new();

    private readonly InterruptController itc;

    public Uart1(InterruptController itc) : base("UART1", Address, 11)
    {
        this.itc = itc;
        itc.Connect(Irq.Uart1Tx, () => ((regs[5] & Tien) != 0 && (sr & Txe) != 0) || ((regs[5] & Tcien) != 0 && (sr & Tc) != 0));
        itc.Connect(Irq.Uart1Rx, () => (regs[5] & Rien) != 0 && (sr & (Rxne | Or)) != 0);
        Reset();
    }

    /// <summary>Raised with each byte as its stop bit leaves PD5.</summary>
    public event Action<byte>? Transmitted;

    /// <summary>UART_DIV from BRR1 and BRR2: master clocks per bit.</summary>
    public int Divider => (regs[3] & 0xF0) << 8 | regs[2] << 4 | (regs[3] & 0x0F);

    /// <summary>Master clocks one byte takes on the line (start, 8 data, stop).</summary>
    public int ByteTime => 10 * Math.Max(Divider, 16);

    public bool TransmitterEnabled => (regs[5] & Ten) != 0;
    public bool ReceiverEnabled => (regs[5] & Ren) != 0;

    /// <summary>Bytes from the outside not yet in DR.</summary>
    public int Pending => incoming.Count;

    /// <summary>Bytes from the outside, as a USB-serial chip sends them on PD6. Lost while the receiver is off.</summary>
    public void Receive(IEnumerable<byte> data)
    {
        foreach (byte b in data) incoming.Enqueue(b);
        if (rxRemaining == 0 && incoming.Count > 0) rxRemaining = ByteTime;
    }

    public void Receive(params byte[] data) => Receive((IEnumerable<byte>)data);

    public override byte Read(int offset)
    {
        switch (offset)
        {
            case 0:
                if ((sr & Or) != 0) srReadSinceOverrun = true;
                return sr;
            case 1:
                sr &= unchecked((byte)~Rxne);
                if (srReadSinceOverrun)
                {
                    sr &= unchecked((byte)~Or);
                    srReadSinceOverrun = false;
                }
                return dr;
            default:
                return regs[offset];
        }
    }

    public override void Write(int offset, byte value)
    {
        switch (offset)
        {
            case 0:
                sr &= (byte)(value | ~(Tc | Rxne)); // TC and RXNE are cleared by writing 0
                return;
            case 1:
                if (!TransmitterEnabled) return;
                sr &= unchecked((byte)~Tc);
                if (txShifting < 0) StartShift(value);
                else
                {
                    txHolding = value;
                    sr &= unchecked((byte)~Txe);
                }
                return;
            default:
                regs[offset] = value;
                return;
        }
    }

    private void StartShift(byte value)
    {
        txShifting = value;
        txRemaining = ByteTime;
        sr |= Txe;
    }

    public override int CyclesUntilEvent => Math.Min(txShifting >= 0 ? txRemaining : int.MaxValue, rxRemaining > 0 ? rxRemaining : int.MaxValue);

    public override void Tick(int masterCycles)
    {
        if (txShifting >= 0)
        {
            txRemaining -= masterCycles;
            if (txRemaining <= 0)
            {
                byte sent = (byte)txShifting;
                txShifting = -1;
                if ((sr & Txe) == 0) StartShift(txHolding);
                else sr |= Tc;
                itc.Invalidate();
                Transmitted?.Invoke(sent);
            }
        }
        if (rxRemaining > 0)
        {
            rxRemaining -= masterCycles;
            if (rxRemaining <= 0)
            {
                byte b = incoming.Dequeue();
                if (ReceiverEnabled)
                {
                    if ((sr & Rxne) != 0) sr |= Or; // the byte in DR was not read: this one is lost
                    else
                    {
                        dr = b;
                        sr |= Rxne;
                    }
                }
                rxRemaining = incoming.Count > 0 ? ByteTime : 0;
                itc.Invalidate();
            }
        }
    }

    public override void Reset()
    {
        Array.Clear(regs);
        sr = Txe | Tc;
        dr = 0;
        txHolding = 0;
        txShifting = -1;
        txRemaining = 0;
        rxRemaining = 0;
        srReadSinceOverrun = false;
        incoming.Clear();
    }
}
