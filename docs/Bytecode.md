# Wren bytecode

The format shared by the compiler (Wren.Script) and the kernel's VM
(`firmware/kernel/Vm.inc`). Values are 16-bit; words in the code are high byte first.
Truth: comparisons give -1 (true) or 0 (false); `IF` and `WHILE` treat any non-zero
value as true. `NOT` is logical (0 becomes -1, anything else 0).

## Program image

The program's bytes, at program address 0 upwards. The FAT maps each 64 bytes to a
flash block.

| Offset | Bytes | Contents |
|---|---|---|
| 0 | 1 | Format version: 1 |
| 1 | 1 | Bytes of variable RAM the program uses (globals and arrays). Variables and the block map share 256 bytes, so this is at most 256 minus the program's blocks |
| 2 | 1 | Number of handlers, N |
| 3 | 2 | OLED board and Wren 24 only: the glyph section's address, 0 for none |
| 5 (3 on the LED board) | 3 each | N handlers: event number, then code address. `LATCH` handlers have 1 more byte, the LATCH settings; `EVERY` handlers have 2 more: the interval in ms |
| ... | | The glyph section, if any |
| ... | | Code |

LATCH settings: bit 0 falling edge, bit 1 rising edge, bit 2 a qualifier is used,
bit 3 the qualifier's level (1 high), bits 4-6 the qualifier pin, bit 7 solo: the only
LATCH on PD2 or PD3, with one edge and no qualifier. The kernel sets port D's
interrupt to a solo LATCH's edge and fires it from that interrupt alone, without
reading the pins back, so a strobe of any length is caught.

Event numbers: 0 START, 1 CHANGE, 2 PINS, 3-7 LATCH, 8-12 PRESS, 13-17 RELEASE
(pins PA1, PA2, PA3, PD2, PD3 in that order), 18-21 EVERY (first to fourth).

### Glyphs

A program carries the hand-drawn NORMAL and LARGE glyphs (all 94 characters from `!` to
`~`, in `art/Glyphs`) for the characters it can draw at those sizes: `TEXT`'s own
characters, 0-9 and A-F for `HEX`, 0-9 for `DEC`, 0 and 1 for `BIN`. The font must be a
constant, or a SUB parameter that every call passes a constant to. Text in a font the
compiler cannot tell is drawn from SMALL scaled, 2x for NORMAL and 3x across by 4x down
for LARGE, as is a `DEC`'s `-`, which is not carried. The section sits after the handler table, so an edit to the code
leaves its blocks where they are.

| Bytes | Contents |
|---|---|
| 1 | Font: 2 NORMAL, 3 LARGE; 0 ends the section |
| 1 | Glyphs that follow, for this font |
| 1 each | The glyph's character |
| 1 each | Length of its data; bit 7 set when the glyph reaches below the baseline |
| ... | Its data |

A glyph's data is its ink, 10 x 12 for NORMAL or 15 x 24 for LARGE, at the top left of
its cell (12 x 16 or 18 x 32); a glyph that reaches below the baseline (g j p q y , ; _)
takes the cell's whole height, 10 x 16 or 15 x 32. Column by column from the left, each
from the top, as the lengths of dark and lit runs in turn, starting with dark. Each length
is a nibble, high nibble first; 15 adds 15 and the next nibble goes on. The kernel clears
the whole cell, then draws each lit run with one fill.

The kernel has a glyph section of its own, `KernelGlyphs.inc` in its font tables: "Wren"
in NORMAL, for the start screen it shows when there is no program.

## The FAT (EEPROM)

The program store runs to the end of flash: on the OLED board the last 38 blocks,
$9680-$9FFF (FAT version 3), above its font tables at $9280-$967F; on the LED board the
last 54, $9280-$9FFF (FAT version 2). Block n is at the store address + 64 n.

| Address | Bytes | Contents (version 3, the OLED board) |
|---|---|---|
| $4000 | 1 | FAT version: 3 |
| $4001 | 1 | First block of the program (0-37), $FF for none |
| $4002 | 2 | Program length in bytes |
| $4004 | 2 | CRC-16/CCITT (start $FFFF, polynomial $1021) of the program |
| $4006 | 2 | Upload count |
| $4008 | 38 | Next block for each block (0-37), $FE last, $FF free, $FD the kernel's (Wren 24: blocks 0-11) |
| $402E | 38 | Times each block has been written |
| $4054 | 1 | Kernel installs, counted by Wren (stops at 255) |
| $4055 | 43 | Program settings on a 128-byte EEPROM (`EEREAD`, `EEWRITE`, n = 0-42) |

Version 2 (the LED board) has the same header, then 54 next-block bytes at $4008 (0-53),
54 write counts at $403E, no install count, and 12 setting bytes at $4074 (n = 0-11).

