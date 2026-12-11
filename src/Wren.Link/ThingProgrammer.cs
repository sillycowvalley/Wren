using Wren.Asm;
using Wren.Script;

namespace Wren.Link;

/// <summary>Which board a Thing is, and how Wren knows.</summary>
public sealed record BoardFinding(Board Board, string How);

/// <summary>
/// The program store's wear, read from a Thing's program table: a count for each store block
/// (the first at StoreAddress), and the kernel installs counted when the layout keeps them (else -1).
/// Program holds the current program's bytes as read back, for showing what each block holds.
/// </summary>
public sealed record StoreWear(IReadOnlyList<int> WriteCounts, IReadOnlyList<int> ProgramBlocks, int Uploads, int ProgramLength,
    int StoreAddress = 0x9680, int Installs = -1, IReadOnlyList<byte>? Program = null, Board Board = Board.OledThing);

/// <summary>What the flash holds: nothing, Wren's kernel as this build makes it, or other firmware.</summary>
/// <summary>
/// What the flash holds: nothing; Wren's kernel as this build makes it; Wren's kernel from
/// another build (most of its blocks match: a kernel update writes only the rest); or other
/// firmware.
/// </summary>
public enum FlashContents { Empty, WrenKernel, WrenKernelOtherBuild, WrenKernelOlder, OtherFirmware }

/// <summary>
/// What a Thing (or the development board) holds, as read over SWIM. The program and the
/// wear counts come from Wren's FAT, so they are only meaningful under Wren's kernel.
/// </summary>
public sealed record ThingStatus(
    bool ReadOutProtected,
    int ProtectedBlocks,
    FlashContents Flash,
    int KernelBlocksDiffering,
    int ProgramLength,
    int Uploads,
    IReadOnlyList<int> WriteCounts,
    KernelInfo? Info = null)
{
    /// <summary>Wren's kernel, any build: the program table is Wren's.</summary>
    public bool HasKernel => Flash is FlashContents.WrenKernel or FlashContents.WrenKernelOtherBuild or FlashContents.WrenKernelOlder;
}

/// <summary>
/// Wren's jobs on a real Thing: install the kernel, upload a program through the FAT, read
/// the wear history, run. Blocks that already hold the right bytes are never written, so
/// a Thing's ~100-write flash is only spent where something changed.
/// </summary>
public sealed class ThingProgrammer
{
    public const int OptionRop = 0x4800, OptionUbc = 0x4801, OptionNubc = 0x4802;
    public const int FlashStart = 0x8000;
    public const byte RopOn = 0xAA;
    public const int FlashEnd = 0xA000, EepromStart = 0x4000, EepromSize = 128, OptionSize = 11;

    private readonly SwimTarget target;

    public ThingProgrammer(SwimTarget target) => this.target = target;

    /// <summary>Messages for the user as the work goes.</summary>
    public event Action<string>? Progress;

    private void Say(string message) => Progress?.Invoke(message);

    /// <summary>
    /// The program store's wear, as the Thing's own program table records it: the writes to
    /// each store block, the blocks the current program occupies, the number of uploads, and
    /// the kernel installs where the layout counts them. Only meaningful under Wren's kernel.
    /// Reads only.
    /// </summary>
    public async Task<StoreWear> ReadWearAsync()
    {
        byte[] fat = await ReadFatAsync();
        var info = await ReadInfoAsync();
        var layout = StoreOf(info, fat);
        bool formatted = layout.IsFormatted(fat);
        var blocks = layout.ProgramBlocks(fat);
        int length = formatted && fat[1] != ProgramStore.FreeBlock ? (fat[2] << 8) | fat[3] : 0;
        var program = new List<byte>();
        foreach (int block in blocks)
        {
            if (program.Count >= length) break;
            program.AddRange(await target.ReadAsync(layout.StoreAddress + block * ProgramStore.BlockSize, ProgramStore.BlockSize));
        }
        return new StoreWear(
            layout.WriteCounts(fat),
            blocks,
            formatted ? (fat[6] << 8) | fat[7] : 0,
            length,
            layout.StoreAddress,
            formatted && layout.InstallsOffset >= 0 ? fat[layout.InstallsOffset] : -1,
            program.Take(length).ToArray(),
            info?.Board ?? (layout.StoreAddress == 0x9280 ? Board.LedThing : Board.OledThing));
    }

