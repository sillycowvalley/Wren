using Xunit;

namespace Wren.Script.Tests;

/// <summary>The kernel's VM, run on the emulated Thing, against C#'s 16-bit arithmetic.</summary>
public class VmTests
{
    private static readonly short[] Values = { 0, 1, -1, 2, -2, 7, -7, 100, -100, 255, 256, 1000, -1000, 32767, -32768, 12345 };

    private static short Reference(string op, short a, short b) => op switch
    {
        "+" => (short)(a + b),
        "-" => (short)(a - b),
        "*" => (short)(a * b),
        "/" => (short)(a / b),
        "MOD" => (short)(a % b),
        "AND" => (short)(a & b),
        "OR" => (short)(a | b),
        "XOR" => (short)(a ^ b),
        "SHL" => (short)(a << (b & 15)),
        "SHR" => (short)((ushort)a >> (b & 15)),
        "=" => (short)(a == b ? -1 : 0),
        "<>" => (short)(a != b ? -1 : 0),
        "<" => (short)(a < b ? -1 : 0),
        "<=" => (short)(a <= b ? -1 : 0),
        ">" => (short)(a > b ? -1 : 0),
        _ => (short)(a >= b ? -1 : 0),
    };

    [Theory]
    [InlineData("+")]
    [InlineData("-")]
    [InlineData("*")]
    [InlineData("/")]
    [InlineData("MOD")]
    [InlineData("AND")]
    [InlineData("OR")]
    [InlineData("XOR")]
    [InlineData("SHL")]
    [InlineData("SHR")]
    [InlineData("=")]
    [InlineData("<>")]
    [InlineData("<")]
    [InlineData("<=")]
    [InlineData(">")]
    [InlineData(">=")]
    public void Operator(string op)
    {
        var rnd = new Random(op.GetHashCode() & 0x7FFF);
        var pairs = new List<(short A, short B)>();
        for (int i = 0; i < 30; i++)
        {
            short a = rnd.Next(2) == 0 ? Values[rnd.Next(Values.Length)] : (short)rnd.Next(-32768, 32768);
            short b = rnd.Next(2) == 0 ? Values[rnd.Next(Values.Length)] : (short)rnd.Next(-32768, 32768);
            if (op is "/" or "MOD" && b == 0) b = 3;
            if (op is "SHL" or "SHR") b = (short)rnd.Next(0, 16);
            pairs.Add((a, b));
        }
        var source = new System.Text.StringBuilder("DIM a(30), b(30), r(30)\nON START\n");
        for (int i = 0; i < pairs.Count; i++)
            source.Append($" a({i}) = {pairs[i].A}\n b({i}) = {pairs[i].B}\n");
        source.Append(" DIM i\n FOR i = 0 TO 29\n");
        source.Append($"  r(i) = a(i) {op} b(i)\n NEXT\nEND ON\n");

        var run = Run.Start(source.ToString());
        Assert.Equal(0, run.VmFault);
        for (int i = 0; i < pairs.Count; i++)
            Assert.True(Reference(op, pairs[i].A, pairs[i].B) == run.Element("r", i),
                $"{pairs[i].A} {op} {pairs[i].B}: expected {Reference(op, pairs[i].A, pairs[i].B)}, got {run.Element("r", i)}");
    }

    [Fact]
    public void UnaryAndBuiltins()
    {
        var run = Run.Start(
            "DIM a, b, n1, n2, n3, ng, ab, mn, mx\n" +
            "ON START\n a = 5\n b = 0\n" +
            " n1 = NOT a\n n2 = NOT b\n n3 = NOT (a > 3)\n ng = -a\n" +
            " ab = ABS(-a)\n mn = MIN(a, -3)\n mx = MAX(a, -3)\nEND ON\n");
        Assert.Equal(0, run.Global("n1"));
        Assert.Equal(-1, run.Global("n2"));
        Assert.Equal(0, run.Global("n3"));
        Assert.Equal(-5, run.Global("ng"));
        Assert.Equal(5, run.Global("ab"));
        Assert.Equal(-3, run.Global("mn"));
        Assert.Equal(5, run.Global("mx"));
    }

