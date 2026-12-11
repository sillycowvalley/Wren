namespace Wren.Script;

/// <summary>
/// Follows each routine's bytecode and counts the values its expressions stack up. The kernel
/// keeps the values on the CPU's own stack and does not check each push and pop: ENTER checks
/// that a routine's locals leave room for MaxExpression values below them, so no routine may
/// stack more, and no instruction may find the stack short.
/// </summary>
public static class StackDepth
{
    /// <summary>The kernel's MAX_EXPR (Vm.inc).</summary>
    public const int MaxExpression = 16;

    /// <summary>The most values each routine stacks, by name; throws ScriptException when one stacks too many.</summary>
    public static Dictionary<string, int> Check(CompiledProgram program)
    {
        var code = program.Image;
        var entries = program.Routines.ToDictionary(r => r.Start);
        var result = new Dictionary<string, int>();
        foreach (var routine in program.Routines)
        {
            int start = routine.Start;
            if (code[start] == Op.Enter) start += 3;
            var depthAt = new Dictionary<int, int> { [start] = 0 };
            var work = new Stack<int>();
            work.Push(start);
            int max = 0;
            while (work.Count > 0)
            {
                int at = work.Pop();
                int depth = depthAt[at];
                while (true)
                {
                    byte op = code[at];
                    int length = Disassembler.Instruction(code, at).Length;
                    var (pops, pushes) = Effect(op, code, at, entries);
                    if (depth < pops) throw Bug(program, at, "finds the stack short");
                    depth += pushes - pops;
                    if (depth > max)
                    {
                        max = depth;
                        if (max > MaxExpression)
                            throw new ScriptException(program.LineAt(at), $"This needs more than {MaxExpression} values at once: split it into smaller expressions");
                    }
                    if (op == Op.Return || op == Op.ReturnValue) break;
                    int next = at + length;
                    int? target = Target(op, code, at);
                    if (target is int t && Follow(program, depthAt, work, t, depth)) { }
                    if (op == Op.Jump || op == Op.JumpLong) break;
                    if (depthAt.TryGetValue(next, out int seen))
                    {
                        if (seen != depth) throw Bug(program, next, "is reached with different stack depths");
                        break;
                    }
                    depthAt[next] = depth;
                    at = next;
                }
            }
            result[routine.Name] = max;
        }
        return result;
    }

    private static bool Follow(CompiledProgram program, Dictionary<int, int> depthAt, Stack<int> work, int target, int depth)
    {
        if (depthAt.TryGetValue(target, out int seen))
        {
            if (seen != depth) throw Bug(program, target, "is reached with different stack depths");
            return false;
        }
        depthAt[target] = depth;
        work.Push(target);
        return true;
    }

    private static ScriptException Bug(CompiledProgram program, int at, string what) =>
        new(program.LineAt(at), $"Wren's compiler made code that {what} at ${at:X4}");

    private static int? Target(byte op, byte[] code, int at) => op switch
    {
        Op.Jump or Op.JumpZero or Op.JumpNotZero => at + 2 + (sbyte)code[at + 1],
        Op.JumpLong or Op.JumpZeroLong or Op.JumpNotZeroLong => (code[at + 1] << 8) | code[at + 2],
        Op.Next => (code[at + 5] << 8) | code[at + 6],
        Op.NextLocalLimit => (code[at + 4] << 8) | code[at + 5],
        _ => null,
    };

    /// <summary>The values an instruction pops, then pushes.</summary>
    private static (int Pops, int Pushes) Effect(byte op, byte[] code, int at, Dictionary<int, RoutineInfo> entries)
    {
        if (op < Op.LoadGlobal) return (0, 1);
        if (op < Op.StoreGlobal) return (0, 1);
        if (op < Op.PushByte) return (1, 0);
        switch (op)
        {
            case Op.PushByte: case Op.PushNegative: case Op.PushWord: case Op.Value:
            case Op.LoadGlobalByte: case Op.LoadLocal:
            case Op.Inputs: case Op.Millis: case Op.Lost:
                return (0, 1);
            case Op.StoreGlobalByte: case Op.StoreLocal: case Op.Drop:
            case Op.JumpZero: case Op.JumpNotZero: case Op.JumpZeroLong: case Op.JumpNotZeroLong:
            case Op.Contrast: case Op.Inverse: case Op.Wait: case Op.Flip: case Op.Pullups: case Op.Leds:
            case Op.ReturnValue:
                return (1, 0);
            case Op.LoadArrayWord: case Op.LoadArrayByte:
            case Op.Not: case Op.Neg:
            case Op.Pin: case Op.Analog: case Op.EeRead: case Op.Rnd: case Op.Abs:
                return (1, 1);
            case Op.StoreArrayWord: case Op.StoreArrayByte: case Op.EeWrite:
                return (2, 0);
            case Op.Min: case Op.Max:
                return (2, 1);
            case Op.Jump: case Op.JumpLong: case Op.Return: case Op.Cls: case Op.Show:
            case Op.Next: case Op.NextLocalLimit:
                return (0, 0);
            case Op.Pixel: case Op.Text: return (3, 0);
            case Op.Invert: case Op.Dec: return (4, 0);
            case Op.Line: case Op.Box: case Op.Fill: case Op.Hex: case Op.Bin: case Op.Bits: return (5, 0);
            case Op.Bar: return (6, 0);
            case Op.Call:
            {
                var callee = entries[(code[at + 1] << 8) | code[at + 2]];
                int parameters = code[callee.Start] == Op.Enter ? code[callee.Start + 1] : 0;
                bool function = Instructions(code, callee).Any(a => code[a] == Op.ReturnValue);
                return (parameters, function ? 1 : 0);
            }
        }
        if (op >= Op.Add && op <= Op.Ge) return (2, 1);
        throw new InvalidOperationException($"No stack effect for opcode ${op:X2}");
    }

    private static IEnumerable<int> Instructions(byte[] code, RoutineInfo routine)
    {
        for (int a = routine.Start; a < routine.End; a += Disassembler.Instruction(code, a).Length) yield return a;
    }
}