    /// <summary>
    /// The store layout of the kernel the Thing holds (its info block), else the one its FAT
    /// names, else the OLED board's.
    /// </summary>
    private static StoreLayout StoreOf(KernelInfo? info, byte[] fat) =>
        info?.Layout ?? StoreLayout.ForVersion(fat[0]) ?? StoreLayout.Version3;

    /// <summary>The whole store of a layout, as the Thing holds it.</summary>
    private async Task<byte[]> ReadStoreAsync(StoreLayout layout)
    {
        var store = new byte[layout.Blocks * ProgramStore.BlockSize];
        for (int offset = 0; offset < store.Length; offset += 1024)
        {
            int length = Math.Min(1024, store.Length - offset);
            (await target.ReadAsync(layout.StoreAddress + offset, length)).CopyTo(store, offset);
        }
        return store;
    }

    /// <summary>
    /// Reads the option bytes, the flash's reset vector and the FAT; with a kernel image,
    /// reads the kernel's area too, to tell Wren's kernel from other firmware. Writes nothing.
    /// </summary>
    public async Task<ThingStatus> ReadStatusAsync(MemoryImage? kernel = null)
    {
        byte rop = await target.ReadByteAsync(OptionRop);
        byte ubc = await target.ReadByteAsync(OptionUbc);
        byte[] vectors = await target.ReadAsync(FlashStart, WrenVectors.Length);
        var info = await ReadInfoAsync();
        int differing = 0;
        FlashContents flash;
        if (vectors[0] != 0x82) flash = FlashContents.Empty; // every STM8 program's reset vector holds INT ($82)
        else if (kernel == null) flash = FlashContents.WrenKernel; // nothing to compare against: assume Wren's
        else
        {
            // Compare with the kernel as Wren installed it here: its info block carries this Thing's EEPROM.
            var installed = info != null ? KernelInfo.ForEeprom(kernel, info.EepromSize) : kernel;
            var (blocks, differ) = await CompareBlocksAsync(installed);
            differing = differ;
            // Another build of Wren's kernel starts with Wren's vectors and has an info block
            // naming this kernel's board (a new layout can differ in many blocks), or shares
            // nearly all its blocks; an older layout (before the info block) still starts with
            // Wren's vectors; other firmware has none of these. (An info block alone proves
            // nothing: other firmware written over a kernel can leave it behind.)
            bool wrenVectors = vectors.AsSpan().SequenceEqual(WrenVectors);
            bool sameBoard = info != null && info.Board == KernelInfo.Of(kernel)?.Board;
            flash = differ == 0 ? FlashContents.WrenKernel
                : (wrenVectors && sameBoard) || differ * 4 <= blocks ? FlashContents.WrenKernelOtherBuild
                : info == null && wrenVectors ? FlashContents.WrenKernelOlder
                : FlashContents.OtherFirmware;
        }
        byte[] fat = await ReadFatAsync();
        var layout = StoreOf(info, fat);
        bool formatted = flash is not (FlashContents.Empty or FlashContents.OtherFirmware) && layout.IsFormatted(fat);
        return new ThingStatus(
            rop == RopOn,
            ubc,
            flash,
            differing,
            formatted && fat[1] != ProgramStore.FreeBlock ? (fat[2] << 8) | fat[3] : 0,
            formatted ? (fat[6] << 8) | fat[7] : 0,
            formatted ? layout.WriteCounts(fat) : new int[layout.Blocks],
            info);
    }

