using Wren.Emu;
using Xunit;

namespace Wren.Script.Tests;

/// <summary>
/// The VM reads the program through a window of blocks that sit in a row in flash
/// (vm_fetch in Vm.inc). A program's blocks can be anywhere in the store and in any order,
/// so these run programs laid out in a row, backwards and scattered, with loops, calls and
/// jumps that cross blocks both ways and land on every byte of a block.
/// </summary>
public class FetchWindowTests
{
    /// <summary>Store blocks in the order a program takes them: some in a row, some backwards, some apart.</summary>
    public static readonly int[][] Orders =
    {
        Enumerable.Range(0, 12).ToArray(),                          // in a row, as on a new Thing
        Enumerable.Range(0, 12).Select(i => 37 - i).ToArray(),      // in a row backwards
        new[] { 20, 21, 22, 5, 6, 30, 2, 3, 4, 37, 10, 11 },        // runs of neighbours, out of order
        Enumerable.Range(0, 12).Select(i => 36 - 3 * i).ToArray(),  // none neighbours, backwards
    };

    /// <summary>An upload whose blocks land in order: the blocks before it in the list wear least.</summary>
    private static StoreLayout.Upload Upload(StoreLayout layout, byte[] image, int[] order)
    {
        var fat = layout.Empty();
        for (int b = 0; b < layout.Blocks; b++) fat[layout.CountsOffset + b] = 200;
        for (int i = 0; i < order.Length; i++) fat[layout.CountsOffset + order[i]] = (byte)i;
        var upload = layout.Plan(fat, image);
        int blocks = (image.Length + 63) / 64;
        Assert.Equal(order.Take(blocks), layout.ProgramBlocks(upload.Fat));
        return upload;
    }

