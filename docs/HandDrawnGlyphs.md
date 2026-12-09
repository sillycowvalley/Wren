# Hand-drawn large glyphs: a study

**Status.** Investigation only; nothing is built. TINY and SMALL stay as they are. The
question is how NORMAL, LARGE and HUGE get hand-drawn glyphs that travel with each
program (only the glyphs it uses) instead of being SMALL magnified at run time.

## The census

Every Wren BASIC program in the repository (`programs/OledThing`, `programs/LedThing`),
the kernel's own screens, and the BASIC in the docs and tests. Sizes are
`Compiler.Compile` image bytes on the OLED board.

Rules used to count what a program can draw:
- **Strings are literals only** (`TEXT x, y, "text"`): the compiler knows every character
  exactly. No program can draw user input or a computed string; the language has none.
- `HEX` can draw 0-9 and A-F (16) whatever the digit count. `DEC` can draw 0-9 and `-`.
  `BIN` draws 0 and 1.
- The font is an expression. Two programs pass it through a SUB parameter (`Stopwatch.bas`
  `Two(..., font)`, `FontViewer.bas` `Row(..., f)`); every call site passes a constant, so
  the compiler can resolve it by looking at the calls.

### Per program

Programs with nothing above SMALL: all three LED-board programs (no text at all), and
Analog, BusSniffer, Cylon, KnightRider, LogicAnalyzer, Pong, QueueDemo, RotatedHex,
SerialDecoder, SevenSegment, Snake. They would carry no glyphs.

