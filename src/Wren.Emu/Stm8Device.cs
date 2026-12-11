namespace Wren.Emu;

/// <summary>The sizes that differ between parts of the family.</summary>
public sealed record DeviceInfo(string Name, int FlashSize, int EepromSize, int RamSize, int FlashEndurance, int EepromEndurance)
{
    /// <summary>The Things' chip: 8 KB flash (100 writes), 128 B EEPROM (100k writes), 1 KB RAM.</summary>
    public static readonly DeviceInfo Stm8s003f3 = new("STM8S003F3", 8192, 128, 1024, 100, 100_000);

    /// <summary>The development board's chip: 8 KB flash (10k writes), 640 B EEPROM (300k writes), 1 KB RAM.</summary>
    public static readonly DeviceInfo Stm8s103f3 = new("STM8S103F3", 8192, 640, 1024, 10_000, 300_000);
}

public enum StopReason { TimeUp, Break, Breakpoint, Fault }

/// <summary>
/// An STM8S003F3 or STM8S103F3: CPU, memory and the peripherals Wren models
/// (GPIO, EXTI, ITC, CLK, TIM4, I2C master, UART1, ADC, flash/EEPROM programming).
/// Other peripheral registers hold their values but do nothing; touching one is recorded
/// in UnmodelledPeripherals.
/// </summary>
public sealed class Stm8Device : IBus
{
    public const int RamStart = 0x0000;
    public const int EepromStart = 0x4000;
    public const int OptionStart = 0x4800;
    public const int OptionSize = 0x80;
    public const int RegisterStart = 0x5000;
    public const int RegisterEnd = 0x57FF;
    public const int CpuRegisterStart = 0x7F00;
    public const int FlashStart = 0x8000;

    private const int CfgGcr = 0x7F60;
    private const int WwdgCr = 0x50D1;
    private bool softwareReset;

    private readonly byte[] ram;
    private readonly byte[] eeprom;
    private readonly byte[] flash;
    private readonly byte[] options = new byte[OptionSize];
    private readonly byte[] plainRegisters = new byte[RegisterEnd - RegisterStart + 1];
    private readonly Peripheral?[] registerMap = new Peripheral?[RegisterEnd - RegisterStart + 1];
    private readonly List<Peripheral> peripherals = new();
    private byte cfgGcr;

    public Stm8Device(DeviceInfo info)
    {
        Info = info;
        ram = new byte[info.RamSize];
        eeprom = new byte[info.EepromSize];
        flash = new byte[info.FlashSize];
        EepromWrites = new int[info.EepromSize];
        FlashWrites = new int[info.FlashSize];
        FlashBlockCycles = new int[info.FlashSize / 64];

        Itc = new InterruptController();
        PortA = new GpioPort('A', 0x5000);
        PortB = new GpioPort('B', 0x5005, trueOpenDrainPins: 0x30);
        PortC = new GpioPort('C', 0x500A);
        PortD = new GpioPort('D', 0x500F);
        PortE = new GpioPort('E', 0x5014);
        PortF = new GpioPort('F', 0x5019);
        Exti = new Exti(Itc, new[] { PortA, PortB, PortC, PortD, PortE });
        Clock = new ClockController();
        Tim4 = new Tim4(Itc);
        I2c = new I2cPeripheral(Itc);
        FlashControl = new FlashController(Itc);
        Adc = new Adc(Itc, ChannelLevel);
        Uart1 = new Uart1(Itc);

        foreach (var p in new Peripheral[] { PortA, PortB, PortC, PortD, PortE, PortF, Exti, Clock, Tim4, I2c, FlashControl, Adc, Uart1 })
        {
            peripherals.Add(p);
            for (int i = 0; i < p.Size; i++) registerMap[p.BaseAddress - RegisterStart + i] = p;
        }

        Cpu = new Cpu(this, info.RamSize - 1) { Interrupts = Itc, DataRead = Debug.DataRead };
        ResetOptionBytes();
    }