    /// <summary>The first 8 bytes of every Wren kernel: reset to start ($8081), TRAP to an IRET ($8080).</summary>
    private static readonly byte[] WrenVectors = { 0x82, 0x00, 0x80, 0x81, 0x82, 0x00, 0x80, 0x80 };

    /// <summary>The program table, an older version 1 table read as version 2 (its program in place).</summary>
    private async Task<byte[]> ReadFatAsync()
    {
        byte[] fat = await target.ReadAsync(ProgramStore.FatAddress, ProgramStore.FatSize);
        return ProgramStore.MigrateVersion1(fat) ?? fat;
    }

    /// <summary>The kernel's info block, or null when the flash holds no Wren kernel with one.</summary>
    public async Task<KernelInfo?> ReadInfoAsync() => KernelInfo.Parse(await target.ReadAsync(KernelInfo.Address, KernelInfo.Size));

    /// <summary>
    /// Digicool's factory images by their first 8 bytes (the reset and TRAP vectors): the three
    /// published when this was written (OLED Thing v1.0 and v1.1, LED Thing), and any fetched
    /// since (<see cref="DigicoolFirmware"/> adds them).
    /// </summary>
    private static readonly Dictionary<string, Board> DigicoolImages = new()
    {
        ["82008CC582009D57"] = Board.OledThing,
        ["82008CCB82009E7D"] = Board.OledThing,
        ["8200815082008524"] = Board.LedThing,
    };

    /// <summary>Remembers a Digicool image's first 8 bytes, so a Thing holding it is known as this board.</summary>
    public static void KnowDigicoolImage(ReadOnlySpan<byte> vectors, Board board)
    {
        if (vectors.Length < 8 || board == Board.Unknown) return;
        lock (DigicoolImages) DigicoolImages[Convert.ToHexString(vectors[..8])] = board;
    }

    private static Board DigicoolBoard(byte[] vectors)
    {
        lock (DigicoolImages) return DigicoolImages.TryGetValue(Convert.ToHexString(vectors), out var board) ? board : Board.Unknown;
    }

    /// <summary>
    /// Which board this is: from Digicool's factory firmware if it is there, else from a Wren
    /// kernel's info block, else by asking the I2C bus whether an OLED answers at $3C (the OLED
    /// Thing's display; on an LED Thing, PB4/PB5 are inputs b6 and b7). Writes no flash or EEPROM.
    /// </summary>
    public async Task<BoardFinding> DetectBoardAsync()
    {
        switch (DigicoolBoard(await target.ReadAsync(FlashStart, 8)))
        {
            case Board.OledThing: return new BoardFinding(Board.OledThing, "it holds Digicool's OLED Thing firmware");
            case Board.LedThing: return new BoardFinding(Board.LedThing, "it holds Digicool's LED Thing firmware");
        }
        var info = await ReadInfoAsync();
        if (info != null && info.Board != Board.Unknown) return new BoardFinding(info.Board, $"it holds Wren's {info}");
        return await OledAnswersAsync()
            ? new BoardFinding(Board.OledThing, "an OLED answered at I2C address $3C")
            : new BoardFinding(Board.Unknown, "no OLED answered at I2C address $3C: an LED Thing, or an OLED Thing whose display is not answering");
    }

    private const int I2cCr1 = 0x5210, I2cCr2 = 0x5211, I2cFreqr = 0x5212, I2cOarh = 0x5214, I2cDr = 0x5216,
        I2cSr1 = 0x5217, I2cSr2 = 0x5218, I2cSr3 = 0x5219, I2cCcrl = 0x521B, I2cCcrh = 0x521C, I2cTriser = 0x521D,
        PbIdr = 0x5006;