    [Fact]
    public void ControlFlow()
    {
        var run = Run.Start(
            "DIM sum, down, w, kind, ex\n" +
            "ON START\n" +
            " DIM i\n" +
            " FOR i = 1 TO 10\n  sum = sum + i\n NEXT\n" +
            " FOR i = 10 TO 1 STEP -3\n  down = down * 10 + i\n NEXT\n" +
            " WHILE w < 100\n  w = w * 2 + 1\n WEND\n" +
            " IF sum = 55 THEN\n  kind = 1\n ELSEIF sum > 0 THEN\n  kind = 2\n ELSE\n  kind = 3\n END IF\n" +
            " FOR i = 1 TO 1000\n  IF i = 7 THEN EXIT FOR\n NEXT\n ex = i\n" +
            "END ON\n");
        Assert.Equal(55, run.Global("sum"));
        Assert.Equal(10741, run.Global("down"));        // 10, 7, 4, 1
        Assert.Equal(127, run.Global("w"));
        Assert.Equal(1, run.Global("kind"));
        Assert.Equal(7, run.Global("ex"));
    }

    /// <summary>
    /// Loops test at the bottom (docs/Bytecode.md, Code shape): they still run as when tested
    /// at the top, pass for pass.
    /// </summary>
    [Fact]
    public void LoopsRunAsTestedAtTheTop()
    {
        var run = Run.Start(
            "DIM none, nonev, one, down, bump, lim, calls, tests, nest, ex, wr, w1, sub1\n" +
            "FUNCTION Limit(v)\n calls = calls + 1\n RETURN v\nEND FUNCTION\n" +
            "FUNCTION Again(k)\n tests = tests + 1\n RETURN k < 4\nEND FUNCTION\n" +
            "SUB Leave\n DIM i\n FOR i = 1 TO 10\n  WHILE 1\n   sub1 = sub1 + 1\n   IF i = 3 THEN EXIT SUB\n   EXIT WHILE\n  WEND\n NEXT\n sub1 = -1\nEND SUB\n" +
            "ON START\n" +
            " DIM i, j, n\n" +
            " FOR i = 5 TO 1\n  none = none + 1\n NEXT\n" +             // never runs; i stays 5
            " none = none * 100 + i\n" +
            " n = 0\n FOR i = 1 TO n\n  nonev = nonev + 1\n NEXT\n" +    // a limit known at run time, never runs
            " FOR i = 7 TO 7\n  one = one + 1\n NEXT\n" +
            " FOR i = 10 TO 1 STEP -4\n  down = down * 10 + i\n NEXT\n" +   // 10, 6, 2
            " down = down * 10 + i\n" +                                    // left at -2
            " FOR i = 1 TO 10\n  bump = bump + 1\n  i = i + 2\n NEXT\n" +   // 1, 4, 7, 10
            " n = 3\n FOR i = 1 TO n\n  n = 10\n  lim = lim + 1\n NEXT\n" + // the limit is taken once
            " FOR i = 1 TO Limit(3)\n NEXT\n" +
            " j = 0\n WHILE Again(j)\n  j = j + 1\n WEND\n" +              // tested 5 times
            " FOR i = 1 TO 3\n  FOR j = 1 TO 3\n   IF j = 2 THEN EXIT FOR\n   nest = nest + 1\n  NEXT\n  j = 0\n  WHILE j < 5\n   j = j + 1\n   IF j = 2 THEN EXIT WHILE\n  WEND\n  nest = nest + 10 * j\n NEXT\n" +
            " FOR i = 1 TO 1000\n  IF i = 7 THEN EXIT FOR\n NEXT\n ex = i\n" +
            " FOR i = 32766 TO 32767\n  wr = wr + 1\n  IF wr = 5 THEN EXIT FOR\n NEXT\n" +  // i wraps past 32767: the loop goes on, as before
            " w1 = i\n" +
            " Leave\n" +
            "END ON\n");
        Assert.Equal(0, run.VmFault);
        Assert.Equal(5, run.Global("none"));
        Assert.Equal(0, run.Global("nonev"));
        Assert.Equal(1, run.Global("one"));
        Assert.Equal(10618, run.Global("down"));                        // 10, 6, 2, then i left at -2
        Assert.Equal(4, run.Global("bump"));
        Assert.Equal(3, run.Global("lim"));
        Assert.Equal(1, run.Global("calls"));
        Assert.Equal(5, run.Global("tests"));
        Assert.Equal(3 * (1 + 20), run.Global("nest"));
        Assert.Equal(7, run.Global("ex"));
        Assert.Equal(5, run.Global("wr"));
        Assert.Equal(-32766, run.Global("w1"));                         // 32766, 32767, -32768, -32767, -32766
        Assert.Equal(3, run.Global("sub1"));
    }

