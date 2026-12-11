namespace Wren.Script;

public enum VariableKind { Integer, IntegerArray, ByteArray }

/// <summary>A global variable: where it lives in the kernel's VARS area.</summary>
public sealed record VariableInfo(string Name, VariableKind Kind, int Offset, int Length);

/// <summary>A SUB, FUNCTION or handler: its code range and its parameters and locals by index.</summary>
public sealed record RoutineInfo(string Name, int Start, int End, IReadOnlyList<string> Locals);

public sealed record ScriptError(int Line, string Message)
{
    public override string ToString() => $"Line {Line}: {Message}";
}

/// <summary>A compiled program: the image to upload, and what the debugger needs.</summary>
public sealed class CompiledProgram
{
    public byte[] Image { get; init; } = Array.Empty<byte>();
    public List<ScriptError> Errors { get; } = new();
    public bool Success => Errors.Count == 0;

    /// <summary>Statement start addresses and their source lines, in address order.</summary>
    public List<(int Address, int Line)> Lines { get; init; } = new();
    public List<VariableInfo> Globals { get; init; } = new();
    public List<RoutineInfo> Routines { get; init; } = new();
    public int DataBytes { get; init; }

    /// <summary>Where the handler table starts: 5 on the OLED board and Wren 24, 3 on the LED board.</summary>
    public int HandlerStart { get; init; } = 3;

    /// <summary>Where the glyph section starts, and its length (0 when the program carries no glyphs).</summary>
    public int GlyphStart { get; init; }
    public int GlyphBytes { get; init; }

    /// <summary>Where the code starts, after the header, the handler table and the glyphs.</summary>
    public int CodeStart { get; init; }

    /// <summary>The glyphs the program carries: font (2 NORMAL, 3 LARGE) and character.</summary>
    public List<(int Font, char Character)> CarriedGlyphs { get; init; } = new();

    /// <summary>64-byte flash blocks the program needs.</summary>
    public int Blocks => (Image.Length + 63) / 64;

    /// <summary>The source line of the statement containing address, or 0.</summary>
    public int LineAt(int address)
    {
        int line = 0;
        foreach (var (a, l) in Lines)
        {
            if (a > address) break;
            line = l;
        }
        return line;
    }

    public RoutineInfo? RoutineAt(int address) => Routines.FirstOrDefault(r => address >= r.Start && address < r.End);
}

/// <summary>Compiles Wren BASIC to bytecode. See docs/Design.md and docs/Bytecode.md.</summary>
public sealed class Compiler
{
    public const int VariableArea = 256;

    private sealed class RoutineSymbol
    {
        public required Routine Syntax { get; init; }
        public int Label { get; init; }
    }

    private sealed class Scope
    {
        public Dictionary<string, int> Locals { get; } = new();
        public List<string> Names { get; } = new();
        public int Parameters { get; init; }
        public string Kind { get; init; } = "ON"; // SUB, FUNCTION or ON
        public int Add(string name)
        {
            int index = Names.Count;
            Names.Add(name);
            Locals[name.ToUpperInvariant()] = index;
            return index;
        }
    }

    private readonly CodeBuilder code = new();
    private readonly Dictionary<string, long> constants = new();
    private readonly Dictionary<string, VariableInfo> globals = new();
    private readonly Dictionary<string, RoutineSymbol> routines = new();
    private readonly Stack<(string Kind, int ExitLabel)> loops = new();
    private Scope scope = new();
    private int hiddenCount;

    private Board board = Board.OledThing;

    /// <summary>Compiles a program for a board: the OLED Thing (and the development board) or the LED Thing.</summary>
    public static CompiledProgram Compile(string source, Board board = Board.OledThing)
    {
        try
        {
            var syntax = Parser.Parse(source, board);
            return new Compiler { board = board }.Generate(syntax);
        }
        catch (ScriptException ex)
        {
            var failed = new CompiledProgram();
            failed.Errors.Add(new ScriptError(ex.Line, ex.Message));
            return failed;
        }
    }

    private static string Key(string name) => name.ToUpperInvariant();

    /// <summary>Refuses a word that belongs to the other board.</summary>
    private void Allowed(string key, int line)
    {
        if (Names.NotOn(key, board) is string why) throw new ScriptException(line, why);
    }

