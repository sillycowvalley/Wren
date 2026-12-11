using Wren.Script;
using Xunit;

namespace Wren.Script.Tests;

public class CompilerTests
{
    /// <summary>A routine's code (the first handler's by default), without the header.</summary>
    private static string Code(string source, int routine = 0)
    {
        var p = Run.Compile(source);
        var lines = new List<string>();
        for (int a = p.Routines[routine].Start; a < p.Routines[routine].End;)
        {
            var (text, length) = Disassembler.Instruction(p.Image, a);
            lines.Add(text);
            a += length;
        }
        return string.Join("; ", lines);
    }

    [Fact]
    public void ConstantsAreFoldedAndPushedSmall()
    {
        Assert.Equal("PUSH 0; PUSH 10; PUSH 200; PUSH -5; PUSH 1000; BITS; RET",
            Code("ON START\n BITS 2 - 2, 5 * 2, 200, -5, 1000 + 0 * 7\nEND ON\n"));
    }

    [Fact]
    public void BuiltinDefaultsAreAdded()
    {
        Assert.Equal("PUSH 1; PUSH 2; PUSH 1; PIXEL; RET", Code("ON START\n PIXEL 1, 2\nEND ON\n"));
        Assert.Equal("PUSH 0; PUSH 0; PUSH 1; TEXT \"Hi\"; RET", Code("ON START\n TEXT 0, 0, \"Hi\"\nEND ON\n"));
    }

    [Fact]
    public void FirstSixteenGlobalsUseOneByteOpcodes()
    {
        var names = string.Join(", ", Enumerable.Range(0, 17).Select(i => $"v{i}"));
        string code = Code($"DIM {names}\nON START\n v0 = v15\n v16 = 1\nEND ON\n");
        Assert.Equal("LOADG 15; STOREG 0; PUSH 1; STOREG 16; RET", code);
    }

    [Fact]
    public void HexStatementIsSevenBytes()
    {
        var p = Run.Compile("DIM shown\nON START\n HEX 21, 2, shown, 2, NORMAL\nEND ON\n");
        Assert.Equal(7 + 1, p.Routines[0].End - p.Routines[0].Start); // 7 bytes and RET
    }

    [Fact]
    public void LoopsTestAtTheBottom()
    {
        // Bounds known to let the first pass run: no jump into the test.
        Assert.Equal("ENTER 0,1; PUSH 1; STOREL 0; LOADG 0; LOADL 0; ADD; STOREG 0; LOADL 0; PUSH 1; ADD; STOREL 0; LOADL 0; PUSH 3; LE; JNZ 000E; RET",
            Code("DIM s\nON START\n DIM i\n FOR i = 1 TO 3\n  s = s + i\n NEXT\nEND ON\n"));
        // Otherwise one jump into the test; STEP -1 counts down with PUSH 1 and SUB.
        Assert.Equal("ENTER 0,1; LOADG 0; STOREL 0; JMP 001B; LOADG 0; LOADL 0; ADD; STOREG 0; LOADL 0; PUSH 1; SUB; STOREL 0; LOADL 0; PUSH 1; GE; JNZ 0010; RET",
            Code("DIM s\nON START\n DIM i\n FOR i = s TO 1 STEP -1\n  s = s + i\n NEXT\nEND ON\n"));
        Assert.Equal("JMP 000E; LOADG 0; PUSH 1; ADD; STOREG 0; LOADG 0; PUSH 5; LT; JNZ 000A; RET",
            Code("DIM a\nON START\n WHILE a < 5\n  a = a + 1\n WEND\nEND ON\n"));
    }

    [Fact]
    public void ShortFormsOfTestsAndConstants()
    {
        Assert.Equal("LOADG 0; JNZ 000D; PUSH 1; STOREG 1; LOADG 0; NOT; STOREG 1; LOADG 0; PUSH 2; SHL; PUSH 3; SUB; STOREG 1; RET",
            Code("DIM a, b\nON START\n IF a = 0 THEN b = 1\n b = a = 0\n b = a * 4 + -3 + 0\nEND ON\n"));
        Assert.Equal("LOADG 0; JZ 000D; PUSH 1; STOREG 1; RET",
            Code("DIM a, b\nON START\n IF NOT (a = 0) THEN b = 1\nEND ON\n"));
    }

    [Fact]
    public void CodeThatNeverRunsIsLeftOut()
    {
        // The FUNCTION's own RETURN 0 after a RETURN, and the JMP after a branch that returns.
        Assert.Equal("ENTER 1,0; LOADL 0; JZ 0017; PUSH 1; RETV; PUSH 2; RETV",
            Code("FUNCTION F(n)\n IF n THEN\n  RETURN 1\n ELSE\n  RETURN 2\n END IF\nEND FUNCTION\nON START\n F 1\nEND ON\n", 1));
    }