    /// <summary>
    /// Sends the OLED's address ($3C) on the I2C bus from the stalled chip and reports whether
    /// anything acknowledged. Only tried when SCL and SDA both read high: the OLED module pulls
    /// them up, so a low one means no OLED, and nothing is driven.
    /// </summary>
    public async Task<bool> OledAnswersAsync()
    {
        if ((await target.ReadByteAsync(PbIdr) & 0x30) != 0x30) return false;
        await target.WriteByteAsync(SwimTarget.ClkCkdivr, 0x00);          // 16 MHz
        await target.WriteByteAsync(I2cCr1, 0x00);
        await target.WriteByteAsync(I2cFreqr, 16);
        await target.WriteByteAsync(I2cCcrl, 80);                         // 100 kHz
        await target.WriteByteAsync(I2cCcrh, 0);
        await target.WriteByteAsync(I2cTriser, 17);
        await target.WriteByteAsync(I2cOarh, 0x40);
        await target.WriteByteAsync(I2cCr1, 0x01);                        // PE
        try
        {
            await target.WriteByteAsync(I2cCr2, 0x01);                    // START
            if (!await PollAsync(I2cSr1, 0x01)) return false;             // SB
            await target.WriteByteAsync(I2cDr, 0x78);                     // $3C, write
            for (int i = 0; i < 10; i++)
            {
                if ((await target.ReadByteAsync(I2cSr1) & 0x02) != 0)     // ADDR: acknowledged
                {
                    await target.ReadByteAsync(I2cSr3);
                    return true;
                }
                if ((await target.ReadByteAsync(I2cSr2) & 0x04) != 0) return false;   // AF: no one there
                await target.Link.Delay(1);
            }
            return false;
        }
        finally
        {
            await target.WriteByteAsync(I2cCr2, 0x02);                    // STOP
            await target.Link.Delay(1);
            await target.WriteByteAsync(I2cSr2, 0x00);
            await target.WriteByteAsync(I2cCr1, 0x00);
        }
    }

    private async Task<bool> PollAsync(int register, byte mask)
    {
        for (int i = 0; i < 10; i++)
        {
            if ((await target.ReadByteAsync(register) & mask) != 0) return true;
            await target.Link.Delay(1);
        }
        return false;
    }

    /// <summary>The kernel's 64-byte flash blocks, and how many of them the Thing holds differently.</summary>
    private async Task<(int Blocks, int Differing)> CompareBlocksAsync(MemoryImage kernel)
    {
        int blocks = 0, differing = 0;
        foreach (var group in kernel.Bytes.Where(kv => kv.Key >= FlashStart).GroupBy(kv => kv.Key & ~(SwimTarget.BlockSize - 1)))
        {
            blocks++;
            byte[] held = await target.ReadAsync(group.Key, SwimTarget.BlockSize);
            if (group.Any(kv => held[kv.Key - group.Key] != kv.Value)) differing++;
        }
        return (blocks, differing);
    }

    /// <summary>
    /// Reads everything the chip holds: the 8 KB of flash, the 128 bytes of EEPROM and the
    /// option bytes, as an image that can be saved as S-records (which ST Visual Programmer
    /// loads too). Writes nothing.
    /// </summary>
    public async Task<MemoryImage> ReadEverythingAsync()
    {
        var image = new MemoryImage();
        for (int address = FlashStart; address < FlashEnd; address += 1024)
        {
            Say($"Reading flash ${address:X4}");
            image.Write(address, await target.ReadAsync(address, 1024));
        }
        image.Write(EepromStart, await target.ReadAsync(EepromStart, EepromSize));
        image.Write(OptionRop, await target.ReadAsync(OptionRop, OptionSize));
        return image;
    }

    /// <summary>
    /// Installs the kernel: lifts the UBC lock if it is set, writes the flash blocks that
    /// differ, sets the option bytes the kernel image carries (UBC), and checks it all.
    /// Returns how many flash blocks were written.
    /// </summary>
    public Task<int> InstallKernelAsync(MemoryImage kernel) => InstallKernelAsync(new[] { kernel });