    private CompiledProgram Generate(ProgramSyntax program)
    {
        foreach (var c in program.Constants)
        {
            CheckNewName(c.Name, c.Line);
            constants[Key(c.Name)] = Fold(c.Value) ?? throw new ScriptException(c.Line, $"CONST {c.Name} must be a constant value");
        }

        LayOutGlobals(program);

        foreach (var r in program.Routines)
        {
            CheckNewName(r.Name, r.Line);
            routines[Key(r.Name)] = new RoutineSymbol { Syntax = r, Label = code.NewLabel() };
        }

        // Handler table
        var handlerLabels = new List<(Handler Handler, int Event, int Label)>();
        int everyCount = 0;
        var seen = new HashSet<int>();
        foreach (var h in program.Handlers)
        {
            int ev = h.Event switch
            {
                "START" => Op.EventStart,
                "CHANGE" => Op.EventChange,
                "PINS" => Op.EventPins,
                "LATCH" => Op.EventLatch + h.Pin,
                "PRESS" => Op.EventPress + h.Pin,
                "RELEASE" => Op.EventRelease + h.Pin,
                _ => Op.EventEvery + everyCount++,
            };
            if (everyCount > 4) throw new ScriptException(h.Line, "At most four ON EVERY handlers");
            if (!seen.Add(ev)) throw new ScriptException(h.Line, $"There is already an ON {h.Event} handler{(h.Pin >= 0 ? " for this pin" : "")}");
            handlerLabels.Add((h, ev, code.NewLabel()));
        }

        int dataBytes = globals.Values.Sum(v => v.Kind switch
        {
            VariableKind.Integer => 2,
            VariableKind.IntegerArray => v.Length * 2,
            _ => v.Length,
        });

        // The glyphs the program draws at NORMAL and LARGE (not on the LED board, which has no display).
        bool display = board != Board.LedThing;
        var needs = display ? GlyphNeeds(program) : new Dictionary<int, SortedSet<char>>();
        byte[] glyphs = Glyphs.Section(needs);
        int handlerStart = display ? 5 : 3;
        int tableBytes = handlerLabels.Sum(h => h.Handler.Event switch { "LATCH" => 4, "EVERY" => 5, _ => 3 });
        int glyphStart = glyphs.Length > 0 ? handlerStart + tableBytes : 0;

        code.Emit(1, (byte)dataBytes, (byte)handlerLabels.Count);
        if (display) code.Emit((byte)(glyphStart >> 8), (byte)glyphStart);
        foreach (var (h, ev, label) in handlerLabels)
        {
            code.Emit((byte)ev);
            code.AddressOf(label);
            if (h.Event == "LATCH")
            {
                int settings = h.Edges;
                if (h.QualifierPin >= 0) settings |= 0x04 | (h.QualifierHigh ? 0x08 : 0) | (h.QualifierPin << 4);
                if (IsSoloLatch(h, program.Handlers)) settings |= SoloLatch;
                code.Emit((byte)settings);
            }
            else if (h.Event == "EVERY")
            {
                long interval = Fold(h.Interval!) ?? throw new ScriptException(h.Line, "The EVERY interval must be a constant");
                if (interval is < 1 or > 65535) throw new ScriptException(h.Line, "The EVERY interval must be 1 to 65535 ms");
                code.Emit((byte)(interval >> 8), (byte)interval);
            }
        }

        if (glyphs.Length > 0) code.Emit(glyphs);
        int codeStart = handlerStart + tableBytes + glyphs.Length;

        // Code
        var routineLabels = new List<(string Name, int Start, int End, List<string> Locals)>();
        foreach (var (h, _, label) in handlerLabels)
        {
            int end = code.NewLabel();
            code.MarkEntry(label);
            var names = GenerateBody("ON", 0, h.Body, Array.Empty<string>(), h.Line, h.EndLine);
            code.Mark(end);
            string title = h.Event switch
            {
                "LATCH" or "PRESS" or "RELEASE" => $"ON {h.Event} {Names.PinsFor(board).First(p => p.Value == h.Pin).Key}",
                _ => $"ON {h.Event}",
            };
            routineLabels.Add((title, label, end, names));
        }
        foreach (var r in routines.Values)
        {
            int end = code.NewLabel();
            code.MarkEntry(r.Label);
            var names = GenerateBody(r.Syntax.IsFunction ? "FUNCTION" : "SUB", r.Syntax.Parameters.Count, r.Syntax.Body, r.Syntax.Parameters, r.Syntax.Line, r.Syntax.EndLine);
            code.Mark(end);
            routineLabels.Add((r.Syntax.Name, r.Label, end, names));
        }

        var layout = code.Build();
        var result = new CompiledProgram
        {
            Image = layout.Code,
            Lines = layout.Lines,
            Globals = globals.Values.OrderBy(g => g.Offset).ToList(),
            Routines = routineLabels.Select(r => new RoutineInfo(r.Name, layout.LabelAddresses[r.Start], layout.LabelAddresses[r.End], r.Locals)).ToList(),
            DataBytes = dataBytes,
            HandlerStart = handlerStart,
            GlyphStart = glyphStart,
            GlyphBytes = glyphs.Length,
            CodeStart = codeStart,
            CarriedGlyphs = needs.SelectMany(n => n.Value.Where(c => Glyphs.Has(n.Key, c)).Select(c => (n.Key, c))).ToList(),
        };

        StackDepth.Check(result);

        int storeBlocks = StoreLayout.For(board).Blocks - Kernel.ReservedBlocks(board);   // Wren 24: 26
        if (result.Blocks > storeBlocks)
            result.Errors.Add(new ScriptError(0, $"The program is {layout.Code.Length} bytes; the store holds {storeBlocks * 64}"));
        else if (dataBytes + result.Blocks > VariableArea)
            result.Errors.Add(new ScriptError(0,
                $"The variables need {dataBytes} bytes, but only {VariableArea - result.Blocks} are free beside this program's {result.Blocks} blocks"));
        return result;
    }

    // ---- Glyphs ----