    /// <summary>Tests against 0, NOT, x * 2^k and small negative constants: the shorter code gives the same values.</summary>
    [Fact]
    public void ShortFormsGiveTheSameValues()
    {
        short[] values = { 0, 1, -1, 2, 255, 256, 32767, -32768, 12345 };
        var source = new System.Text.StringBuilder("DIM x(9), r(90)\nON START\n DIM i, k\n");
        for (int i = 0; i < values.Length; i++) source.Append($" x({i}) = {values[i]}\n");
        source.Append(
            " FOR i = 0 TO 8\n  k = i * 10\n" +
            "  r(k) = x(i) = 0\n  r(k + 1) = 0 = x(i)\n" +
            "  IF x(i) = 0 THEN r(k + 2) = 1\n  IF x(i) <> 0 THEN r(k + 3) = 1\n" +
            "  IF NOT (x(i) = 0) THEN r(k + 4) = 1\n  IF (x(i) <> 0) = 0 THEN r(k + 5) = 1\n" +
            "  r(k + 6) = x(i) * 4\n  r(k + 7) = 256 * x(i)\n" +
            "  r(k + 8) = x(i) + -3 - -5\n  r(k + 9) = x(i) - 0 + 0\n" +
            " NEXT\nEND ON\n");
        var run = Run.Start(source.ToString());
        Assert.Equal(0, run.VmFault);
        for (int i = 0; i < values.Length; i++)
        {
            short x = values[i];
            short t = (short)(x == 0 ? -1 : 0);
            short[] expected = { t, t, (short)(x == 0 ? 1 : 0), (short)(x != 0 ? 1 : 0), (short)(x != 0 ? 1 : 0), (short)(x == 0 ? 1 : 0),
                (short)(x * 4), (short)(x * 256), (short)(x + 2), x };
            for (int j = 0; j < expected.Length; j++)
                Assert.True(expected[j] == run.Element("r", i * 10 + j), $"x = {x}, form {j}: expected {expected[j]}, got {run.Element("r", i * 10 + j)}");
        }
    }

    /// <summary>A constant expression is worked out by the compiler as the VM would work it out.</summary>
    [Fact]
    public void FoldedDivisionTruncatesAsTheVmDoes()
    {
        (int A, int B)[] pairs = { (-7, 2), (7, -2), (-7, -2), (-32768, -1), (-32768, 3), (32767, -32768) };
        var source = new System.Text.StringBuilder("DIM a, b, q(6), m(6), fq(6), fm(6)\nON START\n");
        for (int i = 0; i < pairs.Length; i++)
        {
            var (a, b) = pairs[i];
            source.Append($" a = {a}\n b = {b}\n q({i}) = a / b\n m({i}) = a MOD b\n fq({i}) = {a} / {b}\n fm({i}) = {a} MOD {b}\n");
        }
        source.Append("END ON\n");
        var run = Run.Start(source.ToString());
        Assert.Equal(0, run.VmFault);
        for (int i = 0; i < pairs.Length; i++)
        {
            Assert.Equal(run.Element("q", i), run.Element("fq", i));
            Assert.Equal(run.Element("m", i), run.Element("fm", i));
        }
        Assert.Equal(-3, run.Element("q", 0));
        Assert.Equal(-1, run.Element("m", 0));
    }

    [Fact]
    public void ForWithVariableLimit()
    {
        var run = Run.Start("DIM n, c\nON START\n DIM i\n n = 4\n FOR i = 1 TO n * 2\n  c = c + 1\n NEXT\nEND ON\n");
        Assert.Equal(8, run.Global("c"));
    }

