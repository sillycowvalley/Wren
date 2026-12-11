using Wren.Script;

namespace Wren.Link;

/// <summary>What the debug module checks found: null where a check could not run.</summary>
public sealed record DebugModuleFindings(
    bool? ReadBreakpointOnFlash,
    bool? LiveReadsWhileIdle,
    bool? StallStopsTheCpu,
    bool? Tim4Freezes);

/// <summary>
/// Bench checks of the STM8's debug module (UM0470 chapter 4) on a real Thing running Wren's
/// kernel, for an on-chip BASIC debugger. They answer three questions the manual leaves open:
/// does a data-read breakpoint fire on the VM reading its bytecode from flash; can SWIM read
/// RAM while the kernel idles in WFI (SWIM_CSR's NO_ACCESS is documented as set in WFI); and
/// does DM_ENFCTR freeze TIM4 (the 1 ms tick) while the CPU is stalled. They write only debug
/// module registers and SWIM_CSR, never flash or EEPROM, and leave the CPU stalled.
/// </summary>
public sealed class DebugModuleChecks
{
    public const int CpuPc = 0x7F01, CpuX = 0x7F04;
    public const int DmBk1 = 0x7F90, DmBk2 = 0x7F93, DmCr1 = 0x7F96, DmCsr1 = 0x7F98, DmCsr2 = 0x7F99, DmEnfctr = 0x7F9A;
    public const int Tim4Cntr = 0x5346;

    /// <summary>DM_CR1: BC = 001 (data on BK1 &lt;= @ &lt;= BK2), BIR (break on read). UM0470 table 4.</summary>
    public const byte BreakOnReadInRange = 0x0C;

    public const byte Stall = 0x08;
    public const byte Bk1Flag = 0x02;
    public const byte NoAccessBit = 0x40;

    /// <summary>SWIM_CSR: SAFE_MASK and SWIM_DM, with PRI clear, so SWIM reads do not stall the CPU (HS added at high speed).</summary>
    public const byte CsrNonIntrusive = 0xA0;

    /// <summary>DM_ENFCTR with ENFCT0 (TIM4) and ENFCT7 (I2C) cleared: both frozen while stalled. UM0470 table 6.</summary>
    public const byte FreezeTim4AndI2c = 0x7E;

    private readonly SwimTarget target;
    private readonly Kernel kernel;
    private readonly Action<string> log;

    public DebugModuleChecks(SwimTarget target, Kernel kernel, Action<string> log)
    {
        this.target = target;
        this.kernel = kernel;
        this.log = log;
    }

    /// <summary>
    /// Runs the checks on a Thing just connected (its CPU stalled at reset) under Wren's kernel.
    /// With hasProgram false the breakpoint check is skipped: the kernel reads the store only
    /// when there is a program to load.
    /// </summary>
    public async Task<DebugModuleFindings> RunAsync(bool hasProgram)
    {
        bool? breakpoint = null, live = null, stall = null, freeze = null;
        log($"After Connect: DM_CSR1 = ${await target.ReadByteAsync(DmCsr1):X2}, DM_CSR2 = ${await target.ReadByteAsync(DmCsr2):X2} (UM0470 4.3.1: the CPU waits at the reset vector).");

        if (hasProgram) breakpoint = await AttemptAsync("1. A data-read breakpoint on the program store", CheckReadBreakpointAsync);
        else log("1. Skipped: the Thing holds no program, so the kernel never reads the program store.");

        live = await AttemptAsync("2. Reading RAM while the kernel runs and idles in WFI", CheckLiveReadsAsync);
        stall = await AttemptAsync("3. Stopping the CPU with STALL", CheckStallAsync);
        freeze = await AttemptAsync("4. Freezing TIM4 while stalled (DM_ENFCTR)", CheckFreezeAsync);

        await target.WriteByteAsync(DmEnfctr, 0xFF);
        await target.WriteByteAsync(DmCr1, 0x00);
        log("Done. The CPU is left stalled, the debug module's settings back as they were. Disconnect (or close this window) and the Thing runs.");
        return new DebugModuleFindings(breakpoint, live, stall, freeze);
    }

    private async Task<bool?> AttemptAsync(string title, Func<Task<bool>> check)
    {
        log($"--- {title}");
        try
        {
            bool passed = await check();
            log(passed ? "    Result: YES." : "    Result: NO.");
            return passed;
        }
        catch (LinkException ex)
        {
            log($"    The programmer failed: {ex.Message}");
            log("    Result: unknown. Disconnect, Connect and run the checks again; if it repeats, paste the log back.");
            return null;
        }
    }