    /// <summary>
    /// The characters the program can draw at NORMAL and LARGE: TEXT's own characters, 0-9
    /// and A-F for HEX, 0-9 for DEC, 0 and 1 for BIN. A font must be a constant, or a SUB's
    /// parameter that every call passes a constant (or a parameter of that kind) to; text in
    /// a font found no other way is drawn from SMALL scaled, as are characters not drawn by
    /// hand (docs/Bytecode.md, Glyphs).
    /// </summary>
    private Dictionary<int, SortedSet<char>> GlyphNeeds(ProgramSyntax program)
    {
        var needs = new Dictionary<int, SortedSet<char>>();
        // Text drawn in a font that is a parameter: (routine, parameter) and its characters.
        var byParameter = new List<(string Routine, int Parameter, string Characters)>();
        // What each call passes for a parameter: a font, or another routine's parameter.
        var passed = new Dictionary<(string, int), List<(long? Font, (string, int)? From)>>();

        void Add(long font, string chars)
        {
            int f = (int)(font & 7) >= 3 ? Glyphs.Large : (int)(font & 7);
            if (f < Glyphs.Normal) return;
            if (!needs.TryGetValue(f, out var set)) needs[f] = set = new SortedSet<char>();
            foreach (char c in chars) set.Add(c);
        }

        void Walk(string? routine, IReadOnlyList<string> parameters, IEnumerable<Stmt> body)
        {
            scope = new Scope();
            foreach (string p in parameters) scope.Add(p);
            int Parameter(Expr e) => e is NameExpr n && routine != null
                ? parameters.Select(Key).ToList().IndexOf(Key(n.Name)) : -1;

            void Call(string name, List<Expr> args)
            {
                string key = Key(name);
                if (!routines.TryGetValue(key, out var target)) return;
                for (int i = 0; i < args.Count && i < target.Syntax.Parameters.Count; i++)
                {
                    if (!passed.TryGetValue((key, i), out var list)) passed[(key, i)] = list = new();
                    int p = Parameter(args[i]);
                    list.Add(p >= 0 ? (null, (Key(routine!), p)) : (Fold(args[i]), null));
                }
            }

            void Expression(Expr e)
            {
                switch (e)
                {
                    case CallExpr c: Call(c.Name, c.Args); c.Args.ForEach(Expression); break;
                    case NameExpr n: Call(n.Name, new List<Expr>()); break;
                    case UnaryExpr u: Expression(u.Operand); break;
                    case BinaryExpr b: Expression(b.Left); Expression(b.Right); break;
                }
            }

            void Statement(Stmt st)
            {
                switch (st)
                {
                    case CallStmt c:
                    {
                        c.Args.ForEach(Expression);
                        string key = Key(c.Name);
                        (int fontArg, string? chars) = key switch
                        {
                            "TEXT" when c.Args.Count >= 3 && c.Args[2] is StringExpr text => (3, text.Value),
                            "HEX" => (4, "0123456789ABCDEF"),
                            "DEC" => (3, "0123456789"),
                            "BIN" => (4, "01"),
                            _ => (-1, null),
                        };
                        if (chars == null) { Call(c.Name, c.Args); break; }
                        if (c.Args.Count <= fontArg) break;             // SMALL, the default
                        Expr font = c.Args[fontArg];
                        int p = Parameter(font);
                        if (p >= 0) byParameter.Add((Key(routine!), p, chars));
                        else if (Fold(font) is long f) Add(f, chars);
                        break;
                    }
                    case AssignStmt a: if (a.Index != null) Expression(a.Index); Expression(a.Value); break;
                    case IfStmt i:
                        foreach (var (condition, branch) in i.Branches) { Expression(condition); branch.ForEach(Statement); }
                        i.Else?.ForEach(Statement);
                        break;
                    case WhileStmt w: Expression(w.Condition); w.Body.ForEach(Statement); break;
                    case ForStmt f:
                        Expression(f.From); Expression(f.To); if (f.Step != null) Expression(f.Step);
                        f.Body.ForEach(Statement);
                        break;
                    case ReturnStmt r: if (r.Value != null) Expression(r.Value); break;
                }
            }

            foreach (var st in body) Statement(st);
        }

        foreach (var h in program.Handlers) Walk(null, Array.Empty<string>(), h.Body);
        foreach (var r in program.Routines) Walk(r.Name, r.Parameters, r.Body);

        // The fonts a parameter can hold; null when some call passes one that is not known.
        var fonts = new Dictionary<(string, int), HashSet<long>?>();
        HashSet<long>? FontsOf((string, int) parameter, HashSet<(string, int)> seen)
        {
            if (fonts.TryGetValue(parameter, out var known)) return known;
            if (!seen.Add(parameter) || !passed.TryGetValue(parameter, out var calls)) return null;
            var set = new HashSet<long>();
            foreach (var (font, from) in calls)
            {
                if (font is long f) set.Add(f);
                else if (from is { } source && FontsOf(source, seen) is { } more) set.UnionWith(more);
                else { set = null; break; }
            }
            return fonts[parameter] = set;
        }
        foreach (var (routine, parameter, chars) in byParameter)
            if (FontsOf((routine, parameter), new HashSet<(string, int)>()) is { } set)
                foreach (long f in set) Add(f, chars);
        scope = new Scope();
        return needs;
    }

    private void CheckNewName(string name, int line)
    {
        string key = Key(name);
        if (constants.ContainsKey(key) || globals.ContainsKey(key) || routines.ContainsKey(key))
            throw new ScriptException(line, $"'{name}' is already defined");
    }

