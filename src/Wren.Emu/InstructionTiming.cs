namespace Wren.Emu;

/// <summary>
/// Each instruction's cycles, from the tables in ST's PM0044 (the STM8 CPU programming
/// manual), so the emulated Thing runs at the board's speed. A conditional jump takes one
/// cycle more when it jumps. DIV and DIVW take 2 to 17 cycles by the manual, depending on the
/// operands; Wren counts 17. The manual's counts assume the next instruction is already
/// fetched; the real chip can stall now and then on a jump, which is not modelled.
/// </summary>
public static class InstructionTiming
{
    public const int DivideCycles = 17;

    /// <summary>
    /// The cycles of the instruction with this prefix ($72, $90, $91, $92, or 0 for none) and
    /// opcode, run from pc; pcAfter is where it went, which tells whether a conditional jump jumped.
    /// </summary>
    public static int Cycles(int prefix, int op, int pc, int pcAfter)
    {
        int hi = op >> 4, lo = op & 0xF;

        if (prefix == 0x72)
        {
            if (hi == 0x0) return Conditional(pc, 5, pcAfter, 2);     // BTJT, BTJF
            if (hi == 0x1) return 1;                                   // BSET, BRES
            if (hi == 0x3 || hi == 0x6) return 4;                      // [long.w], ([long.w],X)
            if (hi == 0x4 || hi == 0x5) return 1;                      // (long,X), long
            if (op == 0x8F) return 10;                                 // WFE
            if (hi == 0xC || hi == 0xD) return Indirect(lo);           // [long.w], ([long.w],X)
            return 2;                                                  // ADDW, SUBW with Y or memory
        }
        if (prefix == 0x91 || (prefix == 0x92 && (hi == 0xC || hi == 0xD))) return Indirect(lo);
        if (prefix == 0x92)
        {
            switch (op)
            {
                case 0x8D: return 8;                                   // CALLF [ptr.e]
                case 0xAC: return 6;                                   // JPF [ptr.e]
                case 0xBC: case 0xAF: return 5;                        // LDF A,[ptr.e] (,X)
            }
            return 4;                                                  // [short.w] forms, LDF [ptr.e],A
        }
        if (prefix == 0x90)
        {
            if (hi == 0x1) return 1;                                   // BCPL, BCCM
            if (op == 0x28 || op == 0x29 || op >= 0x2C && op <= 0x2F) return Conditional(pc, 3, pcAfter, 1);
        }

        switch (hi)
        {
            case 0x0: return 1;
            case 0x1: return lo == 0x3 || lo == 0x6 || lo == 0x7 || lo >= 0xC ? 2 : 1;
            case 0x2:
                if (op == 0x20) return 2;                              // JRA
                if (op == 0x21) return 1;                              // JRF
                return Conditional(pc, prefix == 0 ? 2 : 3, pcAfter, 1);
            case 0x3: return op == 0x31 ? 3 : 1;                       // EXG A,long
            case 0x4: return op == 0x42 ? 4 : 1;                       // MUL
            case 0x5:
                switch (op)
                {
                    case 0x51: case 0x52: case 0x55: case 0x5A: case 0x5C: case 0x5E: case 0x5F: return 1;
                }
                return 2;
            case 0x6: return op == 0x62 || op == 0x65 ? DivideCycles : 1;
            case 0x7: return 1;
            case 0x8:
                switch (op)
                {
                    case 0x80: return 11;                              // IRET
                    case 0x81: return 4;                               // RET
                    case 0x82: return 2;                               // INT
                    case 0x83: return 9;                               // TRAP
                    case 0x85: case 0x89: return 2;                    // POPW, PUSHW
                    case 0x87: case 0x8D: return 5;                    // RETF, CALLF
                    case 0x8E: case 0x8F: return 10;                   // HALT, WFI
                }
                return 1;
            case 0x9: return 1;
            default:
                if (op == 0xAF || op == 0xA7) return 1;                // LDF
                if (lo == 0x3 || lo == 0xE || lo == 0xF) return 2;     // CPW, LDW
                if (lo == 0xC) return op == 0xAC ? 2 : 1;              // JPF, JP
                if (lo == 0xD) return op == 0xBD ? 1 : 4;              // LDF ext,A; CALLR, CALL
                return 1;
        }
    }

    private static int Indirect(int lo) => lo switch
    {
        0xC => 5,                   // JP
        0xD => 6,                   // CALL
        0xE or 0xF => 5,            // LDW
        _ => 4,
    };

    private static int Conditional(int pc, int length, int pcAfter, int cycles) =>
        pcAfter == ((pc + length) & 0xFFFFFF) ? cycles : cycles + 1;
}