    public DeviceInfo Info { get; }
    public Cpu Cpu { get; }
    public InterruptController Itc { get; }
    public GpioPort PortA { get; }
    public GpioPort PortB { get; }
    public GpioPort PortC { get; }
    public GpioPort PortD { get; }
    public GpioPort PortE { get; }
    public GpioPort PortF { get; }
    public Exti Exti { get; }
    public ClockController Clock { get; }
    public Tim4 Tim4 { get; }
    public I2cPeripheral I2c { get; }
    public FlashController FlashControl { get; }
    public Adc Adc { get; }

    /// <summary>UART1 on PD5 (TX) and PD6 (RX), 8N1.</summary>
    public Uart1 Uart1 { get; }

    /// <summary>The debug module a programmer drives over SWIM: breakpoints, STALL, freezing peripherals.</summary>
    public DebugModule Debug { get; } = new();

    /// <summary>
    /// Analog levels (0-1023) on the ADC channels, by channel number. A channel with no
    /// level set reads its pin's digital level: 1023 high, 0 low.
    /// </summary>
    public int?[] AnalogLevels { get; } = new int?[16];

    /// <summary>The pin of each ADC channel on the 20-pin parts: AIN2 PC4, AIN3 PD2, AIN4 PD3, AIN5 PD5, AIN6 PD6.</summary>
    private (GpioPort Port, int Pin)? ChannelPin(int channel) => channel switch
    {
        2 => (PortC, 4),
        3 => (PortD, 2),
        4 => (PortD, 3),
        5 => (PortD, 5),
        6 => (PortD, 6),
        _ => null,
    };

    private int ChannelLevel(int channel)
    {
        if (AnalogLevels[channel] is int level) return level;
        return ChannelPin(channel) is { } p && p.Port.Level(p.Pin) ? 1023 : 0;
    }

    /// <summary>How many times firmware has written each EEPROM byte since loading.</summary>
    public int[] EepromWrites { get; }

    /// <summary>How many times firmware has written each flash byte since loading.</summary>
    public int[] FlashWrites { get; }

    /// <summary>Program/erase cycles per 64-byte flash block caused by firmware since loading.</summary>
    public int[] FlashBlockCycles { get; }

    /// <summary>
    /// Flash blocks protected by the UBC option byte (OPT1 at $4801), from $8000, as loaded at
    /// the last reset: like the real chip, a change to the option byte counts only after a reset.
    /// </summary>
    public int ProtectedBlocks => ubcAtReset;

    private int ubcAtReset;

    private int blockStart = -1;
    private int blockBytes;
    private bool debugAccess;

    /// <summary>
    /// A write from the debug interface (SWIM), with the CPU stalled: as Write, but block
    /// programming is allowed, since no CPU code is running from flash.
    /// </summary>
    public void DebugWrite(int address, byte value)
    {
        debugAccess = true;
        try { Write(address, value); }
        finally { debugAccess = false; }
    }

    /// <summary>Names of peripherals the firmware used that Wren does not model.</summary>
    public HashSet<string> UnmodelledPeripherals { get; } = new();

    /// <summary>Time since reset, in 16 MHz HSI ticks.</summary>
    public long HsiTicks { get; private set; }

    public double Seconds => HsiTicks / (double)ClockController.HsiFrequency;

    /// <summary>Addresses where Run stops before executing the instruction.</summary>
    public HashSet<int> Breakpoints { get; } = new();

    /// <summary>When set, a breakpoint only stops Run if this returns true for its address.</summary>
    public Func<int, bool>? BreakpointFilter { get; set; }

    /// <summary>The SWIM pin (PD1) is a GPIO when CFG_GCR.SWD is set.</summary>
    public bool SwimDisabled => (cfgGcr & 1) != 0;

    // ---- Loading and reset ----

