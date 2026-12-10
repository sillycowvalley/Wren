using System.Reflection;

namespace Wren.Script;

/// <summary>
/// Wren's hand-drawn NORMAL and LARGE glyphs (art/Glyphs), and the glyph section a program
/// carries for the ones it draws: all 94 characters from '!' to '~'. Each glyph's ink (10 x 12
/// or 15 x 24 at the top left of its cell, or the cell's whole height for one that reaches
/// below the baseline) is run-length coded: columns left to right, each top to bottom, as
/// lengths of dark and lit runs in turn, a nibble each, high nibble first; 15 adds 15 and
/// goes on. The kernel clears the whole cell first (docs/Bytecode.md).
/// </summary>
public static class Glyphs
{
    public const int Normal = 2, Large = 3;

    /// <summary>A glyph's length byte: bit 7 set when it reaches below the baseline (the cell's whole height).</summary>
    public const int Tall = 0x80;

    /// <summary>The kernel's own glyphs, for its start screen ("Wren", NORMAL): firmware/kernel/KernelGlyphs.inc.</summary>
    public const string KernelCharacters = "Wren";

    private static readonly Dictionary<int, Dictionary<char, string[]>> sets = new()
    {
        [Normal] = Load("Normal.txt", 12),
        [Large] = Load("Large.txt", 24),
    };

    /// <summary>A font's cell: 12 x 16 for NORMAL, 18 x 32 for LARGE.</summary>
    public static (int Width, int Height) Cell(int font) => font == Normal ? (12, 16) : (18, 32);

    /// <summary>A font's ink box, at the top left of the cell: 10 x 12 for NORMAL, 15 x 24 for LARGE.</summary>
    public static (int Width, int Height) Ink(int font) => font == Normal ? (10, 12) : (15, 24);

    public static bool Has(int font, char c) => sets.TryGetValue(font, out var set) && set.ContainsKey(c);

    /// <summary>True for a glyph that reaches below the baseline: its ink is the cell's whole height.</summary>
    public static bool IsTall(int font, char c) => sets[font][c].Length > Ink(font).Height;

    /// <summary>The characters drawn by hand at a size, in code order.</summary>
    public static IEnumerable<char> All(int font) => sets[font].Keys.OrderBy(c => c);

    /// <summary>The ink box a glyph's data covers.</summary>
    private static (int Width, int Height) Box(int font, bool tall) =>
        tall ? (Ink(font).Width, Cell(font).Height) : Ink(font);

    /// <summary>The glyph's whole cell, [y, x], lit where true; its ink sits at the cell's top left.</summary>
    public static bool[,] CellOf(int font, char c)
    {
        var (w, h) = Cell(font);
        var cell = new bool[h, w];
        string[] rows = sets[font][c];
        for (int y = 0; y < rows.Length; y++)
            for (int x = 0; x < rows[y].Length; x++)
                cell[y, x] = rows[y][x] == '#';
        return cell;
    }