    private void LayOutGlobals(ProgramSyntax program)
    {
        var items = program.Globals.SelectMany(d => d.Items).ToList();
        int offset = 0;
        // Integers first, so the first 16 get one-byte loads and stores.
        foreach (var item in items.Where(i => i.Size == null))
        {
            CheckNewName(item.Name, item.Line);
            globals[Key(item.Name)] = new VariableInfo(item.Name, VariableKind.Integer, offset, 1);
            offset += 2;
        }
        foreach (var item in items.Where(i => i.Size != null && !i.Bytes).Concat(items.Where(i => i.Size != null && i.Bytes)))
        {
            CheckNewName(item.Name, item.Line);
            long size = Fold(item.Size!) ?? throw new ScriptException(item.Line, "An array size must be a constant");
            int max = item.Bytes ? 255 : 127;
            if (size < 1 || size > max) throw new ScriptException(item.Line, $"Array size must be 1 to {max}");
            var kind = item.Bytes ? VariableKind.ByteArray : VariableKind.IntegerArray;
            int bytes = item.Bytes ? (int)size : (int)size * 2;
            if (offset + bytes > VariableArea) throw new ScriptException(item.Line, "The variables do not fit in RAM");
            globals[Key(item.Name)] = new VariableInfo(item.Name, kind, offset, (int)size);
            offset += bytes;
        }
        if (offset > VariableArea) throw new ScriptException(items.LastOrDefault()?.Line ?? 0, "The variables do not fit in RAM");
    }

    // ---- Bodies ----

    private List<string> GenerateBody(string kind, int parameters, List<Stmt> body, IReadOnlyList<string> parameterNames, int line, int endLine = 0)
    {
        scope = new Scope { Parameters = parameters, Kind = kind };
        foreach (string p in parameterNames)
        {
            if (scope.Locals.ContainsKey(Key(p))) throw new ScriptException(line, $"Parameter '{p}' appears twice");
            scope.Add(p);
        }
        DeclareLocals(body);
        int locals = scope.Names.Count - parameters;
        if (kind != "ON" || locals > 0) code.Emit(Op.Enter, (byte)parameters, (byte)locals);

        foreach (var s in body) Statement(s);

        // END ON, END SUB and END FUNCTION are where a step stops last, as Visual Studio stops
        // on a method's closing brace (VB's End Sub).
        if (endLine > 0) code.MarkLine(endLine);
        if (kind == "FUNCTION")
        {
            PushConstant(0);
            code.EmitReturn(Op.ReturnValue);
        }
        else code.EmitReturn(Op.Return);
        return scope.Names.ToList();
    }

    /// <summary>Finds DIMs and FOR loops in a body so ENTER can reserve their locals.</summary>
    private void DeclareLocals(List<Stmt> body)
    {
        foreach (var s in body)
        {
            switch (s)
            {
                case DimStmt d:
                    foreach (var item in d.Items)
                    {
                        if (item.Size != null) throw new ScriptException(item.Line, "Arrays must be declared outside SUBs and handlers");
                        if (Names.IsReserved(item.Name)) throw new ScriptException(item.Line, $"'{item.Name}' is a reserved word");
                        if (scope.Locals.ContainsKey(Key(item.Name))) throw new ScriptException(item.Line, $"'{item.Name}' is already defined here");
                        scope.Add(item.Name);
                    }
                    break;
                case IfStmt i:
                    foreach (var b in i.Branches) DeclareLocals(b.Body);
                    if (i.Else != null) DeclareLocals(i.Else);
                    break;
                case WhileStmt w:
                    DeclareLocals(w.Body);
                    break;
                case ForStmt f:
                    if (Fold(f.To) == null) scope.Add($"(limit {++hiddenCount})");
                    DeclareLocals(f.Body);
                    break;
            }
        }
    }

    // ---- Statements ----

    private void Statement(Stmt s)
    {
        // A WHILE whose test runs at the bottom marks its line there (While).
        if (s is not DimStmt && !(s is WhileStmt ws && Fold(ws.Condition) == null)) code.MarkLine(s.Line);
        switch (s)
        {
            case DimStmt:
                break;
            case AssignStmt a:
                Assign(a);
                break;
            case CallStmt c:
                CallStatement(c);
                break;
            case IfStmt i:
                If(i);
                break;
            case WhileStmt w when Fold(w.Condition) == null:
                While(w);
                break;
            case WhileStmt w:
            {
                int top = code.NewLabel(), exit = code.NewLabel();
                code.Mark(top);
                Condition(w.Condition, exit);
                loops.Push(("WHILE", exit));
                foreach (var b in w.Body) Statement(b);
                loops.Pop();
                code.Jump(Op.Jump, top);
                code.Mark(exit);
                break;
            }
            case ForStmt f:
                For(f);
                break;
            case ExitStmt e:
                Exit(e);
                break;
            case ReturnStmt r:
                Return(r);
                break;
        }
    }

    private void Assign(AssignStmt a)
    {
        string key = Key(a.Name);
        if (a.Index != null)
        {
            if (!globals.TryGetValue(key, out var array) || array.Kind == VariableKind.Integer)
                throw new ScriptException(a.Line, $"'{a.Name}' is not an array");
            Expression(a.Index);
            Expression(a.Value);
            EmitArray(array, store: true);
            return;
        }
        Expression(a.Value);
        Store(a.Name, a.Line);
    }

