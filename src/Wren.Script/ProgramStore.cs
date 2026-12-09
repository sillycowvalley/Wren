namespace Wren.Script;

/// <summary>
/// A program store's geometry and its FAT's layout, one for each FAT version (see
/// docs/Bytecode.md). Version 2 is the store at $9280 (54 blocks), which the LED board's
/// kernel keeps; version 3 is the OLED board's store at $9680 (38 blocks), above the font
/// tables, with a byte that counts kernel installs. Uploads are planned on a layout.
/// </summary>
public sealed class StoreLayout
{
    private StoreLayout(byte fatVersion, int storeAddress, bool countsInstalls)
    {
        FatVersion = fatVersion;
        StoreAddress = storeAddress;
        Blocks = (ProgramStore.FlashEnd - storeAddress) / ProgramStore.BlockSize;
        CountsOffset = ProgramStore.ChainOffset + Blocks;
        InstallsOffset = countsInstalls ? CountsOffset + Blocks : -1;
        SettingsOffset = CountsOffset + Blocks + (countsInstalls ? 1 : 0);
    }

    /// <summary>The store at $9280, 54 blocks: the LED board's, and the OLED board's before its fonts had blocks of their own.</summary>
    public static readonly StoreLayout Version2 = new(2, 0x9280, false);

    /// <summary>The OLED board's store at $9680, 38 blocks, above 16 blocks of font tables.</summary>
    public static readonly StoreLayout Version3 = new(3, 0x9680, true);

    /// <summary>The layout this Wren's kernel for a board uses (Wren 24's is the OLED board's, its first 12 blocks the kernel's).</summary>
    public static StoreLayout For(Board board) => board == Board.LedThing ? Version2 : Version3;

    /// <summary>The layout a FAT version byte names, or null for none Wren knows.</summary>
    public static StoreLayout? ForVersion(int fatVersion) => fatVersion switch { 2 => Version2, 3 => Version3, _ => null };

    /// <summary>The layout a kernel's info block describes, or null when it matches none.</summary>
    public static StoreLayout? Of(KernelInfo info) =>
        ForVersion(info.FatVersion) is { } layout && layout.StoreAddress == info.StoreAddress && layout.Blocks == info.StoreBlocks ? layout : null;

    public byte FatVersion { get; }
    public int StoreAddress { get; }
    public int Blocks { get; }
    public int CountsOffset { get; }

    /// <summary>Where the FAT counts kernel installs (one byte, stopping at 255), or -1 when it does not.</summary>
    public int InstallsOffset { get; }

    public int SettingsOffset { get; }

    /// <summary>Setting bytes on a 128-byte EEPROM: what the FAT leaves.</summary>
    public int SettingsSize => ProgramStore.FatSize - SettingsOffset;

    /// <summary>The address of a store block.</summary>
    public int BlockAddress(int block) => StoreAddress + block * ProgramStore.BlockSize;

    /// <summary>True for a FAT of this layout.</summary>
    public bool IsFormatted(byte[]? fat) => fat is { Length: ProgramStore.FatSize } && fat[0] == FatVersion;

    /// <summary>
    /// An upload: the blocks to write, the new FAT, and the program's blocks that are used as
    /// they are because the store already holds exactly their bytes.
    /// </summary>
    public sealed record Upload(StoreLayout Layout, IReadOnlyList<(int Block, byte[] Data)> BlockWrites, byte[] Fat, IReadOnlyList<int>? ReusedBlocks = null)
    {
        /// <summary>How many of the program's blocks were already in the store.</summary>
        public int Reused => ReusedBlocks?.Count ?? 0;

        /// <summary>Everything as address and byte, ready for a memory image or the emulator.</summary>
        public IEnumerable<KeyValuePair<int, byte>> Bytes()
        {
            foreach (var (block, data) in BlockWrites)
            {
                for (int i = 0; i < data.Length; i++)
                    yield return new KeyValuePair<int, byte>(Layout.BlockAddress(block) + i, data[i]);
            }
            for (int i = 0; i < Fat.Length; i++)
                yield return new KeyValuePair<int, byte>(ProgramStore.FatAddress + i, Fat[i]);
        }
    }