    /// <summary>Puts bytes into flash, EEPROM, option bytes or RAM, as a programmer would.</summary>
    public void Load(IEnumerable<KeyValuePair<int, byte>> bytes)
    {
        foreach (var (address, value) in bytes)
        {
            if (address >= FlashStart && address < FlashStart + flash.Length) flash[address - FlashStart] = value;
            else if (address >= EepromStart && address < EepromStart + eeprom.Length) eeprom[address - EepromStart] = value;
            else if (address >= OptionStart && address < OptionStart + OptionSize) options[address - OptionStart] = value;
            else if (address >= RamStart && address < ram.Length) ram[address] = value;
            else throw new ArgumentOutOfRangeException(nameof(bytes), $"Address ${address:X4} is not flash, EEPROM, option bytes or RAM on the {Info.Name}");
        }
        Array.Clear(EepromWrites);
        Array.Clear(FlashWrites);
        Array.Clear(FlashBlockCycles);
        ubcAtReset = options[1]; // a programmer's load is followed by a reset
    }

    /// <summary>Clears flash, EEPROM and RAM, as a programmer's erase would.</summary>
    public void Erase()
    {
        Array.Clear(flash);
        Array.Clear(eeprom);
        Array.Clear(ram);
        ResetOptionBytes();
    }

    private void ResetOptionBytes()
    {
        Array.Clear(options);
        // OPT1-OPT5 and their complements NOPT1-NOPT5 (OPT0, read-out protection, is 0).
        for (int i = 1; i <= 0x0A; i += 2) options[i + 1] = 0xFF;
    }

    /// <summary>A reset (NRST pulled low): RAM is kept, everything else restarts.</summary>
    public void Reset()
    {
        softwareReset = false;
        foreach (var p in peripherals) p.Reset();
        Itc.Reset();
        Array.Clear(plainRegisters);
        cfgGcr = 0;
        Cpu.Reset();
        Debug.Reset(Debug.SwimActive);
        HsiTicks = 0;
        ubcAtReset = options[1]; // option bytes are loaded at reset
    }

    /// <summary>Power on: RAM is cleared, then a reset.</summary>
    public void PowerOn()
    {
        Array.Clear(ram);
        Reset();
    }

    // ---- Running ----

    /// <summary>Runs one instruction (or one interrupt entry), and the peripherals alongside it.</summary>
    public void Step()
    {
        int cpuCycles;
        if (Debug.Stalled || (Cpu.State == CpuState.Running && Debug.BreakBefore(Cpu.PC)))
        {
            // Stalled by the debug module: time passes, the CPU does nothing.
            cpuCycles = 16;
        }
        else if (Cpu.State == CpuState.Running || Itc.Next(Cpu.Level) >= 0)
        {
            cpuCycles = Cpu.Step();
            Debug.EndOfInstruction();
            if (softwareReset)
            {
                softwareReset = false;
                Reset();
                return;
            }
        }
        else
        {
            // Waiting for an interrupt: let time pass in larger steps.
            cpuCycles = 16;
            Cpu.Step();
        }
        int master = cpuCycles * Clock.CpuDivider;
        // Only TIM4, the ADC, UART1 and I2C count time; the others act when their registers are written.
        if (!Debug.FreezesTim4 && Clock.Tim4Clocked) Tim4.Tick(master);
        if (Clock.AdcClocked) Adc.Tick(master);
        if (Clock.Uart1Clocked) Uart1.Tick(master);
        if (Clock.I2cClocked) I2c.Tick(master);
        HsiTicks += (long)master << Clock.MasterShift;   // HSI ticks per master cycle: 16 MHz / fMASTER
    }

