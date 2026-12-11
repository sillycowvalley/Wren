using Wren.Asm;
using Wren.Emu;
using Wren.Script;
using Xunit;

namespace Wren.Link.Tests;

public class LinkTests
{
    private static readonly Lazy<Kernel> SharedKernel = new(() =>
        Kernel.Assemble(Path.Combine(AppContext.BaseDirectory, "firmware")));

    private static Kernel Kernel => SharedKernel.Value;

    /// <summary>A blank Thing behind a fake ST-LINK, connected over SWIM.</summary>
    private static async Task<(OledThing Thing, FakeStLink Fake, ThingLink Link)> Connect(int busyPolls = 0)
    {
        var thing = new OledThing();
        var fake = new FakeStLink(thing.Mcu) { BusyPolls = busyPolls };
        var link = await ThingLink.ConnectAsync(fake);
        link.Link.Delay = _ => Task.CompletedTask;
        await link.Target.ConnectAsync();
        return (thing, fake, link);
    }

    private static async Task RunThing(OledThing thing, ThingLink link, double seconds = 0.1)
    {
        await link.Programmer.RunAsync();
        thing.Mcu.Run(seconds);
        Assert.Null(thing.Mcu.Cpu.Fault);
    }

    [Fact]
    public async Task ConnectsOverSwimAtHighSpeed()
    {
        var (_, fake, link) = await Connect(busyPolls: 2);
        Assert.Equal(2, link.Version!.StLink);
        Assert.Equal(StLink.ModeSwim, fake.Mode);
        Assert.True(fake.Connected);
        Assert.True(fake.HighSpeed);
    }

    [Fact]
    public async Task ReadsAndWritesRam()
    {
        var (thing, _, link) = await Connect();
        await link.Target.WriteByteAsync(0x0123, 0x5A);
        Assert.Equal(0x5A, thing.Mcu.Read(0x0123));
        Assert.Equal(0x5A, await link.Target.ReadByteAsync(0x0123));
    }

    [Fact]
    public async Task InstallsTheKernelAndLocksIt()
    {
        var (thing, _, link) = await Connect();
        int written = await link.Programmer.InstallKernelAsync(Kernel.Image);
        Assert.True(written > 60);
        await link.Target.ConnectAsync(); // the chip loads its option bytes at reset: the lock counts from here
        int kernelBlocks = (StoreLayout.Version3.StoreAddress - 0x8000) / 64;   // 90: the kernel, its info block and the fonts
        Assert.Equal(kernelBlocks, thing.Mcu.ProtectedBlocks);

        var status = await link.Programmer.ReadStatusAsync(Kernel.Image);
        Assert.True(status.HasKernel);
        Assert.False(status.ReadOutProtected);
        Assert.Equal(0, status.ProgramLength);

        await RunThing(thing, link);
        Assert.True(thing.Oled.Lit);                       // the kernel runs: "No program"
    }

    [Fact]
    public async Task InstallingTheSameKernelAgainWritesNothing()
    {
        var (thing, _, link) = await Connect();
        await link.Programmer.InstallKernelAsync(Kernel.Image);
        var cycles = thing.Mcu.FlashBlockCycles.ToArray();
        Assert.Equal(0, await link.Programmer.InstallKernelAsync(Kernel.Image));
        Assert.Equal(cycles, thing.Mcu.FlashBlockCycles);
    }

    [Fact]
    public async Task UploadsAProgramThatRuns()
    {
        var (thing, _, link) = await Connect();
        await link.Programmer.InstallKernelAsync(Kernel.Image);
        var program = Compiler.Compile("DIM a\nON START\n a = 1234\nEND ON\n");
        Assert.True(program.Success);
        await link.Programmer.UploadProgramAsync(program.Image);

        var status = await link.Programmer.ReadStatusAsync();
        Assert.Equal(program.Image.Length, status.ProgramLength);
        Assert.Equal(1, status.Uploads);
        Assert.Equal(1, status.WriteCounts.Sum());

        await RunThing(thing, link);
        int vars = Kernel.Symbol("VARS");
        Assert.Equal(1234, (thing.Mcu.Read(vars) << 8) | thing.Mcu.Read(vars + 1));
    }

    [Fact]
    public async Task UploadsSpreadTheWear()
    {
        var (_, _, link) = await Connect();
        await link.Programmer.InstallKernelAsync(Kernel.Image);
        // A different program each time: one already in the store would cost no write.
        for (int i = 0; i < 10; i++)
            await link.Programmer.UploadProgramAsync(Compiler.Compile($"DIM a\nON START\n a = {100 + i}\nEND ON\n").Image);
        var counts = (await link.Programmer.ReadStatusAsync()).WriteCounts;
        Assert.Equal(10, counts.Sum());
        Assert.Equal(1, counts.Max());
    }