    /// <summary>
    /// Plans an upload of program onto a device whose FAT is currentFat (128 bytes as read
    /// from EEPROM; null or unformatted for a new device). With store (the whole store as
    /// read, Blocks x 64 bytes), a program block whose bytes some store block already holds,
    /// the current program's or a freed one, is chained as it is and not written: editing
    /// the end of a program, or going back to an earlier one, costs few writes or none.
    /// The other blocks are written to the least-written blocks left; write counts, the
    /// install count and program settings are kept. The store's first reserved blocks are
    /// the kernel's (Wren 24's serial code): never used, and marked $FD.
    /// </summary>
    public Upload Plan(byte[]? currentFat, byte[] program, byte[]? store = null, int reserved = 0)
    {
        if (program.Length == 0) throw new ArgumentException("The program is empty", nameof(program));
        int needed = (program.Length + ProgramStore.BlockSize - 1) / ProgramStore.BlockSize;
        if (needed > Blocks - reserved) throw new ArgumentException($"The program needs {needed} blocks; the store has {Blocks - reserved}", nameof(program));

        bool formatted = IsFormatted(currentFat);
        var counts = new int[Blocks];
        var tail = new byte[ProgramStore.FatSize - CountsOffset - Blocks];     // the install count and settings
        int uploads = 0;
        if (formatted)
        {
            for (int b = 0; b < Blocks; b++) counts[b] = currentFat![CountsOffset + b];
            Array.Copy(currentFat!, CountsOffset + Blocks, tail, 0, tail.Length);
            uploads = (currentFat![6] << 8) | currentFat[7];
        }

        // Blocks the store already holds, matched first (on a formatted device only: a new
        // one's store holds nothing of Wren's); the rest go to the least-written blocks left,
        // ties in block order. A block can be in the chain once, so each match is used once.
        var chosen = new int[needed];
        var reused = new bool[needed];
        var taken = new bool[Blocks];
        for (int b = 0; b < reserved; b++) taken[b] = true;    // the kernel's own blocks (Wren 24's serial code)
        if (store != null && formatted)
        {
            if (store.Length != Blocks * ProgramStore.BlockSize) throw new ArgumentException($"The store is {Blocks * ProgramStore.BlockSize} bytes", nameof(store));
            for (int i = 0; i < needed; i++)
            {
                int length = Math.Min(ProgramStore.BlockSize, program.Length - i * ProgramStore.BlockSize);
                var part = program.AsSpan(i * ProgramStore.BlockSize, length);
                for (int b = 0; b < Blocks; b++)
                {
                    if (taken[b] || !store.AsSpan(b * ProgramStore.BlockSize, length).SequenceEqual(part)) continue;
                    chosen[i] = b;
                    reused[i] = taken[b] = true;
                    break;
                }
            }
        }
        var fresh = Enumerable.Range(0, Blocks).Where(b => !taken[b]).OrderBy(b => counts[b]).ThenBy(b => b).GetEnumerator();
        for (int i = 0; i < needed; i++)
        {
            if (reused[i]) continue;
            fresh.MoveNext();
            chosen[i] = fresh.Current;
        }

        var fat = new byte[ProgramStore.FatSize];
        fat[0] = FatVersion;
        fat[1] = (byte)chosen[0];
        fat[2] = (byte)(program.Length >> 8);
        fat[3] = (byte)program.Length;
        ushort crc = ProgramStore.Crc16(program);
        fat[4] = (byte)(crc >> 8);
        fat[5] = (byte)crc;
        uploads = Math.Min(uploads + 1, 0xFFFF);
        fat[6] = (byte)(uploads >> 8);
        fat[7] = (byte)uploads;
        for (int b = 0; b < Blocks; b++) fat[ProgramStore.ChainOffset + b] = b < reserved ? ProgramStore.KernelBlock : ProgramStore.FreeBlock;
        for (int i = 0; i < needed; i++)
            fat[ProgramStore.ChainOffset + chosen[i]] = i + 1 < needed ? (byte)chosen[i + 1] : ProgramStore.LastBlock;
        for (int i = 0; i < needed; i++) if (!reused[i]) counts[chosen[i]]++;
        for (int b = 0; b < Blocks; b++) fat[CountsOffset + b] = (byte)Math.Min(counts[b], 255);
        Array.Copy(tail, 0, fat, CountsOffset + Blocks, tail.Length);

        var writes = new List<(int, byte[])>();
        for (int i = 0; i < needed; i++)
        {
            if (reused[i]) continue;
            var data = new byte[ProgramStore.BlockSize];
            int length = Math.Min(ProgramStore.BlockSize, program.Length - i * ProgramStore.BlockSize);
            Array.Copy(program, i * ProgramStore.BlockSize, data, 0, length);
            writes.Add((chosen[i], data));
        }
        return new Upload(this, writes, fat, Enumerable.Range(0, needed).Where(i => reused[i]).Select(i => chosen[i]).ToList());
    }