    [Fact]
    public void SubsFunctionsLocalsAndRecursion()
    {
        var run = Run.Start(
            "DIM f, s, t\n" +
            "FUNCTION Fact(n)\n IF n <= 1 THEN RETURN 1\n RETURN n * Fact(n - 1)\nEND FUNCTION\n" +
            "SUB AddTo(x, y)\n DIM tmp\n tmp = x + y\n s = tmp\nEND SUB\n" +
            "FUNCTION Twice(v)\n RETURN v * 2\nEND FUNCTION\n" +
            "ON START\n f = Fact(7)\n AddTo 3, 4\n t = Twice(Twice(5)) + Twice(1)\nEND ON\n");
        Assert.Equal(5040, run.Global("f"));
        Assert.Equal(7, run.Global("s"));
        Assert.Equal(22, run.Global("t"));
    }

    [Fact]
    public void ByteArraysWrap()
    {
        var run = Run.Start("DIM b(4) AS BYTE\nON START\n b(0) = 300\n b(1) = -1\nEND ON\n");
        Assert.Equal(44, run.Element("b", 0));
        Assert.Equal(255, run.Element("b", 1));
    }

    [Theory]
    [InlineData("DIM a(3)\nDIM i\nON START\n i = 3\n a(i) = 1\nEND ON\n", 4)]
    [InlineData("DIM z\nON START\n z = 5 / z\nEND ON\n", 5)]
    [InlineData("DIM z\nON START\n IF 5 / z = 0 THEN z = 1\nEND ON\n", 5)]      // a test against 0 still divides
    [InlineData("DIM z\nON START\n WHILE 5 MOD z <> 0\n WEND\nEND ON\n", 5)]
    [InlineData("DIM z\nON START\n z = (5 / z) + 0\nEND ON\n", 5)]
    [InlineData("FUNCTION F(n)\n RETURN F(n + 1)\nEND FUNCTION\nON START\n F 1\nEND ON\n", 3)]
    public void FaultsStopTheProgram(string source, int fault)
    {
        var run = Run.Start(source);
        Assert.Equal(fault, run.VmFault);
        var expected = new Panel();
        expected.Text(0, 0, $"ERR {fault}", 1);
        Assert.Equal(TopLeft(expected.ToString()), TopLeft(run.Panel));
    }

    /// <summary>The first text line (8 rows) and 5 characters (30 columns) of a panel.</summary>
    private static string TopLeft(string panel) =>
        string.Join("\n", panel.Split('\n').Take(8).Select(r => r[..30]));

    [Theory]
    [InlineData(1, 5, 1)]
    [InlineData(5, 1, 1)]                   // never runs
    [InlineData(5, 1, -1)]
    [InlineData(-3, 3, 2)]
    [InlineData(10, -10, -7)]
    [InlineData(0, 0, 127)]
    [InlineData(100, -100, -128)]
    public void ForLoopsRunAsInCSharp(int from, int to, int step)
    {
        // The same loop on a global with a constant limit, and on a local with a limit in a local.
        string source = $"DIM n, s, k, last\nON START\n  FOR k = {from} TO {to} STEP {step}\n    n = n + 1\n    s = s + k\n  NEXT\n  last = k\n  Sub2 {to}\nEND ON\n" +
            $"DIM n2, s2, last2\nSUB Sub2(t)\n  DIM j\n  FOR j = {from} TO t STEP {step}\n    n2 = n2 + 1\n    s2 = s2 + j\n  NEXT\n  last2 = j\nEND SUB\n";
        int n = 0;
        short s = 0, k = (short)from;
        for (; step > 0 ? k <= to : k >= to; k = (short)(k + step))
        {
            n++;
            s += k;
        }
        var run = Run.Start(source, seconds: 0.1);
        Assert.Equal(0, run.VmFault);
        Assert.Equal(n, run.Global("n"));
        Assert.Equal(s, run.Global("s"));
        Assert.Equal(k, run.Global("last"));
        Assert.Equal(n, run.Global("n2"));
        Assert.Equal(s, run.Global("s2"));
        Assert.Equal(k, run.Global("last2"));
    }
}
