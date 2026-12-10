# Hand-drawn large glyphs

**Status.** Built. TINY and SMALL stay in the kernel. NORMAL and LARGE have hand-drawn
0-9 and A-Z (`art/Glyphs`), which travel with each program, only the glyphs it draws; the
format is in `docs/Bytecode.md`. HUGE is gone. Every figure below is measured on the
built compiler and kernel, except where it says otherwise.

## The census: NORMAL and LARGE

Every Wren BASIC program in the repository, the kernel's own screens, and the BASIC in the
docs. Sizes are `Compiler.Compile` image bytes on the OLED board.

What a program can draw is known when it is compiled:
- Strings are literals only (`TEXT x, y, "text"`), so the compiler knows every character.
  The language has no user input or computed strings.
- `HEX` can draw 0-9 and A-F, `DEC` 0-9 and `-`, `BIN` 0 and 1.
- `Stopwatch` and `FontViewer` pass the font through a SUB parameter; every call passes a
  constant, so the compiler can resolve it.

Fifteen programs use nothing above SMALL and would carry no glyphs: the three LED-board
programs, and Analog, BusSniffer, Cylon, KnightRider, LogicAnalyzer, Pong, QueueDemo,
RotatedHex, SerialDecoder, SevenSegment, Snake.

| Program | NORMAL draws | LARGE draws |
|---|---|---|
| FaultDemo | - | `DEC`: 0-9 (10; only 1-5 in practice) |
| Frequency | `DEC` 0-9, "Hz" (12) | - |
| Latch | `HEX` 0-9 A-F (16) | - |
| LatchTest | `DEC` 0-9 (10) | - |
| LibraryTour | "NORMAL": A L M N O R (6) | "42" (2) |
| OledThing (the board's own) | - | `HEX` 0-9 A-F (16) |
| Stopwatch | `DEC` 0-9 (10) | - |
| Touchstone | 15 words: A-I K-P R-U Y (20) | `HEX` 0-9 A-F, "?" (17) |
| Voltmeter | `DEC` 0-9, "V" (11) | - |
| FontViewer | all of 32-126 (95) | - |
| Kernel splash | "Wren" (4) | - |
| Docs examples | `HEX` (16) | `HEX` (16) |

`DEC`'s `-` is left out of the counts; see "A character not carried".

| Size | Distinct characters, all programs | Typical program | Worst |
|---|---|---|---|
| NORMAL | 32: 0-9, A-I, K-P, R-V, Y, z | 10-12 | Touchstone 20 (FontViewer 95) |
| LARGE | 17: 0-9, A-F, `?` | 16 | Touchstone 17 |

## Compression

Measured on the hand-drawn glyphs, `art/Glyphs/Normal.txt` (10 x 12, strokes 2) and
`art/Glyphs/Large.txt` (15 x 24, strokes 3); the sheet is
[Infographics/Glyphs.png](Infographics/Glyphs.png). Bytes a glyph, over all 36 of each.

| Scheme | NORMAL | LARGE | How it works |
|---|---|---|---|
| Columns of whole bytes (today's format) | 20.0 | 45.0 | 2 or 3 bytes a column |
| Packed bits | 15.0 | 45.0 | No rounding to whole bytes |
| Column repeat | 15.9 | 32.6 | A flag bit a column: same as the last |
| Column repeat, packed | 12.1 | 32.6 | |
| **Run lengths (decided)** | **13.9** | **25.4** | Down each column, left to right, as one stream: lengths of off and on runs in turn, a nibble each (15 = add 15, go on) |
| Column repeat, then run lengths | 12.1 | 20.2 | |

The hand-drawn glyphs come out larger than the stand-ins first measured (JetBrains Mono
Bold scaled, [Infographics/StandIn_Glyphs.png](Infographics/StandIn_Glyphs.png): 11.0 and
21.5), because their strokes are wider and their ink fills the whole box.

Run lengths suit this kernel well. Each run is one vertical stroke, so the decoder draws
it with one `fill16` call (split where it passes the cell's bottom row). That replaces
today's bit-by-bit loop, with fewer calls, so it is faster as well as smaller.
A glyph varies in length, so the index carries a length byte beside each character code.

## TINY and SMALL: compress them too?

No. Measured on the kernel's own tables:

| Font | Today | Packed bits, one stream | Column repeat, packed | Run lengths |
|---|---|---|---|---|
| SMALL, 95 glyphs, 5 x 7 | 475 | 416 | 433 | 739 |
| TINY, 64 glyphs, 3 x 6 | 192 | 144 | 186 | 327 |

- Run lengths make them bigger. At 5 x 7 and 3 x 6 the runs are 1-3 pixels, and a nibble
  per run costs more than the bit itself.
- Packing the bits into one stream saves 107 B in all, at the cost of bit-offset
  arithmetic in `text_char` and slower drawing. The bytes come from the font region, which
  has 357 B spare and nothing else to hold once the large glyphs travel with programs.
  Changing the tables would also rewrite the font blocks on every board.
- Keep TINY and SMALL as they are.

## What a program carries

Hand-drawn glyphs, run-length coded, plus 2 B a glyph (character, length) and 2 B a size
(font, count), and a 0 to end the section. Every program on the OLED board also has the
section's address in its header (2 B). `z` and `?` are not in the set, so Frequency and
Touchstone carry one glyph fewer than the census counts.

| Program | Bytes | NORMAL | LARGE | Extra | Program now | Blocks before, after |
|---|---|---|---|---|---|---|
| LibraryTour | 395 | 6 | 2 | 152 | 547 | 7, 9 |
| LatchTest | 215 | 10 | - | 192 | 407 | 4, 7 |
| Stopwatch | 348 | 10 | - | 192 | 540 | 6, 9 |
| Frequency | 376 | 11 | - | 203 | 579 | 6, 10 |
| Voltmeter | 282 | 11 | - | 205 | 487 | 5, 8 |
| Latch | 34 | 16 | - | 294 | 328 | 1, 6 |
| FaultDemo | 51 | - | 10 | 313 | 364 | 1, 6 |
| OledThing | 509 | - | 16 | 484 | 993 | 8, 16 |
| Touchstone | 1,053 | 20 | 16 | 786 | 1,839 | 17, 29 |
| FontViewer | 507 | 36 | - | 576 | 1,083 | 8, 17 |

- The store is 38 blocks (2,432 B). Typical (median of the nine): +203 B, 4 blocks. Worst:
  Touchstone, +786 B, 29 of 38 blocks, 593 B to spare.
- The glyph section follows the handler table, before the code. Its blocks then keep their
  place across edits, and the store's block matching does not rewrite them.
  No new version byte: a new Wren replaces kernel and programs together.
- The scaled fonts never had tables, so no font flash is freed.

## What the kernel needs

Program offset 3-4 holds the glyph section's address, and the handlers start at offset 5
(3 on the LED board, whose kernel is unchanged). `text_char` hands NORMAL and LARGE to
`glyph_draw`, which finds the character in the section, clears the cell and draws each lit
run with one `fill16`, reading through `read_program`. With no program loaded (the
kernel's own screens) it finds nothing, and the text is scaled SMALL.

| Kernel (OLED board) | Before | With carried glyphs | Change |
|---|---|---|---|
| Code, $8080-$926F (4,592 B) | 3,927 B, 665 free | 4,233 B, 359 free | +306 B (HUGE's 13 B gone) |
| Font region, $9280-$967F (1,024 B) | 667 B (TINY 192, SMALL 475), 357 free | same | 0 |
| Program store | 38 blocks | same | 0 |

Page-0 RAM: it uses 13 of the line-drawing bytes ($69-$75), which text never needs. Wren
24's kernel grows the same way (343 B free).

## A character not carried

Decided: it is drawn from SMALL scaled, as today. So these keep working at no cost: the
kernel's "Wren" splash, `DEC`'s `-` on a negative number, FontViewer's characters outside
the hand-drawn set, and any font the compiler could not resolve.

## The glyph set

Decided: 0-9 and A-Z at both sizes, 72 glyphs, drawn by hand in `art/Glyphs`, revised
after an aesthetic review of all four fonts. Every NORMAL and LARGE character, as the
kernel draws it, is on the Font Reference ([Infographics/Font_Reference.png](Infographics/Font_Reference.png)). Strokes are 2 pixels at NORMAL and 3 at LARGE; corners are cut on a step; 0
has a slash, as SMALL's does. Three characters the census found are not in the set and
fall back to scaled SMALL: `z` in Frequency's "Hz", `?` in Touchstone's LARGE screen, and
the kernel's "Wren".

## Encoding

Decided: plain run lengths. Measured on the hand-drawn glyphs, column repeat on top would
save about 5 B a LARGE glyph (187 B over all 36; about 95 B in OledThing, 120 B in
Touchstone) and 2 B a NORMAL glyph, for about 30-40 B more kernel code (estimate). That is
more than the 3 B measured on the stand-ins when this was decided. The store has room:
Touchstone, the worst case, leaves 593 B free.
