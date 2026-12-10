using System.Text;
using Xunit;

namespace Wren.Script.Tests;

/// <summary>
/// docs/Infographics/Font_Reference.html: its screens are every character in each font, drawn
/// from firmware/kernel/Fonts.inc by the kernel's rule (Panel.Text, which the font viewer's
/// test holds to the kernel pixel for pixel). When the font changes this fails and writes the
/// page as it should be, to copy over the old one.
/// </summary>
public class FontReferenceTests
{
    private const string Begin = "<!-- Screens: written by FontReferenceTests. -->";
    private const string End = "<!-- End of screens. -->";

    private sealed record Font(string Name, int Number, int PerLine, int Lines, int LineHeight, string Note);

    private static readonly Font[] Fonts =
    {
        new("TINY", 0, 16, 5, 6, "3 x 6 glyphs on a 4-pixel pitch: 16 across, 5 lines. Characters 32-95; from 96 the kernel draws the character 32 below, so lowercase is drawn as capitals."),
        new("SMALL", 1, 10, 4, 8, "5 x 7 glyphs on a 6-pixel pitch: 10 across, 4 lines. Digits and capitals are 6 rows tall; the 7th row is for descenders."),
        new("NORMAL", 2, 5, 2, 16, "0-9 and A-Z hand-drawn, 10 x 12 at the top left of a 12 x 16 cell, strokes 2 pixels: 5 across, 2 lines. A program carries the ones it draws. Every other character is SMALL drawn twice the size."),
        new("LARGE", 3, 3, 1, 32, "0-9 and A-Z hand-drawn, 15 x 24 at the top left of an 18 x 32 cell, strokes 3 pixels: 3 across. Drawn at y = 4 they are centred. A program carries the ones it draws. Every other character is SMALL drawn 3 times across and 4 times down."),
    };

    /// <summary>Screens from programs in programs/OledThing, as the emulator shows them: set up before power-on, then anything done after.</summary>
    private static readonly (string File, string Caption, Action<Wren.Emu.OledThing> Setup, Action<Run>? Then)[] Samples =
    {
        ("OledThing.bas", "OledThing.bas: inputs $A5", t => t.SetInputs(0xA5), null),
        ("OledThing.bas", "OledThing.bas, BAR low: $7E", t => { t.SetInputs(0x7E); t.BarLow = true; }, null),
        ("Voltmeter.bas", "Voltmeter.bas: PD2 at 2.47 V", t => t.AnalogPd2 = 767, null),
        ("Voltmeter.bas", "Voltmeter.bas, PD3 pressed: the graph", t => t.AnalogPd2 = 512, TurnTheKnob),
    };

    /// <summary>Presses PD3 for the graph, then turns PD2's knob up and down for 64 readings (50 ms apart).</summary>
    private static void TurnTheKnob(Run run)
    {
        run.Thing.Pd3Low = true;
        run.For(0.05);
        run.Thing.Pd3Low = false;
        for (int i = 0; i < 64; i++)
        {
            run.Thing.AnalogPd2 = (int)(512 + 380 * Math.Sin(i * Math.PI / 16) + 100 * Math.Sin(i * Math.PI / 5));
            run.For(0.05);
        }
    }

    [Fact]
    public void TheFontReferenceShowsTheFontAsItIs()
    {
        string path = Path.Combine(RepositoryRoot(), "docs", "Infographics", "Font_Reference.html");
        string page = File.ReadAllText(path).Replace("\r\n", "\n");
        int start = page.IndexOf(Begin, StringComparison.Ordinal), end = page.IndexOf(End, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "Font_Reference.html has lost its screens markers");
        string expected = page[..start] + Begin + "\n" + Screens() + End + page[(end + End.Length)..];
        if (expected != page)
        {
            string written = Path.Combine(AppContext.BaseDirectory, "Font_Reference.html");
            File.WriteAllText(written, expected);
            Assert.Fail($"The font has changed. Copy {written} over docs/Infographics/Font_Reference.html, then render its PNG again (the steps are in its opening comment).");
        }
    }

    /// <summary>The fonts' panels, each a screen at a time, then the sample screens.</summary>
    private static string Screens()
    {
        var sb = new StringBuilder();
        foreach (var font in Fonts)
        {
            sb.Append($"<section class=\"panel font-{font.Name.ToLowerInvariant()}\">\n");
            sb.Append($"  <h2>{font.Name} <span class=\"num\">font {font.Number}</span></h2>\n");
            sb.Append($"  <p class=\"note\">{font.Note}</p>\n");
            sb.Append("  <div class=\"screens\">\n");
            int perScreen = font.PerLine * font.Lines;
            for (int first = 32; perScreen > 0 && first <= 126; first += perScreen)
            {
                int last = Math.Min(126, first + perScreen - 1);
                var panel = new Panel();
                for (int line = 0; line < font.Lines; line++)
                {
                    int from = first + line * font.PerLine;
                    int count = Math.Min(font.PerLine, 127 - from);
                    if (count <= 0) break;
                    string text = new(Enumerable.Range(from, count).Select(c => (char)c).ToArray());
                    panel.Text(0, line * font.LineHeight, text, font.Number);
                }
                sb.Append($"    <figure><figcaption>{first}-{last} <span>${first:X2}-${last:X2}</span></figcaption>{Svg(panel)}</figure>\n");
            }
            sb.Append("  </div>\n</section>\n");
        }
        sb.Append("<section class=\"panel samples\">\n");
        sb.Append("  <h2>As programs draw them</h2>\n");
        sb.Append("  <p class=\"note\">Screens from the board's own program (OledThing.bas) and the Voltmeter, its meter and its graph, run on the emulated board with the kernel.</p>\n");
        sb.Append("  <div class=\"screens\">\n");
        foreach (var (file, caption, setup, then) in Samples)
        {
            var run = Run.Start(Run.ProgramText(Path.Combine("OledThing", file)), setup, seconds: 0.3);
            then?.Invoke(run);
            var panel = new Panel();
            string[] rows = run.Panel.Split('\n');
            for (int y = 0; y < 32; y++)
                for (int x = 0; x < 64; x++)
                    if (rows[y][x] == '#') panel.Set(x, y);
            sb.Append($"    <figure><figcaption>{caption}</figcaption>{Svg(panel)}</figure>\n");
        }
        sb.Append("  </div>\n</section>\n");
        return sb.ToString();
    }

    /// <summary>A 64 x 32 screen as SVG: its lit runs, row by row, under the dots' gaps.</summary>
    private static string Svg(Panel panel)
    {
        var path = new StringBuilder();
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 64;)
            {
                if (!panel.Lit[y, x]) { x++; continue; }
                int run = 0;
                while (x + run < 64 && panel.Lit[y, x + run]) run++;
                path.Append($"M{x} {y}h{run}v1h-{run}z");
                x += run;
            }
        return $"<svg viewBox=\"0 0 64 32\"><rect width=\"64\" height=\"32\" fill=\"#000\"/><path d=\"{path}\" fill=\"#fff\"/><rect width=\"64\" height=\"32\" fill=\"url(#gaps)\"/></svg>";
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Wren.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }
}