    /// <summary>Runs until the given time has passed, a BREAK, a breakpoint or a fault.</summary>
    public StopReason Run(double seconds)
    {
        // Counted as time passed, not up to a clock reading: a reset sets the clock back to 0.
        long remaining = (long)(seconds * ClockController.HsiFrequency);
        bool first = true;
        // The breakpoints do not change during a run: with one or two (the debugger's vm_next and
        // vm_done), comparing addresses is much quicker than asking the set before every instruction.
        int count = Breakpoints.Count, bp1 = -1, bp2 = -1;
        bool skipping = FastForward && !Debug.SwimActive;
        int lastPc = Cpu.PC, head = -1, low = 0, high = 0;
        long headCycles = 0;
        (byte, ushort, ushort, ushort, byte) headRegisters = default;
        if (count is 1 or 2)
        {
            using var e = Breakpoints.GetEnumerator();
            e.MoveNext();
            bp1 = e.Current;
            bp2 = e.MoveNext() ? e.Current : bp1;
        }
        while (remaining > 0)
        {
            if (!first && count > 0 && Cpu.State == CpuState.Running)
            {
                int at = Cpu.PC;
                bool hit = count > 2 ? Breakpoints.Contains(at) : at == bp1 || at == bp2;
                if (hit && (BreakpointFilter?.Invoke(at) ?? true)) return StopReason.Breakpoint;
            }
            first = false;
            long before = HsiTicks;
            Step();
            remaining -= HsiTicks >= before ? HsiTicks - before : HsiTicks;
            if (Cpu.Fault != null) return StopReason.Fault;
            if (Cpu.BreakHit)
            {
                Cpu.BreakHit = false;
                return StopReason.Break;
            }
            if (!skipping) continue;

            // A loop that comes back to where it began with the registers as they were, having
            // written no RAM and touched no peripheral, will go round the same way until a
            // peripheral's time brings an event: its passes up to then are counted, not run.
            int pc = Cpu.PC;
            if (pc < low) low = pc;
            if (pc > high) high = pc;
            if (pc < lastPc)
            {
                var registers = (Cpu.A, Cpu.X, Cpu.Y, Cpu.SP, Cpu.CC);
                if (pc == head && !touched && !written && registers == headRegisters && Cpu.State == CpuState.Running
                    && !BreakpointIn(low, high, count, bp1, bp2) && Itc.Next(0) < 0)
                    remaining -= SkipPasses(Cpu.Cycles - headCycles, remaining);
                head = pc;
                headRegisters = registers;
                headCycles = Cpu.Cycles;
                touched = written = false;
                low = high = pc;
            }
            lastPc = pc;
        }
        return StopReason.TimeUp;
    }

    /// <summary>
    /// Whether Run may count the passes of a loop that cannot change anything instead of running
    /// them (the kernel's idle loop, waiting for its next tick). The result is the same to the
    /// cycle; tests turn it off to compare.
    /// </summary>
    public bool FastForward { get; set; } = true;

    private bool touched;   // a peripheral, EEPROM or option byte was read or written
    private bool written;   // RAM was written

    private bool BreakpointIn(int low, int high, int count, int bp1, int bp2)
    {
        if (count == 0) return false;
        if (count <= 2) return bp1 >= low && bp1 <= high || bp2 >= low && bp2 <= high;
        foreach (int b in Breakpoints) if (b >= low && b <= high) return true;
        return false;
    }

    /// <summary>
    /// Counts whole passes of a loop of passCycles CPU cycles, as many as end before any
    /// peripheral's next event (one pass to spare) and within the time left; returns the HSI
    /// ticks they took.
    /// </summary>
    private long SkipPasses(long passCycles, long remaining)
    {
        if (passCycles <= 0) return 0;
        long passMaster = passCycles * Clock.CpuDivider;
        long passHsi = passMaster << Clock.MasterShift;
        long until = int.MaxValue;
        if (Clock.Tim4Clocked) until = Math.Min(until, Tim4.CyclesUntilEvent);
        if (Clock.AdcClocked) until = Math.Min(until, Adc.CyclesUntilEvent);
        if (Clock.Uart1Clocked) until = Math.Min(until, Uart1.CyclesUntilEvent);
        if (Clock.I2cClocked) until = Math.Min(until, I2c.CyclesUntilEvent);
        long passes = Math.Min((until - 1) / passMaster - 1, remaining / passHsi - 1);
        if (passes < 1) return 0;
        Cpu.AddCycles(passes * passCycles);
        int master = (int)(passes * passMaster);
        if (Clock.Tim4Clocked) Tim4.Tick(master);
        if (Clock.AdcClocked) Adc.Tick(master);
        if (Clock.Uart1Clocked) Uart1.Tick(master);
        if (Clock.I2cClocked) I2c.Tick(master);
        long hsi = (long)master << Clock.MasterShift;
        HsiTicks += hsi;
        return hsi;
    }

    // ---- The bus ----