    /// <summary>The run-length data of a glyph: its ink box, from the top left of its cell.</summary>
    public static byte[] Encode(int font, bool[,] cell, bool tall = false)
    {
        var (w, h) = Box(font, tall);
        var nibbles = new List<int>();
        bool lit = false;
        int run = 0;
        void Emit(int n)
        {
            while (n >= 15) { nibbles.Add(15); n -= 15; }
            nibbles.Add(n);
        }
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
            {
                if (cell[y, x] == lit) { run++; continue; }
                Emit(run);
                lit = !lit;
                run = 1;
            }
        Emit(run);
        if (nibbles.Count % 2 == 1) nibbles.Add(0);
        var bytes = new byte[nibbles.Count / 2];
        for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)(nibbles[2 * i] << 4 | nibbles[2 * i + 1]);
        return bytes;
    }

    /// <summary>
    /// The glyph section for the characters a program draws at each size: for each size, its
    /// font and count, then for each glyph its character, length and data; then a 0. Empty
    /// when the program carries none.
    /// </summary>
    public static byte[] Section(IReadOnlyDictionary<int, SortedSet<char>> needs)
    {
        var bytes = new List<byte>();
        foreach (int font in new[] { Normal, Large })
        {
            if (!needs.TryGetValue(font, out var chars)) continue;
            var carried = chars.Where(c => Has(font, c)).ToList();
            if (carried.Count == 0) continue;
            bytes.Add((byte)font);
            bytes.Add((byte)carried.Count);
            foreach (char c in carried)
            {
                bool tall = IsTall(font, c);
                byte[] data = Encode(font, CellOf(font, c), tall);
                bytes.Add((byte)c);
                bytes.Add((byte)(data.Length | (tall ? Tall : 0)));
                bytes.AddRange(data);
            }
        }
        if (bytes.Count == 0) return Array.Empty<byte>();
        bytes.Add(0);
        return bytes.ToArray();
    }

    /// <summary>
    /// firmware/kernel/KernelGlyphs.inc as it should be: the kernel's own glyphs, a glyph
    /// section for "Wren" in NORMAL, which the start screen draws when there is no program.
    /// </summary>
    public static string KernelInclude()
    {
        byte[] section = Section(new Dictionary<int, SortedSet<char>> { [Normal] = new SortedSet<char>(KernelCharacters) });
        var sb = new System.Text.StringBuilder();
        sb.Append("; The kernel's own glyphs: \"Wren\" in NORMAL, for its start screen, run-length coded as a\n");
        sb.Append("; program's glyph section is (docs/Bytecode.md). Written by KernelGlyphsTests from\n");
        sb.Append("; art/Glyphs/Normal.txt: when one of these glyphs changes, that test fails and writes this\n");
        sb.Append("; file as it should be.\n");
        sb.Append("kernel_glyphs:\n");
        for (int i = 0; i < section.Length; i += 16)
            sb.Append("        dc.b ").Append(string.Join(",", section.Skip(i).Take(16).Select(b => $"${b:X2}"))).Append('\n');
        return sb.ToString();
    }

    /// <summary>Reads a glyph section back: font, character and cell for each glyph.</summary>
    public static IEnumerable<(int Font, char Character, bool[,] Cell)> Read(IReadOnlyList<byte> image, int start)
    {
        int pos = start;
        while (pos < image.Count && image[pos] != 0)
        {
            int font = image[pos], count = image[pos + 1];
            pos += 2;
            for (int i = 0; i < count; i++)
            {
                char c = (char)image[pos];
                int length = image[pos + 1] & ~Tall;
                yield return (font, c, Decode(font, image, pos + 2, (image[pos + 1] & Tall) != 0));
                pos += 2 + length;
            }
        }
    }

    /// <summary>A glyph's cell from its run-length data, as the kernel draws it.</summary>
    public static bool[,] Decode(int font, IReadOnlyList<byte> data, int start, bool tall = false)
    {
        var (cw, ch) = Cell(font);
        var (w, h) = Box(font, tall);
        var cell = new bool[ch, cw];
        int x = 0, y = 0, nibble = 0;
        bool lit = false;
        int Next()
        {
            byte b = data[start + nibble / 2];
            int n = nibble % 2 == 0 ? b >> 4 : b & 15;
            nibble++;
            return n;
        }
        while (x < w)
        {
            int run = 0, n;
            do { n = Next(); run += n; } while (n == 15);
            for (; run > 0 && x < w; run--)
            {
                cell[y, x] = lit;
                if (++y == h) { y = 0; x++; }
            }
            lit = !lit;
        }
        return cell;
    }

    /// <summary>
    /// Reads a glyph file: each glyph is its character on a line of its own, then its rows
    /// (as many as its ink is tall). Comment lines start with "; " and are longer than one
    /// character, so ';' itself can head a glyph.
    /// </summary>
    private static Dictionary<char, string[]> Load(string file, int height)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Wren.Script.Glyphs." + file)
            ?? throw new InvalidOperationException($"The glyphs {file} are not built in");
        using var reader = new StreamReader(stream);
        var lines = reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r'))
            .Where(l => l.Length > 0 && !(l.StartsWith(';') && l.Length > 1)).ToList();
        var set = new Dictionary<char, string[]>();
        for (int i = 0; i < lines.Count;)
        {
            char c = lines[i++][0];
            var rows = new List<string>();
            while (i < lines.Count && lines[i].Length > 1) rows.Add(lines[i++]);
            set[c] = rows.ToArray();
        }
        return set;
    }
}