    /// <summary>
    /// The FAT with its first reserved blocks marked as the kernel's ($FD), as installing Wren
    /// 24's kernel needs: its serial code is written over them. A program that used any of
    /// them is gone (no program); write counts, the install count and settings are kept. An
    /// unformatted FAT becomes a formatted one with no program. Null when nothing changes.
    /// </summary>
    public byte[]? ReserveKernelBlocks(byte[]? fat, int reserved)
    {
        if (reserved <= 0) return null;
        byte[] result = IsFormatted(fat) ? (byte[])fat!.Clone() : Empty();
        var program = ProgramBlocks(result);
        if (program.Any(b => b < reserved))
        {
            foreach (int b in program) result[ProgramStore.ChainOffset + b] = ProgramStore.FreeBlock;
            result[1] = ProgramStore.FreeBlock;
            result[2] = result[3] = 0;
        }
        for (int b = 0; b < reserved; b++) result[ProgramStore.ChainOffset + b] = ProgramStore.KernelBlock;
        return fat != null && result.AsSpan().SequenceEqual(fat) ? null : result;
    }

    /// <summary>A FAT of this layout with no program: every block free and unwritten.</summary>
    public byte[] Empty()
    {
        var fat = new byte[ProgramStore.FatSize];
        fat[0] = FatVersion;
        fat[1] = ProgramStore.FreeBlock;
        for (int b = 0; b < Blocks; b++) fat[ProgramStore.ChainOffset + b] = ProgramStore.FreeBlock;
        return fat;
    }

    /// <summary>The store blocks the current program occupies, in order; empty when there is none.</summary>
    public IReadOnlyList<int> ProgramBlocks(byte[]? fat)
    {
        var blocks = new List<int>();
        if (!IsFormatted(fat)) return blocks;
        int block = fat![1];
        while (block < Blocks && blocks.Count < Blocks && !blocks.Contains(block))
        {
            blocks.Add(block);
            block = fat[ProgramStore.ChainOffset + block];
        }
        return blocks;
    }

    /// <summary>Write counts per block from a FAT, or zeros for an unformatted one.</summary>
    public int[] WriteCounts(byte[]? fat)
    {
        var counts = new int[Blocks];
        if (IsFormatted(fat))
            for (int b = 0; b < Blocks; b++) counts[b] = fat![CountsOffset + b];
        return counts;
    }

    /// <summary>The program a FAT and store hold (its length and CRC checked), or null when there is none.</summary>
    public byte[]? ReadProgram(byte[]? fat, byte[] store)
    {
        if (!IsFormatted(fat) || fat![1] == ProgramStore.FreeBlock) return null;
        int length = (fat[2] << 8) | fat[3];
        var blocks = ProgramBlocks(fat);
        if (length == 0 || blocks.Count * ProgramStore.BlockSize < length) return null;
        var program = new byte[length];
        for (int i = 0; i * ProgramStore.BlockSize < length; i++)
        {
            int n = Math.Min(ProgramStore.BlockSize, length - i * ProgramStore.BlockSize);
            Array.Copy(store, blocks[i] * ProgramStore.BlockSize, program, i * ProgramStore.BlockSize, n);
        }
        return ProgramStore.Crc16(program) == ((fat[4] << 8) | fat[5]) ? program : null;
    }