    [Fact]
    public async Task TheSameProgramAgainCostsNoWrite()
    {
        var (_, _, link) = await Connect();
        await link.Programmer.InstallKernelAsync(Kernel.Image);
        var a = Compiler.Compile("DIM a\nON START\n a = 1\nEND ON\n").Image;
        var b = Compiler.Compile("DIM a\nON START\n a = 2\nEND ON\n").Image;
        await link.Programmer.UploadProgramAsync(a);
        await link.Programmer.UploadProgramAsync(b);
        var lines = new List<string>();
        link.Programmer.Progress += lines.Add;
        await link.Programmer.UploadProgramAsync(a);                          // a's block is still in the store
        Assert.Equal(2, (await link.Programmer.ReadStatusAsync()).WriteCounts.Sum());
        Assert.Contains(lines, l => l.Contains("0 blocks written, 1 already in the store"));
    }

    [Fact]
    public async Task TheLockedKernelCannotBeWrittenByAccident()
    {
        var (_, _, link) = await Connect();
        await link.Programmer.InstallKernelAsync(Kernel.Image);
        await link.Target.ConnectAsync(); // reset: the lock takes effect
        var ex = await Assert.ThrowsAsync<LinkException>(() => link.Target.WriteBlocksAsync(0x8100, new byte[64], TargetMemory.Flash));
        Assert.Contains("write-protected", ex.Message);
    }

    [Fact]
    public async Task AnotherBuildOfTheKernelIsStillWrensWithItsProgram()
    {
        var (_, _, link) = await Connect();
        await link.Programmer.InstallKernelAsync(Kernel.Image);
        var program = Compiler.Compile("DIM a\nON START\n a = 1\nEND ON\n");
        await link.Programmer.UploadProgramAsync(program.Image);

        var newer = new Wren.Asm.MemoryImage();
        foreach (var (address, value) in Kernel.Image.Bytes) newer[address] = value;
        newer[0x8900] = (byte)(Kernel.Image[0x8900] ^ 0xFF);
        var status = await link.Programmer.ReadStatusAsync(newer);
        Assert.Equal(FlashContents.WrenKernelOtherBuild, status.Flash);
        Assert.Equal(1, status.KernelBlocksDiffering);
        Assert.True(status.HasKernel);
        Assert.Equal(program.Image.Length, status.ProgramLength);
    }

    [Fact]
    public async Task AChangedKernelInstallsOverALockedOne()
    {
        // As on a real Thing: the lock is lifted, the chip reset so it counts, then only the
        // changed block is written.
        var (thing, _, link) = await Connect();
        await link.Programmer.InstallKernelAsync(Kernel.Image);
        await link.Target.ConnectAsync();
        Assert.True(thing.Mcu.ProtectedBlocks > 0);

        var changed = new Wren.Asm.MemoryImage();
        foreach (var (address, value) in Kernel.Image.Bytes) changed[address] = value;
        changed[0x8100] = (byte)(Kernel.Image[0x8100] ^ 0xFF);
        Assert.Equal(1, await link.Programmer.InstallKernelAsync(changed));
        Assert.Equal((byte)(Kernel.Image[0x8100] ^ 0xFF), thing.Mcu.Read(0x8100));
    }

    [Fact]
    public async Task ReportsATargetThatDoesNotAnswer()
    {
        var thing = new OledThing();
        var fake = new FakeStLink(thing.Mcu) { StatusError = StLink.StatusNoResponse };
        var link = await ThingLink.ConnectAsync(fake);
        link.Link.Delay = _ => Task.CompletedTask;
        var ex = await Assert.ThrowsAsync<LinkException>(() => link.Target.ConnectAsync());
        Assert.Contains("did not answer", ex.Message);
    }

    [Fact]
    public async Task ClearingHsAtHighSpeedLeavesTheTargetSilentAsARealOneDoes()
    {
        var (_, fake, link) = await Connect();
        Assert.True(fake.HighSpeed);
        await link.Target.WriteByteAsync(SwimTarget.SwimCsr, 0xA0);   // HS cleared: the chip drops to low speed
        var ex = await Assert.ThrowsAsync<LinkException>(() => link.Target.ReadByteAsync(0x0000));
        Assert.Contains("did not answer", ex.Message);
    }

    [Fact]
    public async Task WriteSwimCsrKeepsHsAtHighSpeed()
    {
        var (thing, fake, link) = await Connect();
        await link.Target.WriteSwimCsrAsync(0xA0);
        Assert.Equal(0xB0, await link.Target.ReadByteAsync(SwimTarget.SwimCsr) & 0xF0);
        await link.Target.WriteByteAsync(0x0123, 0x5A);
        Assert.Equal(0x5A, thing.Mcu.Read(0x0123));
        Assert.True(fake.HighSpeed);
    }