    /// <summary>Runs a program from an upload on an OLED or LED Thing; returns its globals and the fault.</summary>
    private static (Func<string, short> Global, int Fault, Stm8Device Mcu) RunUpload(Board board, CompiledProgram program, StoreLayout.Upload upload, double seconds)
    {
        Stm8Device mcu;
        Kernel kernel;
        if (board == Board.LedThing)
        {
            kernel = LedKernel.Value;
            var thing = new LedThing();
            mcu = thing.Mcu;
            mcu.Load(kernel.Image.Bytes);
            mcu.Load(upload.Bytes());
            thing.PowerOn();
        }
        else
        {
            kernel = Run.Kernel;
            var thing = new OledThing();
            mcu = thing.Mcu;
            mcu.Load(kernel.Image.Bytes);
            mcu.Load(upload.Bytes());
            thing.PowerOn();
        }
        mcu.Run(seconds);
        Assert.Null(mcu.Cpu.Fault);
        int vars = kernel.Symbol("VARS");
        short Global(string name)
        {
            var v = program.Globals.Single(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            return (short)((mcu.Read(vars + v.Offset) << 8) | mcu.Read(vars + v.Offset + 1));
        }
        return (Global, mcu.Read(kernel.Symbol("vm_fault")), mcu);
    }

    private static readonly Lazy<Kernel> LedKernel = new(() =>
        Kernel.Assemble(Path.Combine(AppContext.BaseDirectory, "firmware"), Board.LedThing));

    private static CompiledProgram Compile(string source, Board board)
    {
        var program = Compiler.Compile(source, board);
        Assert.True(program.Success, string.Join("\n", program.Errors));
        return program;
    }

    private static string Pad(int lines, string indent) =>
        string.Concat(Enumerable.Range(0, lines).Select(_ => $"{indent}u = u + 1000\n"));

    /// <summary>
    /// A loop that calls a SUB and a FUNCTION, each with a loop or padding of its own, padded so
    /// the loops, calls and returns cross blocks, with long jumps where a loop is long; and a
    /// timer interrupting all the while.
    /// </summary>
    private static string CallsAndLoops(int padA, int padB, int padMain) =>
        "DIM s, t, u, c, done\n" +
        "ON EVERY 1 MS\n  c = c + 1\nEND ON\n" +
        "ON START\n  DIM i\n  FOR i = 1 TO 20\n    A i\n    t = t + B(i)\n" + Pad(padMain, "    ") + "  NEXT\n  done = 1\nEND ON\n" +
        "SUB A(x)\n  DIM k\n  FOR k = 1 TO 3\n    s = s + x * k\n" + Pad(padA, "    ") + "  NEXT\nEND SUB\n" +
        "FUNCTION B(y)\n" + Pad(padB, "  ") + "  RETURN y * 2 + 1\nEND FUNCTION\n";

    [Theory]
    [InlineData(10, 10, 10)]
    [InlineData(25, 3, 40)]
    [InlineData(0, 45, 7)]
    public void LoopsAndCallsRunTheSameWhereverTheBlocksAre(int padA, int padB, int padMain)
    {
        var program = Compile(CallsAndLoops(padA, padB, padMain), Board.OledThing);
        Assert.InRange(program.Blocks, 4, 12);
        foreach (var order in Orders)
        {
            var (global, fault, _) = RunUpload(Board.OledThing, program, Upload(StoreLayout.Version3, program.Image, order), 0.3);
            string where = $"blocks {string.Join(" ", order.Take(program.Blocks))}";
            Assert.True(fault == 0, $"ERR {fault}, {where}");
            Assert.True(global("done") == 1, where);
            Assert.True(global("s") == 6 * 210, where);                     // i * k for i 1-20, k 1-3
            Assert.True(global("t") == 440, where);                         // 2i + 1 for i 1-20
            Assert.True(global("u") == (short)(1000 * 20 * (3 * padA + padB + padMain)), where);
            Assert.True(global("c") > 100, where);                          // the timer ran throughout
        }
    }

    /// <summary>
    /// p bytes of statements before the loops: as p goes from 0 to 65, the loops' starts, the
    /// call's target, the jumps' operands and the program's end move over every byte of a
    /// block, one of them the program ending at a block's last byte.
    /// </summary>
    private static string Shifted(int p)
    {
        var prefix = new System.Text.StringBuilder();
        int threes = p % 2 == 1 ? 1 : 0;                                    // u = 100: 3 bytes; u = 1: 2 bytes
        for (int i = 0; i < threes; i++) prefix.Append("  u = 100\n");
        for (int i = 0; i < (p - 3 * threes) / 2; i++) prefix.Append("  u = 1\n");
        return "DIM s, t, u, w, x, done\n" +
            "ON START\n" + prefix +
            "  DIM i\n  FOR i = 1 TO 30\n    s = s + Twice(i)\n    t = t + 1000\n  NEXT\n" +
            "  WHILE w < 40\n    w = w + 3\n  WEND\n  done = 1\nEND ON\n" +
            "FUNCTION Twice(v)\n" + string.Concat(Enumerable.Range(0, 12).Select(_ => "  x = x + 1000\n")) + "  RETURN v + v\nEND FUNCTION\n";
    }

    [Theory]
    [InlineData(Board.OledThing)]
    [InlineData(Board.LedThing)]
    public void JumpsLandOnEveryByteOfABlock(Board board)
    {
        var layout = StoreLayout.For(board);
        int[] order = { 9, 2, 30, 31, 14 };
        int baseLength = Compile(Shifted(0), board).Image.Length;
        bool endedAtABlockEnd = false;
        for (int p = 0; p <= 65; p++)
        {
            if (p == 1) continue;                                           // 65 is that byte
            var program = Compile(Shifted(p), board);
            Assert.Equal(baseLength + p, program.Image.Length);
            Assert.InRange(program.Blocks, 3, order.Length);
            endedAtABlockEnd |= program.Image.Length % 64 == 0;
            var (global, fault, _) = RunUpload(board, program, Upload(layout, program.Image, order), 0.05);
            Assert.True(fault == 0, $"ERR {fault} with {p} bytes before the loops");
            Assert.True(global("done") == 1, $"{p} bytes before the loops");
            Assert.True(global("s") == 930 && global("t") == 30000 && global("w") == 42 && global("x") == unchecked((short)(30 * 12 * 1000)),
                $"{p} bytes before the loops: s {global("s")}, t {global("t")}, w {global("w")}, x {global("x")}");
        }
        Assert.True(endedAtABlockEnd);
    }

    /// <summary>A hand-made program: the header with one START handler at 8, then code.</summary>
    private static CompiledProgram Handmade(params byte[] code) =>
        new() { Image = new byte[] { 1, 2, 1, 0, 0, Op.EventStart, 0, 8 }.Concat(code).ToArray() };

    [Theory]
    [InlineData(new byte[] { Op.PushSmall + 1, Op.Drop }, 7, 10)]                              // runs off the end
    [InlineData(new byte[] { Op.JumpLong, 0, 11 }, 7, 11)]                                     // jumps to the end
    [InlineData(new byte[] { Op.Jump, 0xF0 }, 7, 0xFFFA)]                                      // jumps before the start
    [InlineData(new byte[] { Op.JumpLong, 0, 12, 0xFF, Op.Return }, 0, 13)]                     // to the last byte: fine
    [InlineData(new byte[] { 0xFF }, 6, 9)]                                                    // no such opcode
    [InlineData(new byte[] { Op.Leds }, 6, 9)]                                                 // the LED board's only
    public void FaultsKeepTheirNumbersAndAddresses(byte[] code, int fault, int vpc)
    {
        var program = Handmade(code);
        foreach (var order in Orders.Take(2))
        {
            var (_, got, mcu) = RunUpload(Board.OledThing, program, Upload(StoreLayout.Version3, program.Image, order), 0.05);
            Assert.Equal(fault, got);
            // A fault leaves its address in vpc; a handler that ran to its end leaves vip past its RET.
            int vpcAddress = Run.Kernel.Symbol("vpc");
            int at = fault == 0 ? new ProgramView(Run.Kernel).Vpc(mcu.Read) : (mcu.Read(vpcAddress) << 8) | mcu.Read(vpcAddress + 1);
            Assert.Equal(vpc, at);
        }
    }

    [Fact]
    public void NextAtEveryPlaceAcrossABlock()
    {
        // FOR loops whose NEXT falls at each byte of a block boundary in turn: a global with a
        // constant limit, a local with a limit held in a local, counting down by 3, and a STEP
        // too large for NEXT (the separate test and step).
        for (int pad = 0; pad < 70; pad++)
        {
            string padding = string.Concat(Enumerable.Repeat("  v = 0\n", pad / 2)) + (pad % 2 == 1 ? "  v = 20\n" : "");
            var source = "DIM a, b, c, d, v, g\nON START\n  DIM i, n\n  n = 7\n" + padding +
                "  FOR g = 1 TO 10\n    a = a + g\n  NEXT\n" +
                "  FOR i = n TO n * 3\n    b = b + i\n  NEXT\n" +
                "  FOR i = 20 TO -5 STEP -3\n    c = c + i\n  NEXT\n" +
                "  FOR i = 0 TO 1000 STEP 300\n    d = d + i\n  NEXT\n" +
                "END ON\n";
            var program = Compile(source, Board.OledThing);
            foreach (var order in Orders.Take(2))
            {
                var (global, fault, _) = RunUpload(Board.OledThing, program, Upload(StoreLayout.Version3, program.Image, order), 0.05);
                Assert.Equal(0, fault);
                Assert.Equal(55, global("a"));
                Assert.Equal(Enumerable.Range(7, 15).Sum(), global("b"));
                Assert.Equal(20 + 17 + 14 + 11 + 8 + 5 + 2 - 1 - 4, global("c"));
                Assert.Equal(0 + 300 + 600 + 900, global("d"));
                Assert.Equal(11, global("g"));
            }
        }
    }

    [Fact]
    public void ConditionalJumpsTakenAndNotAcrossBlocks()
    {
        // Every conditional jump, taken and not, with both its targets in other blocks.
        var source = "DIM a, b, c, d, u\nON START\n  DIM i\n  FOR i = -2 TO 2\n" +
            "    IF i THEN\n" + Pad(12, "      ") + "      a = a + 1\n    END IF\n" +
            "    IF NOT i THEN\n" + Pad(12, "      ") + "      b = b + 1\n    END IF\n" +
            "    IF i = 0 THEN c = c + 1\n" +
            "    IF i <> 0 THEN d = d + 1\n" +
            "  NEXT\nEND ON\n";
        var program = Compile(source, Board.OledThing);
        foreach (var order in Orders)
        {
            var (global, fault, _) = RunUpload(Board.OledThing, program, Upload(StoreLayout.Version3, program.Image, order), 0.05);
            Assert.Equal(0, fault);
            Assert.Equal(4, global("a"));
            Assert.Equal(1, global("b"));
            Assert.Equal(1, global("c"));
            Assert.Equal(4, global("d"));
            Assert.Equal(unchecked((short)(1000 * 12 * 5)), global("u"));
        }
    }
}