On a board with a 640-byte EEPROM the program settings are $4080-$427F instead (n =
0-511); the kernel's info block says which. Install kernel brings an older table up to
date: version 1 (the 47-block store at $9440, 26 setting bytes from $4066) is read as
version 2 with the program in place (old block n is block n + 7); on the OLED board
version 2 becomes version 3 (old block n + 16 is block n, the program is planned again on
the new store, and the 12 setting bytes move to $4055).

The kernel image also sets the UBC option byte to the blocks below the store (90 on the
OLED board, 74 on the LED board), so firmware can never write the kernel, its info block
or the fonts; only a SWIM programmer can.

Wren 24's kernel has the OLED board's fonts and store (FAT version 3), and keeps its
serial code (`Serial.inc`) in the store's first 12 blocks, $9680-$997F: its FAT marks
them $FD, never free, so programs get the other 26 blocks (1,664 bytes), and its UBC
option byte is 102 blocks ($8000-$997F). Only a Wren that knows FAT version 3 uploads to
it, and every such Wren plans around the $FD blocks.

## The kernel info block

Sixteen bytes at $9270, the end of block 73 on both boards, which Wren reads on Connect.
Wren fills in bytes 11-15 for each Thing as it installs the kernel, after checking the
Thing's EEPROM.

| Offset | Bytes | Contents |
|---|---|---|
| 0 | 4 | "WREN" |
| 4 | 1 | The block's format: 1 |
| 5 | 1 | Kernel version: 8 on the OLED board and Wren 24, 5 on the LED board. Wren uploads only to the version it builds (`KernelInfo.CurrentVersion`); any other is offered Install kernel |
| 6 | 1 | Board: 1 the OLED board, 2 the LED board, 3 Wren 24 |
| 7 | 1 | FAT version: 3 or 2 |
| 8 | 2 | Program store address: $9680 or $9280 |
| 10 | 1 | Program store blocks: 38 or 54 |
| 11 | 1 | The board's EEPROM in 64-byte units: 2 (128 bytes) or 10 (640) |
| 12 | 2 | Where the program settings start in EEPROM: $4055 (LED board $4074) or $4080 |
| 14 | 2 | How many setting bytes there are: 43 (LED board 12) or 512 |

## Opcodes

Stack effects are written before -- after; the top of the stack is on the right.

