using Xunit;

namespace Wren.Script.Tests;

/// <summary>The hand-drawn NORMAL and LARGE glyphs: the files, their coding, and the kernel drawing them.</summary>
public class GlyphTests
{
    [Fact]
    public void All94CharactersAreDrawnAtBothSizes()
    {
        foreach (int font in new[] { Glyphs.Normal, Glyphs.Large })
            Assert.Equal(Enumerable.Range('!', 94).Select(c => (char)c), Glyphs.All(font));
    }

    [Fact]
    public void OnlyGlyphsBelowTheBaselineAreTall()
    {
        foreach (int font in new[] { Glyphs.Normal, Glyphs.Large })
            Assert.Equal(",;_gjpqy", string.Concat(Glyphs.All(font).Where(c => Glyphs.IsTall(font, c))));
    }

    [Fact]
    public void EveryGlyphDecodesToItself()
    {
        foreach (int font in new[] { Glyphs.Normal, Glyphs.Large })
        {
            var all = new SortedSet<char>(Glyphs.All(font));
            byte[] section = Glyphs.Section(new Dictionary<int, SortedSet<char>> { [font] = all });
            var read = Glyphs.Read(section, 0).ToList();
            Assert.Equal(94, read.Count);
            foreach (var (f, c, cell) in read)
                Assert.Equal(Glyphs.CellOf(f, c).Cast<bool>(), cell.Cast<bool>());
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void TheKernelDrawsLowercaseAndSymbolsAsTheFilesShow(int font)
    {
        const string text = "gy,~";
        var run = Run.Start($"ON START\n CLS\n TEXT 0, 0, \"{text}\", {font}\n SHOW\nEND ON\n");
        Assert.Equal(text.Length, run.Program.CarriedGlyphs.Count);
        var p = new Panel();
        p.Text(0, 0, text, font);
        Assert.Equal(p.ToString(), run.Panel);
    }

    /// <summary>firmware/kernel/KernelGlyphs.inc is written from art/Glyphs; when a glyph in it changes this fails and writes the file as it should be.</summary>
    [Fact]
    public void TheKernelsOwnGlyphsMatchTheGlyphFiles()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "firmware", "kernel", "KernelGlyphs.inc");
        string expected = Glyphs.KernelInclude();
        if (File.ReadAllText(path).Replace("\r\n", "\n") != expected)
        {
            string written = Path.Combine(AppContext.BaseDirectory, "KernelGlyphs.inc");
            File.WriteAllText(written, expected);
            Assert.Fail($"The kernel's glyphs have changed. Copy {written} over firmware/kernel/KernelGlyphs.inc.");
        }
    }
}