    [Fact]
    public void AJumpToAJumpGoesStraightOn()
    {
        // The inner IF's jump past its ELSE goes straight past the outer ELSE.
        string code = Code("DIM a, b\nON START\n IF a THEN\n  IF b THEN\n   a = 1\n  ELSE\n   a = 2\n  END IF\n ELSE\n  a = 3\n END IF\nEND ON\n");
        Assert.Equal("LOADG 0; JZ 0016; LOADG 1; JZ 0012; PUSH 1; STOREG 0; JMP 0018; PUSH 2; STOREG 0; JMP 0018; PUSH 3; STOREG 0; RET", code);
    }

    [Fact]
    public void LongJumpsWhenFarAway()
    {
        var body = string.Concat(Enumerable.Repeat(" PIXEL 1000, 1000, 1\n", 30));
        var p = Run.Compile($"DIM a\nON START\n IF a THEN\n{body} END IF\nEND ON\n");
        Assert.Contains("JZ", Disassembler.Listing(p));
        Assert.Equal(Op.JumpZeroLong, p.Image[p.Routines[0].Start + 1]);
    }

    [Fact]
    public void HandlerTable()
    {
        var p = Run.Compile("ON START\nEND ON\nON LATCH PD3 RISING WHILE PD2 LOW\nEND ON\nON EVERY 250\nEND ON\n");
        byte[] i = p.Image;
        Assert.Equal(new byte[] { 1, 0, 3, 0, 0 }, i.Take(5));  // no glyphs
        Assert.Equal(Op.EventStart, i[5]);
        Assert.Equal(Op.EventLatch + 4, i[8]);
        Assert.Equal(0x02 | 0x04 | (3 << 4), i[11]);      // rising, qualifier PD2, low
        Assert.Equal(Op.EventEvery, i[12]);
        Assert.Equal(250, (i[15] << 8) | i[16]);
    }

    [Fact]
    public void TheLedThingHasNoGlyphPointer()
    {
        var p = Compiler.Compile("ON START\nEND ON\n", Board.LedThing);
        Assert.Equal(new byte[] { 1, 0, 1, Op.EventStart }, p.Image.Take(4));
    }

    [Fact]
    public void AProgramCarriesTheGlyphsItDraws()
    {
        var p = Run.Compile("DIM v\nON START\n TEXT 0, 0, \"Hz 2\", NORMAL\n HEX 0, 16, v, 1, LARGE\n TEXT 0, 0, \"QQ\"\n Two 1, NORMAL\nEND ON\n" +
                            "SUB Two(v, f)\n DEC 0, 0, v, f\nEND SUB\n");
        Assert.True(p.Success, string.Join("; ", p.Errors));
        Assert.Equal(5 + 3, (p.Image[3] << 8) | p.Image[4]);                   // after the header and the one handler
        Assert.Equal(p.GlyphStart, (p.Image[3] << 8) | p.Image[4]);
        // NORMAL: H, z, 2, and 0-9 through Two's parameter (SMALL's Q is not carried, nor the space)
        Assert.Equal("0123456789Hz", string.Concat(p.CarriedGlyphs.Where(g => g.Font == Glyphs.Normal).Select(g => g.Character)));
        Assert.Equal("0123456789ABCDEF", string.Concat(p.CarriedGlyphs.Where(g => g.Font == Glyphs.Large).Select(g => g.Character)));
        var read = Glyphs.Read(p.Image, p.GlyphStart).ToList();
        Assert.Equal(28, read.Count);
        foreach (var (font, c, cell) in read)
            Assert.Equal(Glyphs.CellOf(font, c).Cast<bool>(), cell.Cast<bool>());
        Assert.Equal(0, p.Image[p.GlyphStart + p.GlyphBytes - 1]);
        Assert.Equal(p.GlyphStart + p.GlyphBytes, p.CodeStart);
    }

    [Fact]
    public void AFontNotKnownWhenCompilingCarriesNothing()
    {
        var p = Run.Compile("DIM f\nON START\n f = NORMAL\n TEXT 0, 0, \"AB\", f\nEND ON\n");
        Assert.Empty(p.CarriedGlyphs);
        Assert.Equal(new byte[] { 0, 0 }, p.Image.Skip(3).Take(2));
    }

