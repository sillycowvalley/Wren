namespace Wren.Script;

/// <summary>
/// Collects bytecode with symbolic labels, then lays it out: jumps start short (2 bytes)
/// and become long (3 bytes) where the target is out of reach, until nothing changes.
/// </summary>
public sealed class CodeBuilder
{
    private abstract record Item;
    private sealed record Bytes(byte[] Data) : Item;
    private sealed record LabelMark(int Label) : Item;
    private sealed record LineMark(int Line) : Item;
    private sealed record JumpTo(byte ShortOp, byte LongOp, int Label) : Item;
    private sealed record CallTo(int Label) : Item;
    private sealed record WordOf(int Label) : Item;
    private sealed record Stop(byte Op) : Item;

    private readonly List<Item> items = new();
    private int labelCount;
    private readonly HashSet<int> entries = new();

    public int NewLabel() => labelCount++;

    public void Mark(int label) => items.Add(new LabelMark(label));

    /// <summary>Marks where a routine starts: code from here runs, whether or not anything calls it.</summary>
    public void MarkEntry(int label)
    {
        entries.Add(label);
        Mark(label);
    }

    /// <summary>Records that the next byte starts a statement on this source line.</summary>
    public void MarkLine(int line) => items.Add(new LineMark(line));

    public void Emit(params byte[] data) => items.Add(new Bytes(data));

    /// <summary>RET or RETV: the code after it, up to a label something jumps to, never runs.</summary>
    public void EmitReturn(byte op)
    {
        if (op is not (Op.Return or Op.ReturnValue)) throw new ArgumentException("Not a return", nameof(op));
        items.Add(new Stop(op));
    }

    /// <summary>Jump (or JZ / JNZ) to a label.</summary>
    public void Jump(byte shortOp, int label)
    {
        byte longOp = shortOp switch
        {
            Op.Jump => Op.JumpLong,
            Op.JumpZero => Op.JumpZeroLong,
            Op.JumpNotZero => Op.JumpNotZeroLong,
            _ => throw new ArgumentException("Not a jump", nameof(shortOp)),
        };
        items.Add(new JumpTo(shortOp, longOp, label));
    }

    public void Call(int label) => items.Add(new CallTo(label));

    /// <summary>A 16-bit address of a label (handler table entries).</summary>
    public void AddressOf(int label) => items.Add(new WordOf(label));

    public sealed record Layout(byte[] Code, int[] LabelAddresses, List<(int Address, int Line)> Lines);

    /// <summary>
    /// Tidies the code before layout, until nothing changes:
    /// a jump to a JMP goes straight to that JMP's target; a JMP to the next instruction
    /// goes; and code after a JMP, RET or RETV that no label leads to (code that never
    /// runs) goes. A jump is never sent past a statement start, so a line breakpoint there
    /// still stops, and a step still stops on every statement it stopped on before.
    /// </summary>
    private void Tidy()
    {
        for (bool changed = true; changed;)
        {
            changed = false;
            var at = new Dictionary<int, int>();
            var used = new HashSet<int>(entries);
            for (int i = 0; i < items.Count; i++)
            {
                switch (items[i])
                {
                    case LabelMark m: at[m.Label] = i; break;
                    case JumpTo j: used.Add(j.Label); break;
                    case CallTo c: used.Add(c.Label); break;
                    case WordOf w: used.Add(w.Label); break;
                }
            }

            // The first item after the label that is code, or -1 when a statement starts first.
            int CodeAt(int label)
            {
                for (int k = at[label] + 1; k < items.Count; k++)
                {
                    if (items[k] is LabelMark) continue;
                    return items[k] is LineMark ? -1 : k;
                }
                return -1;
            }

            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] is not JumpTo j) continue;
                int k = CodeAt(j.Label);
                if (k >= 0 && k != i && items[k] is JumpTo { ShortOp: Op.Jump } next && next.Label != j.Label)
                {
                    items[i] = j with { Label = next.Label };
                    changed = true;
                }
            }
            if (changed) continue;

            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] is JumpTo { ShortOp: Op.Jump } j)
                {
                    // A JMP to the next instruction.
                    int k = i + 1;
                    while (k < items.Count && items[k] is LabelMark or LineMark && !(items[k] is LabelMark l && l.Label == j.Label)) k++;
                    if (k < items.Count && items[k] is LabelMark)
                    {
                        items.RemoveAt(i);
                        changed = true;
                        break;
                    }
                }
                if (items[i] is JumpTo { ShortOp: Op.Jump } or Stop)
                {
                    // What follows, up to a label something leads to, never runs. Labels stay
                    // (a routine's end label marks where it ends).
                    int before = items.Count;
                    for (int k = i + 1; k < items.Count && !(items[k] is LabelMark l && used.Contains(l.Label));)
                    {
                        if (items[k] is LabelMark) k++;
                        else items.RemoveAt(k);
                    }
                    if (items.Count != before)
                    {
                        changed = true;
                        break;
                    }
                }
            }
        }
    }

    public Layout Build()
    {
        Tidy();
        var isLong = new bool[items.Count];
        int[] labels = new int[labelCount];
        int[] addresses = new int[items.Count];

        for (int pass = 0; pass < 100; pass++)
        {
            // Place everything with the current jump sizes.
            int address = 0;
            for (int i = 0; i < items.Count; i++)
            {
                addresses[i] = address;
                switch (items[i])
                {
                    case Bytes b: address += b.Data.Length; break;
                    case LabelMark l: labels[l.Label] = address; break;
                    case JumpTo: address += isLong[i] ? 3 : 2; break;
                    case Stop: address += 1; break;
                    case CallTo: address += 3; break;
                    case WordOf: address += 2; break;
                }
            }
            // Lengthen jumps that cannot reach.
            bool changed = false;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] is JumpTo j && !isLong[i])
                {
                    int offset = labels[j.Label] - (addresses[i] + 2);
                    if (offset < -128 || offset > 127)
                    {
                        isLong[i] = true;
                        changed = true;
                    }
                }
            }
            if (!changed) break;
        }

        var code = new List<byte>();
        var lines = new List<(int, int)>();
        for (int i = 0; i < items.Count; i++)
        {
            switch (items[i])
            {
                case Bytes b:
                    code.AddRange(b.Data);
                    break;
                case LineMark m:
                    if (lines.Count > 0 && lines[^1].Item1 == code.Count) lines[^1] = (code.Count, m.Line);
                    else lines.Add((code.Count, m.Line));
                    break;
                case JumpTo j:
                    if (isLong[i])
                    {
                        code.Add(j.LongOp);
                        code.Add((byte)(labels[j.Label] >> 8));
                        code.Add((byte)labels[j.Label]);
                    }
                    else
                    {
                        code.Add(j.ShortOp);
                        code.Add((byte)(labels[j.Label] - (addresses[i] + 2)));
                    }
                    break;
                case Stop r:
                    code.Add(r.Op);
                    break;
                case CallTo c:
                    code.Add(Op.Call);
                    code.Add((byte)(labels[c.Label] >> 8));
                    code.Add((byte)labels[c.Label]);
                    break;
                case WordOf w:
                    code.Add((byte)(labels[w.Label] >> 8));
                    code.Add((byte)labels[w.Label]);
                    break;
            }
        }
        return new Layout(code.ToArray(), labels, lines);
    }
}