    /// <summary>
    /// Installs the kernel for this Thing's board, chosen from kernels by the board byte in each
    /// one's info block. A board Wren cannot tell gets nothing: a blank LED Thing is told
    /// from a blank OLED Thing only by its missing display, so it is refused rather than guessed.
    /// </summary>
    public Task<int> InstallKernelAsync(IEnumerable<MemoryImage> kernels) => InstallKernelAsync(kernels, wren24: false);

    /// <summary>
    /// As InstallKernel(kernels), but with wren24 an OLED board (Wren 24 looks like an OLED
    /// Thing to SWIM) gets Wren 24's kernel, and its FAT keeps the store's first 12 blocks for
    /// the kernel's serial code.
    /// </summary>
    public async Task<int> InstallKernelAsync(IEnumerable<MemoryImage> kernels, bool wren24)
    {
        var found = await DetectBoardAsync();
        Say($"The board: {found.How}.");
        if (found.Board == Board.Unknown)
            throw new LinkException("Wren could not tell which Thing this is, so it installs nothing: " + found.How +
                ". On an LED Thing, write Digicool's LED Thing firmware first (Write image…), then Install kernel.");
        // Wren 24 looks like an OLED Thing to SWIM: it gets Wren 24's kernel only when asked for
        // (USB debugging), and the OLED Thing's otherwise (all eight inputs).
        var board = found.Board is Board.OledThing or Board.Wren24 ? (wren24 ? Board.Wren24 : Board.OledThing) : found.Board;
        var kernel = kernels.FirstOrDefault(k => KernelInfo.Of(k)?.Board == board)
            ?? throw new LinkException($"This Wren has no kernel for {Names.BoardName(board)}.");
        var layout = KernelInfo.Of(kernel)?.Layout ?? throw new LinkException("This Wren's kernel has no info block it knows.");
        int reserved = Kernel.ReservedBlocks(board);
        bool large = await EepromSizeCheck.HasExtraEepromAsync(target);
        Say(large ? "EEPROM: 640 bytes, so the program settings get 512 bytes at $4080." : $"EEPROM: 128 bytes, so the program settings get {layout.SettingsSize}.");

        // Everything is read before anything is written: the program table (a version 1 one
        // read as version 2, its program in place), and under an older layout the store and
        // the program in it, which the new layout may move.
        byte[] fat = await ReadFatAsync();
        byte[]? newFat = layout.IsFormatted(fat) ? fat : null;
        byte[]? program = null;
        bool migrated = layout == StoreLayout.Version3 && StoreLayout.Version2.IsFormatted(fat);
        if (migrated)
        {
            var old = StoreLayout.Version2;
            program = old.ReadProgram(fat, await ReadStoreAsync(old));
            var counts = old.WriteCounts(fat).Take(ProgramStore.FontBlocks).ToArray();
            int worst = counts.Max();
            Say($"Store blocks 0-{ProgramStore.FontBlocks - 1} ($9280-$967F) become the font tables; the most writes to one of them so far: {worst}.");
            if (worst > MaxFontBlockWrites)
                throw new LinkException($"A store block that would hold the font tables has been written {worst} times, of about 100 its flash is rated for, " +
                    "too close to wearing out to take the kernel. Nothing was written.");
            newFat = ProgramStore.MigrateVersion2(fat);
        }
        else if (reserved > 0 && layout.IsFormatted(fat) && layout.ProgramBlocks(fat).Any(b => b < reserved))
            program = layout.ReadProgram(fat, await ReadStoreAsync(layout));    // Wren 24's serial code takes its blocks: moved below
        if (newFat == null && layout.InstallsOffset >= 0) newFat = layout.Empty();   // so the install can be counted
        if (reserved > 0 && newFat != null)
        {
            // Wren 24's serial code goes in the store's first blocks: the FAT marks them $FD.
            newFat = layout.ReserveKernelBlocks(newFat, reserved) ?? newFat;
            Say($"The program table keeps the store's first {reserved} blocks for Wren 24's serial code.");
        }

        int written = await WriteImageAsync(KernelInfo.ForEeprom(kernel, large ? 640 : 128), "kernel");

        if (newFat == null) return written;
        if (layout.InstallsOffset >= 0) newFat[layout.InstallsOffset] = (byte)Math.Min(newFat[layout.InstallsOffset] + 1, 255);
        if (program != null)
        {
            // The program again on the new layout: its blocks above the font tables (and Wren 24's
            // serial code) are used where they are; the others go to the least-written blocks.
            var upload = layout.Plan(newFat, program, await ReadStoreAsync(layout), reserved);
            foreach (var (block, data) in upload.BlockWrites)
            {
                Say($"Program block {block} at ${layout.BlockAddress(block):X4}");
                await target.WriteBlocksAsync(layout.BlockAddress(block), data, TargetMemory.Flash);
            }
            newFat = upload.Fat;
            newFat[6] = fat[6];                                     // moving it is not an upload
            newFat[7] = fat[7];
            Say($"The program is in the new store: {upload.Reused} of its blocks stayed where they were, {upload.BlockWrites.Count} moved.");
        }
        var fatBytes = Enumerable.Range(0, ProgramStore.FatSize)
            .Select(i => new KeyValuePair<int, byte>(ProgramStore.FatAddress + i, newFat[i])).ToList();
        await WriteChangedBlocksAsync(fatBytes, TargetMemory.Eeprom, "FAT");
        await VerifyAsync(fatBytes, "FAT");
        if (migrated)
            Say("The program table is in the new layout, with the store blocks' write counts and the program settings.");
        return written;
    }