    [Fact]
    public void LineTable()
    {
        var p = Run.Compile("DIM a\nON START\n a = 1\n\n a = 2\nEND ON\n");
        Assert.Equal(new[] { 3, 5, 6 }, p.Lines.Select(l => l.Line));      // END ON is a stop
        Assert.Equal(3, p.LineAt(p.Lines[0].Address + 1));
    }

    [Fact]
    public void EveryWordHasAColourAndTheOtherBoardsAreGrey()
    {
        foreach (var board in new[] { Board.OledThing, Board.LedThing })
        {
            var words = Names.Categories(board);
            foreach (string w in Names.Statements.Keys.Concat(Names.Functions.Keys).Concat(Names.Constants.Keys))
                Assert.True(words.ContainsKey(w), $"{w} has no colour");
            Assert.All(words.Keys, w => Assert.True(Names.IsReserved(w), $"{w} is coloured but not reserved"));
            foreach (var (w, only) in Names.OnlyOn)
                Assert.Equal(only == board, words[w] != WordKind.OtherBoard);
        }
        Assert.Equal(WordKind.Keyword, Names.Categories(Board.OledThing)["WHILE"]);
        Assert.Equal(WordKind.Keyword, Names.Categories(Board.OledThing)["ON"]);
        Assert.Equal(WordKind.Statement, Names.Categories(Board.OledThing)["CLS"]);
        Assert.Equal(WordKind.OtherBoard, Names.Categories(Board.LedThing)["CLS"]);
        Assert.Equal(WordKind.Statement, Names.Categories(Board.LedThing)["LEDS"]);
        Assert.Equal(WordKind.Function, Names.Categories(Board.LedThing)["INPUTS"]);
        Assert.Equal(WordKind.Constant, Names.Categories(Board.LedThing)["M0"]);
    }

    [Fact]
    public void ElseIfTestsAreStops()
    {
        var p = Run.Compile("DIM a\nON START\n IF a = 1 THEN\n  a = 2\n ELSEIF a = 0 THEN\n  a = 3\n END IF\nEND ON\n");
        Assert.Equal(new[] { 3, 4, 5, 6, 8 }, p.Lines.Select(l => l.Line));
    }

    [Fact]
    public void TwoQuotesInAStringAreOneQuote()
    {
        Assert.Equal("PUSH 0; PUSH 0; PUSH 1; TEXT \"a\"b\"; RET", Code("ON START\n TEXT 0, 0, \"a\"\"b\"\nEND ON\n"));
        Assert.Equal("PUSH 0; PUSH 0; PUSH 1; TEXT \"\"\"; RET", Code("ON START\n TEXT 0, 0, \"\"\"\"\nEND ON\n"));
    }

    [Theory]
    [InlineData("ON START\n x = 1\nEND ON\n", 2, "'x' is not declared")]
    [InlineData("DIM a\nON START\n a = \nEND ON\n", 3, "Expected a value")]
    [InlineData("ON START\n FROB 1\nEND ON\n", 2, "Unknown statement or SUB 'FROB'")]
    [InlineData("ON START\n PIXEL 1\nEND ON\n", 2, "PIXEL takes 2 to 3 arguments")]
    [InlineData("ON START\nEND ON\nON START\nEND ON\n", 3, "already an ON START handler")]
    [InlineData("ON LATCH PB4\nEND ON\n", 1, "Expected a pin")]
    [InlineData("DIM a(300)\n", 1, "Array size must be 1 to 127")]
    [InlineData("ON START\n IF 1 THEN\n CLS\nEND ON\n", 4, "END ON here, but the block it is in is not closed")]
    [InlineData("CLS\n", 1, "Statements belong inside a SUB or an ON handler")]
    [InlineData("DIM cls\n", 1, "reserved word")]
    [InlineData("SUB S(a)\nEND SUB\nON START\n S\nEND ON\n", 4, "S takes 1 argument")]
    [InlineData("ON START\n TEXT 0, 0, 5\nEND ON\n", 2, "must be a string")]
    [InlineData("ON START\n EXIT FOR\nEND ON\n", 2, "not inside a FOR loop")]
    [InlineData("DIM a\nON START\n a = 1 / 0\nEND ON\n", 3, "Division by zero")]
    public void Errors(string source, int line, string message)
    {
        var p = Compiler.Compile(source);
        Assert.False(p.Success);
        Assert.Equal(line, p.Errors[0].Line);
        Assert.Contains(message, p.Errors[0].Message);
    }

    [Fact]
    public void VariablesMustFitBesideTheProgram()
    {
        var p = Compiler.Compile("DIM a(127), b(1)\nON START\nEND ON\n");
        Assert.False(p.Success);
        Assert.Contains("bytes, but only", p.Errors[0].Message);
    }
}
