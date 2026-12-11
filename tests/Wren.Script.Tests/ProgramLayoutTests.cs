using Xunit;

namespace Wren.Script.Tests;

/// <summary>ProgramLayout: what each byte of a program holds, read from the image alone.</summary>
public class ProgramLayoutTests
{
    [Fact]
    public void TheBoardsOwnProgramIsHeaderGlyphsAndCode()
    {
        var program = Run.Compile(Run.ProgramText(Path.Combine("OledThing", "OledThing.bas")));
        var layout = ProgramLayout.Of(program.Image, Board.OledThing);
        Assert.Equal(program.GlyphStart, layout.Bytes(ProgramPart.Header));          // header and handlers up to the glyphs
        Assert.Equal(program.GlyphBytes, layout.Bytes(ProgramPart.Glyphs));
        Assert.Equal(program.GlyphBytes, layout.GlyphBytes);
        Assert.Equal((0, 16), (layout.NormalGlyphs, layout.LargeGlyphs));
        Assert.Equal(program.Image.Length - program.CodeStart, layout.Bytes(ProgramPart.Code) + layout.Bytes(ProgramPart.Text));
        Assert.Equal(program.Image.Length, Enumerable.Range(0, program.Blocks).Sum(b => layout.InBlock(b).Sum()));
    }

    [Fact]
    public void TextIsTheStringsInsideTheCode()
    {
        var program = Run.Compile("ON START\n TEXT 0, 0, \"HELLO\"\n TEXT 0, 8, \"AB\", NORMAL\nEND ON\n");
        var layout = ProgramLayout.Of(program.Image, Board.OledThing);
        Assert.Equal(7, layout.Bytes(ProgramPart.Text));
        Assert.Equal((2, 0), (layout.NormalGlyphs, layout.LargeGlyphs));
    }

    [Fact]
    public void TheLedBoardsHandlersStartAtThree()
    {
        var program = Compiler.Compile("ON START\n LEDS 1\nEND ON\n", Board.LedThing);
        var layout = ProgramLayout.Of(program.Image, Board.LedThing);
        Assert.Equal(6, layout.Bytes(ProgramPart.Header));
        Assert.Equal(0, layout.GlyphBytes);
    }

    [Fact]
    public void TheKernelReportsItsCodeAndFonts()
    {
        var use = KernelUse.Of(Run.Kernel);
        int afterFonts = Run.Kernel.Symbol("fonts_code_end") - Run.Kernel.Symbol("fonts_end");      // NEXT, CONTRAST and INVERSE
        Assert.True(afterFonts > 0);
        Assert.Equal(0x9270 - 0x8080 + 1024 - use.FontBytes, use.CodeRoom);
        Assert.Equal(Run.Kernel.Symbol("kernel_end") - 0x8080 + afterFonts, use.CodeBytes);
        int kernelGlyphs = Glyphs.Section(new Dictionary<int, SortedSet<char>> { [Glyphs.Normal] = new SortedSet<char>(Glyphs.KernelCharacters) }).Length;
        Assert.Equal(192 + 475 + kernelGlyphs, use.FontBytes);                        // TINY, SMALL and the start screen's Wren
        Assert.Equal(1024, use.FontRoom);
        var led = KernelUse.Of(Kernel.Assemble(Path.Combine(AppContext.BaseDirectory, "firmware"), Board.LedThing));
        Assert.Equal(0, led.FontRoom);
    }
}