    public byte Read(int address)
    {
        if (address < ram.Length) return ram[address];
        if (address >= FlashStart && address < FlashStart + flash.Length) return flash[address - FlashStart];
        Itc.Invalidate();   // a register read can clear a flag
        touched = true;
        if (address >= EepromStart && address < EepromStart + eeprom.Length) return eeprom[address - EepromStart];
        if (address >= OptionStart && address < OptionStart + OptionSize) return options[address - OptionStart];
        if (address >= RegisterStart && address <= RegisterEnd)
        {
            var p = registerMap[address - RegisterStart];
            if (p != null) return p.Read(address - p.BaseAddress);
            NoteUnmodelled(address);
            return plainRegisters[address - RegisterStart];
        }
        if (address >= InterruptController.SprBase && address < InterruptController.SprBase + 8)
            return Itc.Read(address - InterruptController.SprBase);
        if (address == CfgGcr) return cfgGcr;
        if (address >= DebugModule.Base && address < DebugModule.Base + DebugModule.Size) return Debug.Read(address - DebugModule.Base);
        if (address >= CpuRegisterStart && address <= CpuRegisterStart + 0x0A) return CpuRegister(address - CpuRegisterStart);
        return 0;
    }

    public void Write(int address, byte value)
    {
        if (address < ram.Length)
        {
            ram[address] = value;
            written = true;
            return;
        }
        Itc.Invalidate();   // a register or flash controller write can change an interrupt request
        touched = true;
        if (address >= FlashStart && address < FlashStart + flash.Length)
        {
            WriteFlash(address - FlashStart, value);
            return;
        }
        if (address >= EepromStart && address < EepromStart + eeprom.Length)
        {
            WriteEeprom(address - EepromStart, value);
            return;
        }
        if (address >= OptionStart && address < OptionStart + OptionSize)
        {
            if (FlashControl.TryWrite(program: false)) options[address - OptionStart] = value;
            return;
        }
        if (address == WwdgCr && (value & 0xC0) == 0x80)
        {
            // WDGA set with T6 clear: the window watchdog resets the chip at once (RM0016 17.5).
            softwareReset = true;
            return;
        }
        if (address >= RegisterStart && address <= RegisterEnd)
        {
            var p = registerMap[address - RegisterStart];
            if (p != null)
            {
                if (!Clocked(p)) return;               // a peripheral with its clock gated off takes no writes
                p.Write(address - p.BaseAddress, value);
                return;
            }
            NoteUnmodelled(address);
            plainRegisters[address - RegisterStart] = value;
            return;
        }
        if (address >= InterruptController.SprBase && address < InterruptController.SprBase + 8)
        {
            Itc.Write(address - InterruptController.SprBase, value);
            return;
        }
        if (address >= DebugModule.Base && address < DebugModule.Base + DebugModule.Size)
        {
            Debug.Write(address - DebugModule.Base, value);
            return;
        }
        if (address >= CpuRegisterStart && address <= CpuRegisterStart + 0x0A)
        {
            if (Debug.Stalled) SetCpuRegister(address - CpuRegisterStart, value); // committed only while stalled (UM0470 3.7)
            return;
        }
        if (address == CfgGcr) cfgGcr = (byte)(value & 3);
    }

    private bool Clocked(Peripheral p) =>
        p == I2c ? Clock.I2cClocked : p == Uart1 ? Clock.Uart1Clocked : p == Tim4 ? Clock.Tim4Clocked : p == Adc ? Clock.AdcClocked : true;

    /// <summary>
    /// A write into program flash: refused while locked or inside the UBC; in block mode
    /// the 64 bytes of a block are collected and count as one cycle, and the code doing
    /// it must run from RAM, as RM0016 requires.
    /// </summary>
    private void WriteFlash(int offset, byte value)
    {
        if (offset < ProtectedBlocks * 64)
        {
            FlashControl.Refuse();
            return;
        }
        if (FlashControl.BlockMode)
        {
            if (!FlashControl.ProgramUnlocked)
            {
                FlashControl.Refuse();
                return;
            }
            if (!debugAccess && Cpu.PC >= FlashStart)
            {
                Cpu.Fault = "Block programming of flash must run from RAM";
                return;
            }
            int start = offset & ~63;
            if (start != blockStart)
            {
                blockStart = start;
                blockBytes = 0;
            }
            flash[offset] = value;
            FlashWrites[offset]++;
            if (++blockBytes == 64)
            {
                FlashBlockCycles[start / 64]++;
                blockStart = -1;
                FlashControl.BlockDone();
            }
            return;
        }
        if (FlashControl.TryWrite(program: true))
        {
            flash[offset] = value;
            FlashWrites[offset]++;
            FlashBlockCycles[offset / 64]++;
        }
    }