    [Fact]
    public async Task CommandPacketsAreSixteenBytesAndLongWritesFollowThem()
    {
        var (thing, _, link) = await Connect();
        var data = Enumerable.Range(0, 64).Select(i => (byte)(i + 1)).ToArray();
        await link.Link.WriteMemoryAsync(0x0200, data);              // 8 bytes in the packet, 56 after it
        Assert.Equal(data, Enumerable.Range(0x200, 64).Select(a => thing.Mcu.Read(a)));
    }

    [Fact]
    public async Task OtherFirmwareIsRecognisedAndBackedUpWithoutWriting()
    {
        var thing = new OledThing();
        var other = Enumerable.Range(0, 0x2000).Select(i => new KeyValuePair<int, byte>(0x8000 + i, (byte)(i * 13))).ToList();
        other[0] = new(0x8000, 0x82);
        thing.Mcu.Load(other);
        thing.Mcu.Load(new[] { new KeyValuePair<int, byte>(0x4000, 0x01), new(0x4001, 0x07) }); // looks like a FAT
        var fake = new FakeStLink(thing.Mcu);
        var link = await ThingLink.ConnectAsync(fake);
        link.Link.Delay = _ => Task.CompletedTask;
        await link.Target.ConnectAsync();
        byte[] flashBefore = Enumerable.Range(0x8000, 0x2000).Select(a => thing.Mcu.Read(a)).ToArray();

        var status = await link.Programmer.ReadStatusAsync(Kernel.Image);
        Assert.Equal(FlashContents.OtherFirmware, status.Flash);
        Assert.Equal(0, status.ProgramLength);
        Assert.Equal(0, status.WriteCounts.Sum());

        var image = await link.Programmer.ReadEverythingAsync();
        Assert.Equal(0x2000 + 128 + 11, image.Count);
        Assert.Equal(flashBefore, Enumerable.Range(0x8000, 0x2000).Select(a => image[a]));
        Assert.Equal(0x07, image[0x4001]);
        Assert.Equal(flashBefore, Enumerable.Range(0x8000, 0x2000).Select(a => thing.Mcu.Read(a)));
        Assert.Equal(image.Bytes, MemoryImage.Parse(image.ToSRecords()).Bytes);
    }

    [Fact]
    public async Task AnEmptyChipIsReportedAsEmpty()
    {
        var (_, _, link) = await Connect();
        Assert.Equal(FlashContents.Empty, (await link.Programmer.ReadStatusAsync(Kernel.Image)).Flash);
    }

    [Fact]
    public async Task AFreshlyPluggedStLinkLeavesDfuBeforeTheVoltageIsAskedFor()
    {
        var thing = new OledThing();
        var fake = new FakeStLink(thing.Mcu);
        Assert.Equal(StLink.ModeDfu, fake.Mode);
        var link = await ThingLink.ConnectAsync(fake);
        Assert.False(fake.Stalled);
        Assert.Contains("Target voltage: 3.30 V", link.About);
        link.Link.Delay = _ => Task.CompletedTask;
        await link.Target.ConnectAsync();
        Assert.True(fake.Connected);
    }

    [Fact]
    public async Task AnStLinkThatStallsTheVoltageIsClearedAndStillConnects()
    {
        var thing = new OledThing();
        var fake = new FakeStLink(thing.Mcu) { VoltageStalls = true };
        var link = await ThingLink.ConnectAsync(fake);
        Assert.Equal(1, fake.Resets);
        Assert.Contains(link.About, line => line.StartsWith("Target voltage: not measured"));
        link.Link.Delay = _ => Task.CompletedTask;
        await link.Target.ConnectAsync();
        Assert.True(fake.Connected);
    }

    [Fact]
    public async Task AFailedTransferNamesTheCommandItsBytesThePipeAndTheError()
    {
        var thing = new OledThing();
        var fake = new FakeStLink(thing.Mcu) { StallOn = StLink.GetCurrentMode };
        var ex = await Assert.ThrowsAsync<LinkException>(() => ThingLink.OpenUsbAsync(fake));
        Assert.Equal("ST-LINK command GET_CURRENT_MODE (F5 00) failed, reading 2 bytes from pipe 81: " +
            "A device attached to the system is not functioning. (Win32 error 31)", ex.Message);
        Assert.True(fake.Disposed); // closed again, so the next Connect can open it
    }

    [Fact]
    public async Task CommandsAreDescribedByNameAndBytes()
    {
        Assert.Equal("SWIM_READMEM (F4 0B 00 01 00 00 7F 80)",
            StLink.Describe(new byte[] { 0xF4, 0x0B, 0x00, 0x01, 0x00, 0x00, 0x7F, 0x80, 0, 0, 0, 0, 0, 0, 0, 0 }));
        Assert.Equal("GET_VERSION (F1 00)", StLink.Describe(new byte[16] { 0xF1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }));
    }
}