| Code | Name | Operands | Effect |
|---|---|---|---|
| $00-$0F | PUSHS n | | -- n |
| $10-$1F | LOADG n | | -- global n (n < 16) |
| $20-$2F | STOREG n | | v -- |
| $30 | PUSHB | b | -- b (0-255) |
| $31 | PUSHN | b | -- b-256 (-256 to -1) |
| $32 | PUSHW | w | -- w |
| $33 | VALUE | | -- the event's value |
| $34 | LOADGB | i | -- global i |
| $35 | STOREGB | i | v -- |
| $36 | LOADL | i | -- parameter or local i |
| $37 | STOREL | i | v -- |
| $38 | LOADAW | base, n | i -- word array element (i < n) |
| $39 | STOREAW | base, n | i v -- |
| $3A | LOADAB | base, n | i -- byte array element |
| $3B | STOREAB | base, n | i v -- |
| $3C-$47 | ADD SUB MUL DIV MOD AND OR XOR NOT NEG SHL SHR | | a b -- r (NOT, NEG: a -- r). DIV and MOD truncate toward 0; SHR is logical |
| $48-$4D | EQ NE LT LE GT GE | | a b -- -1 or 0 (signed) |
| $4E | DROP | | v -- |
| $4F-$51 | JMP JZ JNZ | rel8 | jump relative to the next instruction; JZ/JNZ pop |
| $52-$54 | JMPW JZW JNZW | addr16 | jump to a program address |
| $55 | CALL | addr16 | call a SUB or FUNCTION |
| $56 | ENTER | params, locals | start of a SUB or FUNCTION |
| $57 | RET | | end of a SUB or handler |
| $58 | RETV | | v -- : return from a FUNCTION with v |
| $59 | CLS | | -- |
| $5A | SHOW | | -- |
| $5B | PIXEL | | x y c -- |
| $5C | LINE | | x1 y1 x2 y2 c -- |
| $5D | BOX | | x y w h c -- |
| $5E | FILL | | x y w h c -- |
| $5F | INVERT | | x y w h -- |
| $60 | CONTRAST | | n -- |
| $61 | INVERSE | | f -- |
| $62 | TEXT | length, bytes | x y font -- |
| $63 | HEX | | x y v digits font -- |
| $64 | DEC | | x y v font -- |
| $65 | BIN | | x y v bits font -- |
| $66 | BITS | | x y w h v -- |
| $67 | BAR | | x y w h v max -- |
| $68 | WAIT | | ms -- |
| $69 | EEWRITE | | n v -- |
| $6A | INPUTS | | -- b0-b7 |
| $6B | PIN | | p -- 1 or 0 |
| $6C | ANALOG | | p -- 0-1023 |
| $6D | MILLIS | | -- ms |
| $6E | EEREAD | | n -- v |
| $6F | RND | | n -- 0 to n-1 |
| $70 | ABS | | v -- r |
| $71 | MIN | | a b -- r |
| $72 | MAX | | a b -- r |
| $73 | LOST | | -- events lost |
| $74 | FLIP | | f -- (non-zero: the picture upside down) |
| $75 | PULLUPS | | mask -- (bit n set: bn pulled up; clear: floating) |
| $76 | LEDS | | v -- (LED Thing: bit n lights bn's LED; Wren 24: bit 0 lights the user LED on D7) |
| $77 | NEXT | v, s, limit16, addr16 | -- (v += s; then to addr while v <= limit, or v >= limit for a negative s) |
| $78 | NEXTL | v, s, slot, addr16 | -- (the same, with the limit in local slot) |

NEXT and NEXTL: v is a global's index, or 128 + a local's slot; s is a signed byte. They
are a `FOR` loop's step, test and jump back in one instruction.

Opcodes from $30 are dispatched through one table in the kernel, so they stay
contiguous: a new opcode goes on the end.

The kernel is built for one board (`BOARD` in `Kernel.asm`). The OLED board's kernel
has no `LEDS`: $76 is a bad opcode there. The LED board's kernel has `LEDS`, and treats
the OLED's services (`CLS` to `BAR`, `FLIP`, `ANALOG`) as bad opcodes. Wren 24's kernel
has the OLED board's services and `LEDS`. The compiler refuses a word the board has not
got before any of these happens.

Colours: 0 clear, 1 set, 2 invert. Pins: PA1 0, PA2 1, PA3 2, PD2 3, PD3 4; on the LED
Thing, M2 (PA1) 0, M1 (PA2) 1, M0 (PA3) 2.
Fonts: TINY 0, SMALL 1, NORMAL 2, LARGE 3 (4-7 are LARGE too).

## Code shape

What the compiler makes of the language, where the shape matters to the debugger:

- Each statement's first byte is a statement start in the line table (DIM makes no code).
  END ON, END SUB and END FUNCTION are statement starts too, where a step stops last.
- `FOR v = a TO b STEP s`: v = a, then b into a hidden local unless it is a constant (so
  the limit is taken once), then a test that jumps past the loop, `v b LE JZ end` (`GE`
  for a negative step), left out when a and b are constants that let the first pass run.
  The body follows, then `NEXT` (or `NEXTL` when b is in a hidden local), which steps v,
  tests it and jumps back to the body. The FOR line's statement is the start (v = a) and
  its test; `NEXT` belongs to no statement, so a step goes from the body's last statement
  to its first. v + s past 32767 wraps, and the loop goes on. A STEP outside -128 to 127,
  or an array element as v, keeps the separate step and test: v = v + s, then
  `v b LE JNZ body` with a `JMP` to that test in place of the test at the top.
- `WHILE c`: a `JMP` to the test, the body, then the test, `c JNZ body`. The WHILE line's
  statement is the test, so its breakpoint stops before every test, the first included.
  `WHILE` with a constant condition tests nothing: `WHILE 1` is the body and a `JMP` back.
- A test against 0 is left out: `IF x = 0` is `x JNZ`, `IF x <> 0` and `IF x` are `x JZ`,
  `NOT` turns the jump round. As a value, `x = 0` is `x NOT`.
- Constant expressions are worked out when compiling, as the VM would (a constant division
  by 0 is a compile error); `x + c` with a small negative c is `x -c SUB`, `x + 0` is `x`,
  and `x * 2^k` (k 1 to 8) is `x k SHL`.
- A jump to a `JMP` goes to its target; a `JMP` to the next instruction, and code that no
  jump reaches after a `JMP`, `RET` or `RETV`, are left out (so a statement that can never
  run, such as END FUNCTION after a RETURN, has no statement start). A jump is never moved
  past a statement start.

## Calls

`CALL` saves the return address and the frame pointer on the VM's call stack.
`ENTER p, l` makes the frame: the p arguments already pushed become parameters 0 to p-1
and l locals (set to 0) follow, if they leave room below them for 16 values (the most the
compiler lets a routine's expressions stack) and 64 bytes for the services and the
interrupts; otherwise it is fault 1. `RET` and `RETV` remove the frame. A `RET` with an empty
call stack ends the event handler.

## Faults

A fault stops the program and shows `ERR n` and the program address on the OLED (on
the LED Thing, b7 lit with n in b0-b6):
1 no room for a routine's locals, 3 call stack full, 4 array index,
5 division by zero, 6 bad opcode, 7 jump outside the program. (2, the value stack empty,
cannot happen: the compiler never makes code that pops more than it pushed.)