    public override string ToString() => $"FAT version {FatVersion}: {Blocks} blocks at ${StoreAddress:X4}";
}

/// <summary>
/// What every store layout shares: the FAT's place and header, the block size, the CRC, and
/// moving an older FAT to a newer layout.
/// </summary>
public static class ProgramStore
{
    public const int BlockSize = 64;
    public const int FlashEnd = 0xA000;
    public const int FatAddress = 0x4000;
    public const int FatSize = 128;
    public const int ChainOffset = 8;
    public const byte LastBlock = 0xFE;
    public const byte FreeBlock = 0xFF;

    /// <summary>A block the kernel keeps for its own code (Wren 24's serial code): never free.</summary>
    public const byte KernelBlock = 0xFD;

    /// <summary>How many blocks the OLED board's store gave up to its font tables (old blocks 0-15 at $9280).</summary>
    public const int FontBlocks = (0x9680 - 0x9280) / BlockSize;

    /// <summary>
    /// The FAT of version 1 (47 blocks at $9440, 26 setting bytes) as version 2: old block n
    /// is new block n + 7 at the same address, so the program stays where it is, with its write
    /// counts; the 7 blocks the old kernel ended in start at 0. Null if fat is not version 1.
    /// </summary>
    public static byte[]? MigrateVersion1(byte[] fat)
    {
        var v2 = StoreLayout.Version2;
        const int OldBlocks = 47, OldCounts = 8 + OldBlocks, OldSettings = OldCounts + OldBlocks;
        int shift = (0x9440 - v2.StoreAddress) / BlockSize;     // 7
        if (fat.Length != FatSize || fat[0] != 1) return null;
        var moved = new byte[FatSize];
        moved[0] = v2.FatVersion;
        Array.Copy(fat, 2, moved, 2, 6);                         // length, CRC, uploads
        moved[1] = fat[1] < OldBlocks ? (byte)(fat[1] + shift) : FreeBlock;
        for (int b = 0; b < v2.Blocks; b++) moved[ChainOffset + b] = FreeBlock;
        for (int b = 0; b < OldBlocks; b++)
        {
            byte next = fat[8 + b];
            moved[ChainOffset + b + shift] = next < OldBlocks ? (byte)(next + shift) : next;
            moved[v2.CountsOffset + b + shift] = fat[OldCounts + b];
        }
        Array.Copy(fat, OldSettings, moved, v2.SettingsOffset, v2.SettingsSize);
        return moved;
    }

    /// <summary>
    /// The FAT of version 2 (54 blocks at $9280) as version 3 (38 blocks at $9680): old block
    /// n + 16 is new block n at the same address, with its write count; old blocks 0-15 become
    /// font tables and leave the FAT. The program is dropped (an install re-plans it, since some
    /// of its blocks may have been among the 16); the upload count is kept, the install count
    /// starts at 0, and the 12 setting bytes of a 128-byte EEPROM move to the start of the new
    /// settings, the rest of which are 0. Null if fat is not version 2.
    /// </summary>
    public static byte[]? MigrateVersion2(byte[] fat)
    {
        StoreLayout v2 = StoreLayout.Version2, v3 = StoreLayout.Version3;
        if (fat.Length != FatSize || fat[0] != v2.FatVersion) return null;
        var moved = new byte[FatSize];
        moved[0] = v3.FatVersion;
        moved[1] = FreeBlock;
        moved[6] = fat[6];
        moved[7] = fat[7];
        for (int b = 0; b < v3.Blocks; b++)
        {
            moved[ChainOffset + b] = FreeBlock;
            moved[v3.CountsOffset + b] = fat[v2.CountsOffset + b + FontBlocks];
        }
        Array.Copy(fat, v2.SettingsOffset, moved, v3.SettingsOffset, v2.SettingsSize);
        return moved;
    }

    /// <summary>CRC-16/CCITT: start $FFFF, polynomial $1021, as the kernel checks it.</summary>
    public static ushort Crc16(IEnumerable<byte> data)
    {
        ushort crc = 0xFFFF;
        foreach (byte b in data)
        {
            crc ^= (ushort)(b << 8);
            for (int i = 0; i < 8; i++)
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
        }
        return crc;
    }
}