    private void Store(string name, int line)
    {
        string key = Key(name);
        if (scope.Locals.TryGetValue(key, out int local))
        {
            code.Emit(Op.StoreLocal, (byte)local);
            return;
        }
        if (globals.TryGetValue(key, out var g))
        {
            if (g.Kind != VariableKind.Integer) throw new ScriptException(line, $"'{name}' is an array: use {name}(index) = value");
            int index = g.Offset / 2;
            if (index < 16) code.Emit((byte)(Op.StoreGlobal + index));
            else code.Emit(Op.StoreGlobalByte, (byte)index);
            return;
        }
        if (constants.ContainsKey(key) || Names.IsReserved(name)) throw new ScriptException(line, $"'{name}' cannot be assigned to");
        throw new ScriptException(line, $"'{name}' is not declared: add DIM {name}");
    }

    private void EmitArray(VariableInfo array, bool store)
    {
        byte op = (array.Kind, store) switch
        {
            (VariableKind.IntegerArray, false) => Op.LoadArrayWord,
            (VariableKind.IntegerArray, true) => Op.StoreArrayWord,
            (_, false) => Op.LoadArrayByte,
            _ => Op.StoreArrayByte,
        };
        code.Emit(op, (byte)array.Offset, (byte)array.Length);
    }

    private void CallStatement(CallStmt c)
    {
        string key = Key(c.Name);
        if (Names.Statements.TryGetValue(key, out var builtin))
        {
            Allowed(key, c.Line);
            if (key == "TEXT") { Text(c, builtin); return; }
            BuiltinArguments(builtin, c.Args, c.Line);
            code.Emit(builtin.Opcode);
            return;
        }
        if (routines.TryGetValue(key, out var routine))
        {
            CallRoutine(routine, c.Args, c.Line);
            if (routine.Syntax.IsFunction) code.Emit(Op.Drop);
            return;
        }
        if (Names.Functions.ContainsKey(key)) throw new ScriptException(c.Line, $"{key} gives a value; use it in an expression");
        throw new ScriptException(c.Line, $"Unknown statement or SUB '{c.Name}'");
    }

    private void BuiltinArguments(Builtin b, List<Expr> args, int line)
    {
        if (args.Count < b.MinArgs || args.Count > b.MaxArgs)
        {
            string count = b.MinArgs == b.MaxArgs ? $"{b.MinArgs}" : $"{b.MinArgs} to {b.MaxArgs}";
            throw new ScriptException(line, $"{b.Name} takes {count} argument{(b.MaxArgs == 1 ? "" : "s")}");
        }
        foreach (var a in args) Expression(a);
        for (int i = args.Count; i < b.MaxArgs; i++) PushConstant(b.Defaults[i - b.MinArgs]);
    }

    private void Text(CallStmt c, Builtin b)
    {
        if (c.Args.Count is < 3 or > 4) throw new ScriptException(c.Line, "TEXT takes x, y, \"text\" and an optional font");
        if (c.Args[2] is not StringExpr str) throw new ScriptException(c.Line, "TEXT's third argument must be a string in quotes");
        if (str.Value.Length > 255) throw new ScriptException(c.Line, "The text is too long");
        Expression(c.Args[0]);
        Expression(c.Args[1]);
        if (c.Args.Count == 4) Expression(c.Args[3]);
        else PushConstant(b.Defaults[0]);
        var bytes = new List<byte> { b.Opcode, (byte)str.Value.Length };
        bytes.AddRange(str.Value.Select(ch => ch is >= ' ' and <= '~' ? (byte)ch : (byte)'?'));
        code.Emit(bytes.ToArray());
    }

    private void CallRoutine(RoutineSymbol routine, List<Expr> args, int line)
    {
        int expected = routine.Syntax.Parameters.Count;
        if (args.Count != expected)
            throw new ScriptException(line, $"{routine.Syntax.Name} takes {expected} argument{(expected == 1 ? "" : "s")}");
        foreach (var a in args) Expression(a);
        code.Call(routine.Label);
    }

    private void If(IfStmt i)
    {
        int end = code.NewLabel();
        int branch = 0;
        foreach (var (condition, body) in i.Branches)
        {
            int next = code.NewLabel();
            // An ELSEIF's test is a statement of its own, as Visual Studio stops on an else if.
            if (branch > 0 && i.ElseIfLines is { } lines && branch - 1 < lines.Count) code.MarkLine(lines[branch - 1]);
            branch++;
            Condition(condition, next);
            foreach (var s in body) Statement(s);
            code.Jump(Op.Jump, end);
            code.Mark(next);
        }
        if (i.Else != null)
        {
            foreach (var s in i.Else) Statement(s);
        }
        code.Mark(end);
    }

    /// <summary>Evaluates a condition and jumps to whenFalse if it is 0.</summary>
    private void Condition(Expr condition, int whenFalse)
    {
        if (Fold(condition) is long constant)
        {
            if (constant == 0) code.Jump(Op.Jump, whenFalse);
            return;
        }
        var (value, zeroIsTrue) = Truth(condition);
        Expression(value);
        code.Jump(zeroIsTrue ? Op.JumpNotZero : Op.JumpZero, whenFalse);
    }

