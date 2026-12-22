using Wren.Asm;

namespace Wren.Script;

/// <summary>The boards a Wren kernel drives (the info block's board byte).</summary>
public enum Board : byte
{
    Unknown = 0,
    OledThing = 1,
    LedThing = 2,
    Wren24 = 3,
}

/// <summary>
/// The kernel's info block: 16 bytes at a fixed address ($9270, just above the kernel), which
/// Wren reads on Connect (docs/Bytecode.md). Wren fills in the EEPROM bytes for each Thing as
/// it installs the kernel.
/// </summary>
public sealed record KernelInfo(int Format, int KernelVersion, Board Board, int FatVersion,
    int StoreAddress, int StoreBlocks, int EepromSize, int SettingsAddress, int SettingsSize)
{
    public const int Address = 0x9270;
    public const int Size = 16;

    /// <summary>
    /// The kernel version this Wren builds for a board (KERNEL_VERSION in Kernel.asm): 6 on the
    /// OLED board and Wren 24, whose programs carry their glyphs; 3 on the LED board. A kernel of
    /// another version runs another program format or has its debugger symbols elsewhere, so Wren
    /// uploads only to this one.
    /// </summary>
    public static int CurrentVersion(Board board) => board == Board.LedThing ? 5 : 8;

    /// <summary>True when this is the kernel version this Wren uploads programs to.</summary>
    public bool IsCurrent => KernelVersion == CurrentVersion(Board);

    /// <summary>The store layout this block describes, or null when Wren knows none like it.</summary>
    public StoreLayout? Layout => StoreLayout.Of(this);

    /// <summary>The settings in a 640-byte EEPROM: all of $4080-$427F.</summary>
    public const int LargeSettingsAddress = 0x4080, LargeSettingsSize = 512;

    /// <summary>The block as read from a Thing, or null when it is not a Wren kernel's (an older kernel, other firmware).</summary>
    public static KernelInfo? Parse(byte[] block)
    {
        if (block.Length < Size || block[0] != 'W' || block[1] != 'R' || block[2] != 'E' || block[3] != 'N') return null;
        return new KernelInfo(block[4], block[5], (Board)block[6], block[7],
            (block[8] << 8) | block[9], block[10], block[11] * 64,
            (block[12] << 8) | block[13], (block[14] << 8) | block[15]);
    }

    /// <summary>The kernel image's own block.</summary>
    public static KernelInfo? Of(MemoryImage kernel) =>
        Parse(Enumerable.Range(Address, Size).Select(a => kernel.Contains(a) ? kernel[a] : (byte)0).ToArray());

    /// <summary>
    /// A copy of the kernel image with its EEPROM bytes set for a Thing with eepromSize bytes
    /// (128 or 640): a 640-byte EEPROM keeps the program settings at $4080, 512 of them.
    /// </summary>
    public static MemoryImage ForEeprom(MemoryImage kernel, int eepromSize)
    {
        var copy = new MemoryImage();
        foreach (var (a, v) in kernel.Bytes) copy[a] = v;
        var layout = Of(kernel)?.Layout ?? throw new ArgumentException("The kernel image has no info block Wren knows", nameof(kernel));
        bool large = eepromSize >= 640;
        int settings = large ? LargeSettingsAddress : ProgramStore.FatAddress + layout.SettingsOffset;
        int size = large ? LargeSettingsSize : layout.SettingsSize;
        copy[Address + 11] = (byte)((large ? 640 : 128) / 64);
        copy[Address + 12] = (byte)(settings >> 8);
        copy[Address + 13] = (byte)settings;
        copy[Address + 14] = (byte)(size >> 8);
        copy[Address + 15] = (byte)size;
        return copy;
    }

    public override string ToString() =>
        $"kernel version {KernelVersion} for {(Board == Board.OledThing ? "the OLED Thing" : Board == Board.LedThing ? "the LED Thing" : Board == Board.Wren24 ? "Wren 24" : "an unknown board")}, " +
        $"{EepromSize} bytes of EEPROM ({SettingsSize} setting bytes)";
}
