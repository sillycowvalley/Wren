# Hand-drawn large glyphs: a study

**Status.** Investigation only; nothing is built. TINY and SMALL stay in the kernel as
they are. NORMAL and LARGE get hand-drawn glyphs that travel with each program, only the
glyphs it uses. HUGE goes.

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

Measured on stand-in glyphs, since none are hand-drawn yet. JetBrains Mono Bold was scaled into
each box and cut to one bit: NORMAL 10 x 12, LARGE 15 x 24 (strokes 2 and 3 px). Bytes
are per glyph, averaged over the census characters.

The stand-ins beside today's scaled SMALL: [Infographics/StandIn_Glyphs.png](Infographics/StandIn_Glyphs.png).

| Scheme | NORMAL | LARGE | How it works |
|---|---|---|---|
| Columns of whole bytes (today's format) | 20.0 | 45.0 | 2 or 3 bytes a column |
| Packed bits | 15.0 | 45.0 | No rounding to whole bytes |
| Column repeat | 17.9 | 35.5 | A flag bit a column: same as the last |
| Column repeat, packed | 13.6 | 35.5 | |
| **Run lengths (decided)** | **11.3** | **22.8** | Down each column, left to right, as one stream: lengths of off and on runs in turn, a nibble each (15 = add 15, go on) |
| Column repeat, then run lengths | 11.1 | 19.7 | Saves 3 B at LARGE for more decoder code |

Run lengths suit this kernel well. Each run is one vertical stroke, so the decoder draws
it with one `fill16` call (split where it passes the cell's bottom row). That replaces
today's bit-by-bit loop, with fewer calls, so it is faster as well as smaller.
Hand-drawn glyphs have cleaner edges than a scaled font, so their runs should be no worse.
A glyph now varies in length, so the index carries a length byte beside each character code.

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

Glyphs run-length coded, plus 2 B a glyph (code, length) and 2 B a size (font, count):

| Program | Bytes | NORMAL | LARGE | Extra, today's format | Extra, run lengths | Program then | Blocks before, after |
|---|---|---|---|---|---|---|---|
| LibraryTour | 395 | 6 | 2 | 222 | 122 | 517 | 7, 9 |
| LatchTest | 215 | 10 | - | 212 | 153 | 368 | 4, 6 |
| Stopwatch | 348 | 10 | - | 212 | 153 | 501 | 6, 8 |
| Voltmeter | 282 | 11 | - | 233 | 164 | 446 | 5, 7 |
| Frequency | 376 | 12 | - | 254 | 183 | 559 | 6, 9 |
| Latch | 34 | 16 | - | 338 | 233 | 267 | 1, 5 |
| FaultDemo | 51 | - | 10 | 462 | 260 | 311 | 1, 5 |
| OledThing | 509 | - | 16 | 738 | 403 | 912 | 8, 15 |
| Touchstone | 1,053 | 20 | 17 | 1,206 | 671 | 1,724 | 17, 27 |
| FontViewer, 0-9 A-Z | 507 | 36 | - | 758 | 471 | 978 | 8, 16 |

- The store is 38 blocks (2,432 B). Typical (median of the nine): +183 B, 3 blocks. Worst:
  Touchstone, +671 B, 27 of 38 blocks, 708 B to spare.
- The glyph section goes at the start of the image, before the handlers. Its blocks then
  keep their place across edits, and the store's block matching does not rewrite them.
  No new version byte: a new Wren replaces kernel and programs together.
- The scaled fonts never had tables, so no font flash is freed; HUGE going saves 13 B of
  code.

## What the kernel needs

Measured: a first draft of the drawing code was assembled with Wren.Asm into today's OLED
kernel (scratch only, not run). Program offset 3-4 holds the glyph section's address, and the
handlers move from offset 3 to 5, at no cost in code. `text_char` hands NORMAL and LARGE to
the new routine. That routine finds the character and draws its runs with `fill16`,
reading through `read_program`.

| Kernel (OLED board) | Today | With run-length glyphs | Change |
|---|---|---|---|
| Code, $8080-$926F (4,592 B) | 3,927 B, 665 free | 4,186 B, 406 free | +259 B: drawing +272, HUGE gone -13 |
| Font region, $9280-$967F (1,024 B) | 667 B (TINY 192, SMALL 475), 357 free | same | 0 |
| Program store | 38 blocks | same | 0 |

The kernel is the same for every program, so this change applies whichever program is
loaded. The draft is unoptimised, and a tighter one may save some tens of bytes.
Page-0 RAM: it uses 13 of the line-drawing bytes ($69-$75), which text never needs.

## A character not carried

Decided: it is drawn from SMALL scaled, as today. So these keep working at no cost: the
kernel's "Wren" splash, `DEC`'s `-` on a negative number, FontViewer's characters outside
the hand-drawn set, and any font the compiler could not resolve.

## The glyph set

Decided: 0-9 and A-Z at both sizes, 72 glyphs, each drawn by hand. That covers every
character the census found except three, which fall back to scaled SMALL: `z` in
Frequency's "Hz", `?` in Touchstone's LARGE screen, and the kernel's "Wren". The
per-program figures above count `z` and `?` as carried, so Frequency and Touchstone come
out about 13 B and 25 B smaller.

## Encoding

Decided: plain run lengths. Column repeat on top would save about 3 B a LARGE glyph
(117 B over 0-9 and A-Z, about 50 B in a LARGE program) and almost nothing at NORMAL, for
about 30-40 B more kernel code (estimate). The store has room: Touchstone, the worst case,
leaves 708 B free.