    /// <summary>
    /// Resets the chip into the debugger, sets BK1-BK2 over the program store, break on read,
    /// and lets the kernel start: loading the program reads the store, which should stall the
    /// CPU in read_program.
    /// </summary>
    private async Task<bool> CheckReadBreakpointAsync()
    {
        // A reset with SWIM kept (SWIM_CSR.RST clear): the debug module's registers return to
        // their reset values and the CPU waits at the reset vector (UM0470 4.3.1), before the
        // kernel has read anything.
        await target.WriteSwimCsrAsync(CsrNonIntrusive);
        await target.Link.GenerateResetAsync();
        await target.Link.Delay(20);
        log($"    After a reset: DM_CSR1 = ${await target.ReadByteAsync(DmCsr1):X2}, DM_CSR2 = ${await target.ReadByteAsync(DmCsr2):X2}.");
        int store = KernelInfo.Parse(await target.ReadAsync(KernelInfo.Address, KernelInfo.Size))?.StoreAddress ?? StoreLayout.Version3.StoreAddress;
        int end = ProgramStore.FlashEnd - 1;
        await WriteAddressAsync(DmBk1, store);
        await WriteAddressAsync(DmBk2, end);
        await target.WriteByteAsync(DmCr1, BreakOnReadInRange);
        log($"    Breakpoint: data read in ${store:X4}-${end:X4}. Letting the kernel start.");
        await target.WriteByteAsync(DmCsr2, 0x00);
        await target.Link.Delay(300);
        byte csr2 = await target.ReadByteAsync(DmCsr2);
        byte csr1 = await target.ReadByteAsync(DmCsr1);
        await target.WriteByteAsync(DmCr1, 0x00);
        log($"    DM_CSR2 = ${csr2:X2} (STALL {((csr2 & Stall) != 0 ? "set" : "clear")}), DM_CSR1 = ${csr1:X2} (BK1F {((csr1 & Bk1Flag) != 0 ? "set" : "clear")}).");
        if ((csr2 & Stall) == 0)
        {
            log("    The CPU ran on: the breakpoint did not fire. Stopping it for the next checks.");
            await target.WriteByteAsync(DmCsr2, Stall);
            return false;
        }
        byte[] pc = await target.ReadAsync(CpuPc, 3);
        byte[] x = await target.ReadAsync(CpuX, 2);
        int pcValue = (pc[0] << 16) | (pc[1] << 8) | pc[2];
        int xValue = (x[0] << 8) | x[1];
        int readProgram = kernel.Symbol("read_program");
        bool inReadProgram = pcValue >= readProgram && pcValue < readProgram + 48;
        bool xInStore = xValue >= store && xValue <= end;
        log($"    Stopped at PC ${pcValue:X6} (read_program is ${readProgram:X4}), X = ${xValue:X4}.");
        log(inReadProgram && xInStore
            ? "    That is the kernel reading a program byte from flash: a BASIC line breakpoint can be a data-read breakpoint."
            : "    It stopped, but not where expected: paste the log back.");
        return inReadProgram && xInStore;
    }

    /// <summary>Lets the kernel run, then reads its millisecond count and SWIM_CSR over SWIM five times.</summary>
    private async Task<bool> CheckLiveReadsAsync()
    {
        await target.WriteByteAsync(DmCr1, 0x00);
        await target.WriteSwimCsrAsync(CsrNonIntrusive);
        await target.WriteByteAsync(DmCsr2, 0x00);
        log("    The CPU runs. Waiting half a second for the kernel to settle into its idle WFI.");
        await target.Link.Delay(500);
        int millis = kernel.Symbol("millis");
        var counts = new List<int>();
        int noAccess = 0;
        for (int i = 0; i < 5; i++)
        {
            byte csr = await target.ReadByteAsync(SwimTarget.SwimCsr);
            if ((csr & NoAccessBit) != 0) noAccess++;
            byte[] m = await target.ReadAsync(millis, 2);
            counts.Add((m[0] << 8) | m[1]);
            log($"    SWIM_CSR = ${csr:X2} (NO_ACCESS {((csr & NoAccessBit) != 0 ? "set" : "clear")}), millis = {counts[^1]}");
            await target.Link.Delay(100);
        }
        bool advancing = counts.Zip(counts.Skip(1), (a, b) => (ushort)(b - a)).All(d => d is >= 50 and <= 400);
        log(advancing
            ? $"    The kernel's clock advanced between reads ({noAccess} of 5 showed NO_ACCESS): live reads work while it idles."
            : "    The reads did not show the clock advancing about 100 ms each time: live reads are not reliable in WFI.");
        return advancing;
    }

    /// <summary>Sets STALL and checks the kernel's millisecond count stops.</summary>
    private async Task<bool> CheckStallAsync()
    {
        await target.WriteByteAsync(DmCsr2, Stall);
        int millis = kernel.Symbol("millis");
        byte[] a = await target.ReadAsync(millis, 2);
        await target.Link.Delay(200);
        byte[] b = await target.ReadAsync(millis, 2);
        int first = (a[0] << 8) | a[1], second = (b[0] << 8) | b[1];
        log($"    millis = {first}, 200 ms later {second}.");
        return first == second;
    }

    /// <summary>With the CPU stalled, reads TIM4's counter with DM_ENFCTR at its reset value, then with TIM4 frozen.</summary>
    private async Task<bool> CheckFreezeAsync()
    {
        await target.WriteByteAsync(DmEnfctr, 0xFF);
        var running = await ReadCounterAsync();
        log($"    TIM4_CNTR, everything running: {string.Join(" ", running)}");
        await target.WriteByteAsync(DmEnfctr, FreezeTim4AndI2c);
        var frozen = await ReadCounterAsync();
        log($"    TIM4_CNTR, TIM4 and I2C frozen: {string.Join(" ", frozen)}");
        bool runs = running.Distinct().Count() > 1, holds = frozen.Distinct().Count() == 1;
        if (!runs) log("    The counter held still even unfrozen: TIM4 may be stopped some other way, so this proves little.");
        return runs && holds;
    }

    private async Task<List<int>> ReadCounterAsync()
    {
        var values = new List<int>();
        for (int i = 0; i < 5; i++)
        {
            values.Add(await target.ReadByteAsync(Tim4Cntr));
            await target.Link.Delay(7);
        }
        return values;
    }

    private async Task WriteAddressAsync(int register, int address)
    {
        await target.WriteByteAsync(register, (byte)(address >> 16));
        await target.WriteByteAsync(register + 1, (byte)(address >> 8));
        await target.WriteByteAsync(register + 2, (byte)address);
    }
}