    /// <summary>
    /// The most writes a store block may have had and still become one of the font tables'
    /// blocks: its flash is rated for about 100, Digicool's factory programming took one, and
    /// some are kept for the kernel installs still to come.
    /// </summary>
    public const int MaxFontBlockWrites = 80;

    /// <summary>
    /// Writes any firmware image (a .s19 or .hex, such as a Thing's factory firmware) the way
    /// the kernel is installed: lifts the UBC lock, writes the flash blocks that differ, sets
    /// any option bytes the image carries, and checks it all. An image without option bytes
    /// leaves them as they are, so read-out protection stays off. Returns the blocks written.
    /// </summary>
    public async Task<int> WriteImageAsync(MemoryImage image, string what = "image")
    {
        var flash = image.Bytes.Where(kv => kv.Key >= FlashStart).ToList();
        var options = image.Bytes.Where(kv => kv.Key is >= OptionRop and < OptionRop + 0x80).ToList();

        if (await target.ReadByteAsync(OptionUbc) != 0)
        {
            // The chip loads its option bytes at reset, so the lifted lock counts only after one.
            Say("Lifting the UBC lock so the blocks can be written, then resetting the chip so it takes effect");
            await target.WriteOptionByteAsync(OptionUbc, 0x00);
            await target.WriteOptionByteAsync(OptionNubc, 0xFF);
            await target.RunAsync();
            await target.Link.Delay(50);
            await target.ConnectAsync();
        }

        int written = await WriteChangedBlocksAsync(flash, TargetMemory.Flash, what);

        foreach (var (address, value) in options)
        {
            if (await target.ReadByteAsync(address) == value) continue;
            Say($"Option byte ${address:X4} = ${value:X2}");
            await target.WriteOptionByteAsync(address, value);
        }

        await VerifyAsync(flash.Concat(options), what);
        Say(written == 0 ? $"The {what} was already there: nothing written" : $"The {what} is written: {written} blocks");
        return written;
    }