| Program | Bytes | Sizes used | NORMAL draws | LARGE draws | HUGE |
|---|---|---|---|---|---|
| FaultDemo | 51 | TINY, LARGE | - | `DEC n`: 0-9, `-` (in fact only 1-5) - 10 (+`-`) | - |
| Frequency | 376 | TINY, SMALL, NORMAL | `DEC` 0-9, `-`; "Hz" - 12 (+`-`) | - | - |
| Latch | 34 | TINY, NORMAL | `HEX` 0-9 A-F - 16 | - | - |
| LatchTest | 215 | TINY, SMALL, NORMAL | `DEC` 0-9, `-` - 10 (+`-`) | - | - |
| LibraryTour | 395 | TINY, SMALL, NORMAL, LARGE | "NORMAL": A L M N O R - 6 | "42": 2 4 - 2 | - |
| OledThing (the board's own) | 509 | LARGE | - | `HEX` 0-9 A-F - 16 | - |
| Stopwatch | 348 | TINY, NORMAL | `DEC` via `Two`: 0-9, `-` - 10 (+`-`) | - | - |
| Touchstone | 1,053 | SMALL, NORMAL, LARGE | 15 test/state words: A B C D E F G H I K L M N O P R S T U Y - 20 | `HEX` 0-9 A-F and "?" - 17 | - |
| Voltmeter | 282 | TINY, NORMAL | `DEC` 0-9, `-`; "V" - 11 (+`-`) | - | - |
| FontViewer | 507 | TINY, SMALL, NORMAL | all of 32-126 - 95 | - | - |
| Kernel splash | - | NORMAL | "Wren": W e n r - 4 | - | - |
| Docs examples (README, Design.md, Quick Reference) | - | SMALL, NORMAL, LARGE | `HEX` - 16 | `HEX` - 16 | - |

HUGE: no program uses it. Only the Font_Reference test draws it.

### Summary

| Size | Distinct characters, all programs | Typical program | Worst program |
|---|---|---|---|
| NORMAL | 32: 0-9, A-I, K-P, R-V, Y, z (36 with the kernel's "Wren"; 95 with FontViewer) | 10-12 (digits plus a unit letter) | Touchstone 20; FontViewer 95 |
| LARGE | 17: 0-9, A-F, `?` | 16 (hex) | Touchstone 17 |
| HUGE | 0 | - | - |

Nine programs use a size above SMALL; FontViewer is the font tester and draws everything.

## What a glyph costs

Cells stay as today (NORMAL 12 x 16, LARGE 18 x 32, HUGE 36 x 40), so every layout still
lines up. Glyphs are stored as columns, bit 0 the top row, as the kernel's tables are now.

| Size | Ink box (digits, capitals) | Column bytes | Bytes a glyph | With descenders |
|---|---|---|---|---|
| NORMAL | 10 x 12 | 2 | 20 | 20 (10 x 14) |
| LARGE | 15 x 24 | 3 | 45 | 60 (15 x 28) |
| HUGE | 30 x 30 | 4 | 120 | 150 (30 x 35) |

Plus 1 byte a glyph (its character code) and 2 a size (font, count).

**Column-repeat encoding** (one bit a column: "same as the one before"), measured on the
study's 10 x 16 hex master as drawn at LARGE and HUGE (FontSpace mock-ups 11-17): LARGE
17-23 B against 45, HUGE 16-32 B against 120. Those masters are scaled, so they repeat more
than truly hand-drawn curves would; expect about 25-35 B at LARGE and 40-70 B at HUGE
(estimate). At NORMAL it saves nothing (8-22 B against 20).

## How a program carries its glyphs

- The compiler (C#) collects, per size, the characters the program can draw (rules above),
  and takes their bitmaps from a hand-drawn glyph library in Wren.Script.
- They go in a glyph section at the start of the program image, before the handlers, so
  its blocks keep their place across edits and the store's block matching does not rewrite
  them. The program format goes to version 2 (a section length in the header).
- `DEC`'s `-` is not carried: it falls back (below). It looks the same scaled.

## What the kernel needs

- `set_font` for NORMAL, LARGE, HUGE: find that size in the program's glyph section.
- `text_char`: look the character up (a scan of at most about 20 codes); if found, draw its
  columns at scale 1 as vertical runs through `fill16`, clearing the cell as today; if not,
  draw scaled SMALL exactly as today.
- Bytes read through `read_program`, so a glyph may straddle store blocks.
- About 110-140 B of code for raw bitmaps, about 25 B more for column repeat (estimates,
  nothing assembled). The OLED kernel has 673 B of code room.

**A character the program did not carry** is drawn from scaled SMALL, as now. That keeps
the kernel's "Wren" splash, FontViewer's NORMAL row, a negative `DEC` and any font the
compiler could not resolve working unchanged, at no cost.

## Flash

The store is 38 blocks (2,432 B). Extra bytes a program carries, raw bitmaps:

| Program | Glyphs | Extra | Program then | Blocks before, after |
|---|---|---|---|---|
| LatchTest | NORMAL 10 | 212 | 427 | 4, 7 |
| Stopwatch | NORMAL 10 | 212 | 560 | 6, 9 |
| LibraryTour | NORMAL 6, LARGE 2 | 222 | 617 | 7, 10 |
| Voltmeter | NORMAL 11 | 233 | 515 | 5, 9 |
| Frequency | NORMAL 12 | 254 | 630 | 6, 10 |
| Latch | NORMAL 16 | 338 | 372 | 1, 6 |
| FaultDemo | LARGE 10 | 462 | 513 | 1, 9 |
| OledThing | LARGE 16 | 738 | 1,247 | 8, 20 |
| Touchstone | NORMAL 20, LARGE 17 | 1,206 | 2,259 | 17, 36 |
| FontViewer | NORMAL 95 | 1,997 | 2,504 | does not fit |

- Typical (median of the nine): 254 B, 4 blocks. Worst: Touchstone, 1,206 B; it still fits
  with 173 B to spare. FontViewer only fits if it carries the hand-drawn set (not all 95),
  the rest falling back.
- With column repeat, LARGE costs about half: OledThing about 500 B extra, Touchstone about
  950 B (estimates).
- **What dropping the magnified fonts frees: almost nothing.** NORMAL, LARGE and HUGE have
  no tables; they are SMALL drawn at a scale. Only `set_font`'s three scale branches
  (about 25 B of code) could go, and the fallback above wants them kept. The font region
  stays: TINY 192 B + SMALL 475 B, 357 B spare.

## Options

**A. Recommended: per-program glyphs, raw column bitmaps, scaled SMALL as the fallback.**
Kernel about 110-140 B of code, no flash taken from the store or the font region. Typical
program +254 B (4 blocks), OledThing +738 B, Touchstone +1,206 B (fits, 173 B spare).
Simplest kernel and compiler; the glyph library starts with the 32 NORMAL and 17 LARGE
characters the census needs, plus 0-9 A-Z for new programs.

**B. As A, with column-repeat encoding.** About 25 B more kernel code and an offset per
glyph. LARGE roughly halves (OledThing about +500 B, Touchstone about +950 B); NORMAL
unchanged. Worth it only if store room becomes tight; it can follow A as format version 3.

**C. Shared digits in the font region, the rest per program.** NORMAL 0-9 A-F (320 B) fits
the region's 357 spare bytes, so the five NORMAL readout programs carry 0-2 glyphs. LARGE
hex hand-drawn (720 B) does not fit: it needs 6 more font blocks, the store dropping from
38 to 32 (about 16% less upload life). Two places for glyphs, and a kernel install for any
glyph change.

HUGE: no program uses it. Draw it last, if at all; until then it stays scaled.

## Pictures

No new sheet. `docs/Infographics/FontSpace_Mockups.png` already compares magnified with
redrawn glyphs: 16 against 17 (LARGE 8B0D), 12-15 (HUGE), 18 against 19 (NORMAL hex).