    /// <summary>
    /// What a condition tests: a value, and whether it holds when that value is 0 (NOT x,
    /// x = 0) rather than when it is not (x, x &lt;&gt; 0). The compare with 0 is left out.
    /// </summary>
    private (Expr Value, bool ZeroIsTrue) Truth(Expr condition)
    {
        switch (condition)
        {
            case UnaryExpr { Op: "NOT" } not:
                return Flip(Truth(not.Operand));
            case BinaryExpr { Op: "=" or "<>" } b when Fold(b.Right) == 0:
                return b.Op == "=" ? Flip(Truth(b.Left)) : Truth(b.Left);
            case BinaryExpr { Op: "=" or "<>" } b when Fold(b.Left) == 0:
                return b.Op == "=" ? Flip(Truth(b.Right)) : Truth(b.Right);
            default:
                return (condition, false);
        }
    }

    private static (Expr Value, bool ZeroIsTrue) Flip((Expr Value, bool ZeroIsTrue) truth) => (truth.Value, !truth.ZeroIsTrue);

    private void For(ForStmt f)
    {
        long step = 1;
        if (f.Step != null)
        {
            step = Fold(f.Step) ?? throw new ScriptException(f.Line, "STEP must be a constant");
            if (step == 0) throw new ScriptException(f.Line, "STEP cannot be 0");
        }
        Expression(f.From);
        Store(f.Variable, f.Line);

        long? limit = Fold(f.To);
        int limitSlot = -1;
        if (limit == null)
        {
            limitSlot = scope.Names.FindIndex(n => n.StartsWith("(limit") && !usedHidden.Contains(n));
            usedHidden.Add(scope.Names[limitSlot]);
            Expression(f.To);
            code.Emit(Op.StoreLocal, (byte)limitSlot);
        }

        bool certain = limit is long l0 && Fold(f.From) is long from && (step > 0 ? from <= l0 : from >= l0);
        if (step is >= -128 and <= 127 && LoopVariable(f.Variable) is byte v)
        {
            // NEXT steps the variable, tests it and jumps back in one instruction; the loop
            // is entered past a test of its own unless the first pass is certain.
            int top = code.NewLabel(), done = code.NewLabel();
            if (!certain)
            {
                Expression(new NameExpr(f.Line, f.Variable));
                if (limit is long l1) PushConstant(l1);
                else code.Emit(Op.LoadLocal, (byte)limitSlot);
                code.Emit(step > 0 ? Op.Le : Op.Ge);
                code.Jump(Op.JumpZero, done);
            }
            code.Mark(top);
            loops.Push(("FOR", done));
            foreach (var s in f.Body) Statement(s);
            loops.Pop();
            if (limit is long l2) code.Emit(Op.Next, v, (byte)(sbyte)step, (byte)(Wrap(l2) >> 8), (byte)Wrap(l2));
            else code.Emit(Op.NextLocalLimit, v, (byte)(sbyte)step, (byte)limitSlot);
            code.AddressOf(top);
            code.Mark(done);
            return;
        }

        // The test runs at the bottom, after the step, and jumps back while the variable is
        // within the limit; the loop is entered through it unless the first pass is certain.
        int body = code.NewLabel(), test = code.NewLabel(), exit = code.NewLabel();
        if (!certain) code.Jump(Op.Jump, test);
        code.Mark(body);

        loops.Push(("FOR", exit));
        foreach (var s in f.Body) Statement(s);
        loops.Pop();

        Expression(new NameExpr(f.Line, f.Variable));
        AddConstant(step);
        Store(f.Variable, f.Line);
        code.Mark(test);
        Expression(new NameExpr(f.Line, f.Variable));
        if (limit is long l) PushConstant(l);
        else code.Emit(Op.LoadLocal, (byte)limitSlot);
        code.Emit(step > 0 ? Op.Le : Op.Ge);
        code.Jump(Op.JumpNotZero, body);
        code.Mark(exit);
    }

    /// <summary>
    /// WHILE with its test at the bottom: one jump into the test, then each pass ends with
    /// the test jumping back while it holds. The WHILE line is marked on the test, so a
    /// breakpoint there stops before every test, as when the test was at the top.
    /// </summary>
    private void While(WhileStmt w)
    {
        int body = code.NewLabel(), test = code.NewLabel(), exit = code.NewLabel();
        code.Jump(Op.Jump, test);
        code.Mark(body);
        loops.Push(("WHILE", exit));
        foreach (var b in w.Body) Statement(b);
        loops.Pop();
        code.Mark(test);
        code.MarkLine(w.Line);
        ConditionTrue(w.Condition, body);
        code.Mark(exit);
    }

    /// <summary>NEXT's v for a FOR variable: a global's index, or 128 + a local's slot.</summary>
    private byte? LoopVariable(string name)
    {
        string key = Key(name);
        if (scope.Locals.TryGetValue(key, out int local)) return local < 128 ? (byte)(0x80 | local) : null;
        if (globals.TryGetValue(key, out var g) && g.Kind == VariableKind.Integer) return (byte)(g.Offset / 2);
        return null;
    }