    /// <summary>
    /// Write image: replaces the Thing's firmware with another (such as Digicool's factory
    /// firmware), without read-out protection: removes the protection first if the chip
    /// refuses memory access (which erases it), writes the image, clears the EEPROM (Wren's
    /// program table means nothing to other firmware) and leaves ST's default option bytes.
    /// Only blocks that differ are written.
    /// </summary>
    public async Task ReplaceFirmwareAsync(MemoryImage image, string name)
    {
        if (target.NoAccess) await RemoveReadOutProtectionAsync();
        await WriteImageAsync(image, name);
        var eeprom = Enumerable.Range(EepromStart, EepromSize).Select(a => new KeyValuePair<int, byte>(a, 0)).ToList();
        int cleared = await WriteChangedBlocksAsync(eeprom, TargetMemory.Eeprom, "EEPROM");
        if (cleared > 0) Say($"EEPROM cleared: {cleared} blocks");
        for (int i = 0; i < DefaultOptions.Length; i++)
        {
            if (await target.ReadByteAsync(OptionUbc + i) != DefaultOptions[i]) await target.WriteOptionByteAsync(OptionUbc + i, DefaultOptions[i]);
        }
        await VerifyAsync(eeprom, "EEPROM");
        Say($"{name} written, without read-out protection. Disconnect (or close this window) and it runs.");
    }

    /// <summary>ST's default option bytes from $4801 on: everything off, each with its complement.</summary>
    public static readonly byte[] DefaultOptions = { 0x00, 0xFF, 0x00, 0xFF, 0x00, 0xFF, 0x00, 0xFF, 0x00, 0xFF };

    /// <summary>
    /// Removes read-out protection: writes $00 to the ROP option byte, which makes the chip
    /// erase all its flash and EEPROM (the hardware's own rule); resets it, connects again and
    /// writes ST's default option bytes. The chip is left blank and unprotected. As
    /// esp-stlink's readout_protection.py and factory_reset.py do it.
    /// </summary>
    public async Task RemoveReadOutProtectionAsync()
    {
        Say("Writing $00 to the read-out protection byte: the chip now erases its flash and EEPROM");
        await target.WriteOptionByteAsync(OptionRop, 0x00);
        await target.Link.Delay(100);
        Say("Resetting and connecting again");
        await target.RunAsync();
        await target.Link.Delay(50);
        await target.ConnectAsync();
        if (target.NoAccess) throw new LinkException("The chip still refuses memory access after removing the protection");
        Say("Writing the default option bytes");
        for (int i = 0; i < DefaultOptions.Length; i++)
        {
            if (await target.ReadByteAsync(OptionUbc + i) != DefaultOptions[i]) await target.WriteOptionByteAsync(OptionUbc + i, DefaultOptions[i]);
        }
        Say(await target.ReadByteAsync(OptionRop) == 0x00 ? "Read-out protection is off; the chip is blank" : "The read-out protection byte did not read back as $00");
    }

    /// <summary>
    /// The store of the kernel the Thing holds, when it is this Wren's layout for its board;
    /// null for an older kernel (which Install kernel brings up to date) or none.
    /// </summary>
    public async Task<StoreLayout?> CurrentStoreAsync()
    {
        var info = await ReadInfoAsync();
        return info is { IsCurrent: true } && info.Layout is { } layout && layout == StoreLayout.For(info.Board) ? layout : null;
    }

    /// <summary>
    /// Uploads a compiled program through the FAT: least-written blocks, data first and the
    /// FAT last, then everything read back.
    /// </summary>
    public async Task UploadProgramAsync(byte[] program)
    {
        var layout = await CurrentStoreAsync() ?? throw new LinkException("The board's kernel is older than this Wren's: click Install kernel first.");
        byte[] fat = await target.ReadAsync(ProgramStore.FatAddress, ProgramStore.FatSize);
        // Read before writing: blocks the store already holds are chained, not written.
        var info = (await ReadInfoAsync())!;
        var upload = layout.Plan(fat, program, await ReadStoreAsync(layout), Kernel.ReservedBlocks(info.Board));

        foreach (var (block, data) in upload.BlockWrites)
        {
            int address = layout.BlockAddress(block);
            Say($"Program block {block} at ${address:X4}");
            await target.WriteBlocksAsync(address, data, TargetMemory.Flash);
        }
        var fatBytes = Enumerable.Range(0, ProgramStore.FatSize)
            .Select(i => new KeyValuePair<int, byte>(ProgramStore.FatAddress + i, upload.Fat[i])).ToList();
        await WriteChangedBlocksAsync(fatBytes, TargetMemory.Eeprom, "FAT");
        await VerifyAsync(upload.Bytes(), "program");
        Say(upload.Reused == 0
            ? $"Uploaded {program.Length} bytes in {upload.BlockWrites.Count} blocks"
            : $"Uploaded {program.Length} bytes: {upload.BlockWrites.Count} block{(upload.BlockWrites.Count == 1 ? "" : "s")} written, " +
              $"{upload.Reused} already in the store");
    }

