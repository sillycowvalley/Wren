namespace Wren.Script;

/// <summary>What a byte of a program image holds.</summary>
public enum ProgramPart { Header, Glyphs, Code, Text }

/// <summary>
/// The parts of a program image (docs/Bytecode.md), read from the image alone, so it works
/// for a program read back from a board as well as one just compiled: the header and handler
/// table, the glyph section, the code, and the TEXT strings inside the code.
/// </summary>
public sealed class ProgramLayout
{
    private readonly ProgramPart[] parts;

    private ProgramLayout(ProgramPart[] parts, int glyphBytes, int normalGlyphs, int largeGlyphs)
    {
        this.parts = parts;
        GlyphBytes = glyphBytes;
        NormalGlyphs = normalGlyphs;
        LargeGlyphs = largeGlyphs;
    }

    public int Length => parts.Length;
    public int GlyphBytes { get; }
    public int NormalGlyphs { get; }
    public int LargeGlyphs { get; }

    /// <summary>Bytes of the image that hold this part.</summary>
    public int Bytes(ProgramPart part) => parts.Count(p => p == part);

    /// <summary>Bytes of each part in the image's block (64 bytes) number index, in ProgramPart order.</summary>
    public int[] InBlock(int index)
    {
        var counts = new int[4];
        for (int i = index * ProgramStore.BlockSize; i < Math.Min(parts.Length, (index + 1) * ProgramStore.BlockSize); i++)
            counts[(int)parts[i]]++;
        return counts;
    }

    /// <summary>The layout of an image for a board; header and code only when the image is not one Wren can read.</summary>
    public static ProgramLayout Of(IReadOnlyList<byte> image, Board board)
    {
        var parts = new ProgramPart[image.Count];
        int glyphBytes = 0, normal = 0, large = 0;
        try
        {
            int handlerStart = board == Board.LedThing ? 3 : 5;
            int pos = handlerStart;
            for (int i = 0; i < image[2]; i++)
            {
                int ev = image[pos];
                pos += 3 + (ev is >= Op.EventLatch and < Op.EventPress ? 1 : ev >= Op.EventEvery ? 2 : 0);
            }
            int codeStart = pos;
            int glyphStart = board == Board.LedThing ? 0 : (image[3] << 8) | image[4];
            if (glyphStart > 0)
            {
                int end = glyphStart;
                while (image[end] != 0)
                {
                    int font = image[end], count = image[end + 1];
                    end += 2;
                    for (int g = 0; g < count; g++) end += 2 + (image[end + 1] & ~Glyphs.Tall);
                    if (font == Glyphs.Normal) normal += count; else large += count;
                }
                end++;                                          // the 0 that ends it
                glyphBytes = end - glyphStart;
                for (int i = glyphStart; i < end; i++) parts[i] = ProgramPart.Glyphs;
                codeStart = Math.Max(codeStart, end);
            }
            for (int i = 0; i < Math.Min(codeStart, image.Count); i++)
                if (parts[i] != ProgramPart.Glyphs) parts[i] = ProgramPart.Header;
            byte[] bytes = image as byte[] ?? image.ToArray();
            for (int at = codeStart; at < bytes.Length;)
            {
                var (_, length) = Disassembler.Instruction(bytes, at);
                for (int i = at; i < Math.Min(at + length, bytes.Length); i++) parts[i] = ProgramPart.Code;
                if (bytes[at] == Op.Text)
                    for (int i = at + 2; i < Math.Min(at + length, bytes.Length); i++) parts[i] = ProgramPart.Text;
                at += Math.Max(1, length);
            }
        }
        catch (IndexOutOfRangeException)
        {
            // A program Wren cannot walk: what is not yet known counts as code.
        }
        catch (ArgumentException)
        {
        }
        return new ProgramLayout(parts, glyphBytes, normal, large);
    }
}

/// <summary>
/// How full a kernel is: its code, below the info block and (on the OLED board and Wren 24)
/// after the fonts in the font blocks, and its font tables. The font blocks' room is the
/// fonts' and that code's together.
/// </summary>
public sealed record KernelUse(int CodeBytes, int CodeRoom, int FontBytes, int FontRoom)
{
    public static KernelUse Of(Kernel kernel)
    {
        int info = kernel.Symbol("INFO");
        int code = kernel.Symbol("kernel_end") - 0x8080;
        if (kernel.Board == Board.LedThing) return new KernelUse(code, info - 0x8080, 0, 0);
        int fonts = kernel.Symbol("fonts_end") - kernel.Symbol("FONTS");
        int blocks = kernel.Symbol("FONT_BLOCKS") * ProgramStore.BlockSize;
        int after = kernel.Symbol("fonts_code_end") - kernel.Symbol("fonts_end");
        return new KernelUse(code + after, info - 0x8080 + blocks - fonts, fonts, blocks);
    }
}