    /// <summary>Evaluates a condition and jumps to whenTrue if it is not 0.</summary>
    private void ConditionTrue(Expr condition, int whenTrue)
    {
        var (value, zeroIsTrue) = Truth(condition);
        Expression(value);
        code.Jump(zeroIsTrue ? Op.JumpZero : Op.JumpNotZero, whenTrue);
    }

    private readonly HashSet<string> usedHidden = new();

    private void Exit(ExitStmt e)
    {
        switch (e.What)
        {
            case "FOR":
            case "WHILE":
                foreach (var (kind, label) in loops)
                {
                    if (kind == e.What)
                    {
                        code.Jump(Op.Jump, label);
                        return;
                    }
                }
                throw new ScriptException(e.Line, $"EXIT {e.What} is not inside a {e.What} loop");
            default:
                if (e.What != scope.Kind) throw new ScriptException(e.Line, $"EXIT {e.What} is not inside a {e.What}");
                if (scope.Kind == "FUNCTION")
                {
                    PushConstant(0);
                    code.EmitReturn(Op.ReturnValue);
                }
                else code.EmitReturn(Op.Return);
                return;
        }
    }

    private void Return(ReturnStmt r)
    {
        if (scope.Kind == "FUNCTION")
        {
            if (r.Value == null) throw new ScriptException(r.Line, "RETURN in a FUNCTION needs a value");
            Expression(r.Value);
            code.EmitReturn(Op.ReturnValue);
            return;
        }
        if (r.Value != null) throw new ScriptException(r.Line, "Only a FUNCTION can RETURN a value");
        code.EmitReturn(Op.Return);
    }

    // ---- Expressions ----

    private void Expression(Expr e)
    {
        if (Fold(e) is long constant)
        {
            PushConstant(constant);
            return;
        }
        switch (e)
        {
            case NameExpr n:
                Name(n);
                break;
            case CallExpr c:
                Call(c);
                break;
            case UnaryExpr u:
                Expression(u.Operand);
                code.Emit(u.Op == "NOT" ? Op.Not : Op.Neg);
                break;
            case BinaryExpr b:
                Binary(b);
                break;
            case StringExpr s:
                throw new ScriptException(s.Line, "A string can only be used in TEXT");
            default:
                throw new ScriptException(e.Line, "Cannot compile this expression");
        }
    }

    private void Name(NameExpr n)
    {
        string key = Key(n.Name);
        if (scope.Locals.TryGetValue(key, out int local))
        {
            code.Emit(Op.LoadLocal, (byte)local);
            return;
        }
        if (globals.TryGetValue(key, out var g))
        {
            if (g.Kind != VariableKind.Integer) throw new ScriptException(n.Line, $"'{n.Name}' is an array: use {n.Name}(index)");
            int index = g.Offset / 2;
            if (index < 16) code.Emit((byte)(Op.LoadGlobal + index));
            else code.Emit(Op.LoadGlobalByte, (byte)index);
            return;
        }
        if (Names.Functions.TryGetValue(key, out var f))
        {
            Allowed(key, n.Line);
            if (f.MinArgs > 0) throw new ScriptException(n.Line, $"{f.Name} needs arguments: {f.Name}(...)");
            code.Emit(f.Opcode);
            return;
        }
        if (routines.TryGetValue(key, out var r))
        {
            if (!r.Syntax.IsFunction) throw new ScriptException(n.Line, $"SUB {r.Syntax.Name} does not give a value");
            CallRoutine(r, new List<Expr>(), n.Line);
            return;
        }
        throw new ScriptException(n.Line, $"'{n.Name}' is not declared: add DIM {n.Name}");
    }

    private void Call(CallExpr c)
    {
        string key = Key(c.Name);
        if (globals.TryGetValue(key, out var g) && g.Kind != VariableKind.Integer)
        {
            if (c.Args.Count != 1) throw new ScriptException(c.Line, $"An array element takes one index: {c.Name}(i)");
            Expression(c.Args[0]);
            EmitArray(g, store: false);
            return;
        }
        if (Names.Functions.TryGetValue(key, out var f))
        {
            Allowed(key, c.Line);
            BuiltinArguments(f, c.Args, c.Line);
            code.Emit(f.Opcode);
            return;
        }
        if (routines.TryGetValue(key, out var r))
        {
            if (!r.Syntax.IsFunction) throw new ScriptException(c.Line, $"SUB {r.Syntax.Name} does not give a value");
            CallRoutine(r, c.Args, c.Line);
            return;
        }
        if (Names.Statements.ContainsKey(key)) throw new ScriptException(c.Line, $"{key} is a statement, not a function");
        throw new ScriptException(c.Line, $"Unknown function or array '{c.Name}'");
    }

    /// <summary>
    /// A binary operation, done the cheapest way that gives the same value: x = 0 as NOT x
    /// (NOT is logical), x + c and x - c with a small negative c as the opposite with -c, and
    /// x * 2^k (k 1 to 8) as x SHL k. The variable side is evaluated as before; only a
    /// constant is left out or changed.
    /// </summary>
    private void Binary(BinaryExpr b)
    {
        long? left = Fold(b.Left), right = Fold(b.Right);
        switch (b.Op)
        {
            case "=" when right == 0 || left == 0:
                Expression(right == 0 ? b.Left : b.Right);
                code.Emit(Op.Not);
                return;
            case "+" or "-" when right is long c:
                Expression(b.Left);
                AddConstant(b.Op == "+" ? c : -c);
                return;
            case "*" when PowerOfTwo(right) is int k:
                Expression(b.Left);
                PushConstant(k);
                code.Emit(Op.Shl);
                return;
            case "*" when PowerOfTwo(left) is int k:
                Expression(b.Right);
                PushConstant(k);
                code.Emit(Op.Shl);
                return;
        }
        Expression(b.Left);
        Expression(b.Right);
        code.Emit(BinaryOp(b.Op));
    }