    /// <summary>A write into data EEPROM: byte by byte, or 64-byte blocks in block mode.</summary>
    private void WriteEeprom(int offset, byte value)
    {
        if (!FlashControl.DataUnlocked)
        {
            FlashControl.Refuse();
            return;
        }
        if (FlashControl.BlockMode)
        {
            int start = offset & ~63;
            if (start != eepromBlockStart)
            {
                eepromBlockStart = start;
                eepromBlockBytes = 0;
            }
            eeprom[offset] = value;
            EepromWrites[offset]++;
            if (++eepromBlockBytes == 64)
            {
                eepromBlockStart = -1;
                FlashControl.BlockDone();
            }
            return;
        }
        FlashControl.TryWrite(program: false);
        eeprom[offset] = value;
        EepromWrites[offset]++;
    }

    private int eepromBlockStart = -1;
    private int eepromBlockBytes;

    private void NoteUnmodelled(int address)
    {
        string name = address switch
        {
            >= 0x50B3 and <= 0x50B3 => "RST",
            >= 0x50D1 and <= 0x50D2 => "WWDG",
            >= 0x50E0 and <= 0x50E2 => "IWDG",
            >= 0x50F0 and <= 0x50F2 => "AWU",
            0x50F3 => "BEEP",
            >= 0x5200 and <= 0x5207 => "SPI",
            >= 0x5250 and <= 0x527F => "TIM1",
            >= 0x5300 and <= 0x532F => "TIM2",
            >= 0x53E0 and <= 0x540F => "ADC1 (buffered or watchdog modes)",
            _ => $"register ${address:X4}",
        };
        UnmodelledPeripherals.Add(name);
    }

    /// <summary>The CPU registers as SWIM sees them at $7F00-$7F0A (UM0470 table 2).</summary>
    private byte CpuRegister(int offset) => offset switch
    {
        0 => Cpu.A,
        1 => (byte)(Cpu.PC >> 16),
        2 => (byte)(Cpu.PC >> 8),
        3 => (byte)Cpu.PC,
        4 => (byte)(Cpu.X >> 8),
        5 => (byte)Cpu.X,
        6 => (byte)(Cpu.Y >> 8),
        7 => (byte)Cpu.Y,
        8 => (byte)(Cpu.SP >> 8),
        9 => (byte)Cpu.SP,
        _ => Cpu.CC,
    };

    private void SetCpuRegister(int offset, byte value)
    {
        switch (offset)
        {
            case 0: Cpu.A = value; break;
            case 1: Cpu.PC = (Cpu.PC & 0x00FFFF) | (value << 16); break;
            case 2: Cpu.PC = (Cpu.PC & 0xFF00FF) | (value << 8); break;
            case 3: Cpu.PC = (Cpu.PC & 0xFFFF00) | value; break;
            case 4: Cpu.X = (ushort)((Cpu.X & 0x00FF) | (value << 8)); break;
            case 5: Cpu.X = (ushort)((Cpu.X & 0xFF00) | value); break;
            case 6: Cpu.Y = (ushort)((Cpu.Y & 0x00FF) | (value << 8)); break;
            case 7: Cpu.Y = (ushort)((Cpu.Y & 0xFF00) | value); break;
            case 8: Cpu.SP = (ushort)((Cpu.SP & 0x00FF) | (value << 8)); break;
            case 9: Cpu.SP = (ushort)((Cpu.SP & 0xFF00) | value); break;
            default: Cpu.CC = value; break;
        }
    }
}