    /// <summary>
    /// True when the Thing already holds exactly this program: same length, and the same bytes
    /// in the blocks its program table chains. Reads only.
    /// </summary>
    public async Task<bool> HoldsProgramAsync(byte[] program)
    {
        var layout = await CurrentStoreAsync();
        if (layout == null) return false;
        byte[] fat = await target.ReadAsync(ProgramStore.FatAddress, ProgramStore.FatSize);
        if (!layout.IsFormatted(fat) || fat[1] == ProgramStore.FreeBlock || ((fat[2] << 8) | fat[3]) != program.Length) return false;
        var blocks = layout.ProgramBlocks(fat);
        if (blocks.Count * ProgramStore.BlockSize < program.Length) return false;
        for (int i = 0; i * ProgramStore.BlockSize < program.Length; i++)
        {
            int n = Math.Min(ProgramStore.BlockSize, program.Length - i * ProgramStore.BlockSize);
            byte[] held = await target.ReadAsync(layout.BlockAddress(blocks[i]), n);
            if (!held.AsSpan().SequenceEqual(program.AsSpan(i * ProgramStore.BlockSize, n))) return false;
        }
        return true;
    }

    /// <summary>
    /// Uploads the program unless the Thing already holds it, so starting the same program
    /// again costs no flash writes. True when it uploaded.
    /// </summary>
    public async Task<bool> UploadIfChangedAsync(byte[] program)
    {
        if (await HoldsProgramAsync(program))
        {
            Say("The Thing already holds this program: nothing uploaded, no flash written.");
            return false;
        }
        await UploadProgramAsync(program);
        return true;
    }

    /// <summary>Resets the Thing and lets it run.</summary>
    public Task RunAsync() => target.RunAsync();

    /// <summary>
    /// Writes the 64-byte blocks the bytes fall in, but only those whose contents differ.
    /// Bytes of a block the image does not cover keep what the target holds.
    /// </summary>
    private async Task<int> WriteChangedBlocksAsync(IReadOnlyCollection<KeyValuePair<int, byte>> bytes, TargetMemory memory, string what)
    {
        int written = 0;
        foreach (var group in bytes.GroupBy(kv => kv.Key & ~(SwimTarget.BlockSize - 1)).OrderBy(g => g.Key))
        {
            int start = group.Key;
            byte[] current = await target.ReadAsync(start, SwimTarget.BlockSize);
            byte[] wanted = (byte[])current.Clone();
            foreach (var (address, value) in group) wanted[address - start] = value;
            if (wanted.AsSpan().SequenceEqual(current)) continue;
            Say($"Writing {what} block at ${start:X4}");
            await target.WriteBlocksAsync(start, wanted, memory);
            written++;
        }
        return written;
    }

    private async Task VerifyAsync(IEnumerable<KeyValuePair<int, byte>> bytes, string what)
    {
        foreach (var group in bytes.GroupBy(kv => kv.Key & ~(SwimTarget.BlockSize - 1)))
        {
            byte[] read = await target.ReadAsync(group.Key, SwimTarget.BlockSize);
            foreach (var (address, value) in group)
            {
                if (read[address - group.Key] != value)
                    throw new LinkException($"Checking the {what}: ${address:X4} holds ${read[address - group.Key]:X2}, not ${value:X2}");
            }
        }
    }
}