    /// <summary>k when value is 2^k with k 1 to 8 (where SHL is quicker than MUL), else null.</summary>
    private static int? PowerOfTwo(long? value)
    {
        for (int k = 1; k <= 8; k++) if (value == 1 << k) return k;
        return null;
    }

    /// <summary>
    /// Adds a constant to the value on the stack: nothing for 0, SUB -c for a negative c down
    /// to -255 (PUSH -c is never longer than PUSH c, and a byte shorter down to -15), else ADD c.
    /// </summary>
    private void AddConstant(long value)
    {
        short v = Wrap(value);
        if (v == 0) return;
        if (v is < 0 and >= -255)
        {
            PushConstant(-v);
            code.Emit(Op.Sub);
        }
        else
        {
            PushConstant(v);
            code.Emit(Op.Add);
        }
    }

    private static byte BinaryOp(string op) => op switch
    {
        "+" => Op.Add,
        "-" => Op.Sub,
        "*" => Op.Mul,
        "/" => Op.Div,
        "MOD" => Op.Mod,
        "AND" => Op.And,
        "OR" => Op.Or,
        "XOR" => Op.Xor,
        "SHL" => Op.Shl,
        "SHR" => Op.Shr,
        "=" => Op.Eq,
        "<>" => Op.Ne,
        "<" => Op.Lt,
        "<=" => Op.Le,
        ">" => Op.Gt,
        _ => Op.Ge,
    };

    private void PushConstant(long value)
    {
        short v = Wrap(value);
        if (v is >= 0 and <= 15) code.Emit((byte)(Op.PushSmall + v));
        else if (v is >= 16 and <= 255) code.Emit(Op.PushByte, (byte)v);
        else if (v is >= -256 and <= -1) code.Emit(Op.PushNegative, (byte)(v + 256));
        else code.Emit(Op.PushWord, (byte)(v >> 8), (byte)v);
    }

    private static short Wrap(long value) => unchecked((short)value);

    /// <summary>The value of a constant expression, or null when it depends on run time.</summary>
    private long? Fold(Expr e)
    {
        switch (e)
        {
            case NumberExpr n:
                if (n.Value > 65535) throw new ScriptException(n.Line, $"{n.Value} is too large: numbers are 16-bit");
                return Wrap(n.Value);
            case NameExpr name:
            {
                string key = Key(name.Name);
                if (scope.Locals.ContainsKey(key) || globals.ContainsKey(key)) return null;
                if (constants.TryGetValue(key, out long c)) return c;
                if (Names.Constants.TryGetValue(key, out long k))
                {
                    Allowed(key, name.Line);
                    return k;
                }
                return null;
            }
            case UnaryExpr u:
            {
                if (Fold(u.Operand) is not long v) return null;
                return u.Op == "NOT" ? (v == 0 ? -1 : 0) : Wrap(-v);
            }
            case BinaryExpr b:
            {
                if (Fold(b.Left) is not long l || Fold(b.Right) is not long r) return null;
                short a = Wrap(l), c = Wrap(r);
                return b.Op switch
                {
                    "+" => Wrap(a + c),
                    "-" => Wrap(a - c),
                    "*" => Wrap(a * c),
                    "/" => c == 0 ? throw new ScriptException(b.Line, "Division by zero") : Wrap(a / c),
                    "MOD" => c == 0 ? throw new ScriptException(b.Line, "Division by zero") : Wrap(a % c),
                    "AND" => a & c,
                    "OR" => a | c,
                    "XOR" => a ^ c,
                    "SHL" => Wrap(a << (c & 15)),
                    "SHR" => Wrap((ushort)a >> (c & 15)),
                    "=" => a == c ? -1 : 0,
                    "<>" => a != c ? -1 : 0,
                    "<" => a < c ? -1 : 0,
                    "<=" => a <= c ? -1 : 0,
                    ">" => a > c ? -1 : 0,
                    _ => a >= c ? -1 : 0,
                };
            }
            default:
                return null;
        }
    }

    /// <summary>LATCH settings bit 7: port D's interrupt is this LATCH's edge (docs/Bytecode.md).</summary>
    public const int SoloLatch = 0x80;

    /// <summary>
    /// A LATCH the kernel can take from port D's interrupt alone, without reading the pins
    /// back, so a pulse of any length is caught: on PD2 or PD3, the only LATCH on port D,
    /// one edge, no qualifier.
    /// </summary>
    private static bool IsSoloLatch(Handler h, IEnumerable<Handler> handlers) =>
        h.Event == "LATCH" && h.Pin is PinPd2 or PinPd3 && h.Edges is 1 or 2 && h.QualifierPin < 0
        && handlers.Count(o => o.Event == "LATCH" && o.Pin is PinPd2 or PinPd3) == 1;

    private const int PinPd2 = 3, PinPd3 = 4;
}
