# Wren firmware design: kernel, language and program storage

**Status: built. The kernel, the compiler and the debugger run on the emulated boards and on real OLED and LED boards.**

Programs are **bytecode** run by a virtual machine (VM); the language is
**BASIC-flavoured**; programs react to the outside world through **event handlers**; a
Thing holds **one program**; the EEPROM is used as below.

## The idea in one paragraph

Each Thing gets a **kernel** once, over SWIM: the VM, timers, the program loading and its
board's own parts (the OLED Thing's display driver, graphics and fonts; the LED Thing's
LED scan). The kernel sits in the first part of flash, locked by the
user boot code (UBC) option byte so nothing can erase it except a SWIM programmer.
Programs are written in Wren BASIC, compiled by Wren on the PC, and uploaded into the
rest of flash, the **program store**, as many times as needed. A **file allocation
table (FAT)** in the EEPROM says which blocks hold the program and how often each block
has been written, so every upload goes to the least-worn free blocks and the ~100-write
limit is spread over the whole store.

## Flash and EEPROM

Facts from RM0016 for the STM8S003 (low density):

- Flash is 8 KB: 128 blocks of 64 bytes. A block is the unit of erase and of fast
  programming. The ~100-write rating is per block.
- Erased flash reads $00. Writing one byte erases and rewrites its 4-byte word; writing
  a whole block erases and rewrites the block in one operation, one wear cycle.
- Whole-block writes to program flash must run from RAM, and the CPU stops while flash
  is written.
- The UBC option byte locks blocks 0 to N-1 against all writes from firmware.
- The 128-byte data EEPROM is 2 blocks of 64 bytes, rated ~100k writes. Some STM8S003s
  have the S103's 640 bytes ($4000-$427F); Wren checks each Thing as it installs the
  kernel: it writes and reads back one block at $4080, and records the answer in the
  kernel's info block. EEPROM is non-volatile, so no power cycle is needed.

| Blocks | Address | Size | Use |
|---|---|---|---|
| 0-1 | $8000-$807F | 128 B | Interrupt vectors (locked) |
| 2-73 | $8080-$926F | 4.1 KB | Kernel code, locked by the UBC option byte; on the OLED board 46 bytes free before the info block |
| 73 | $9270-$927F | 16 B | The kernel info block (Bytecode.md), at the end of block 73 on every board |
| 74-89 | $9280-$967F | 1 KB | OLED board and Wren 24: the font tables (732 bytes), then 267 bytes of kernel code (`Loops.inc`: NEXT; `Panel.inc`: CONTRAST, INVERSE), 25 spare; locked with the kernel |
| 90-127 | $9680-$9FFF | 2,432 B | OLED board: the program store, 38 blocks; on Wren 24 the first 12 hold its serial code, locked too, and programs get 26 (`docs/Wren24.md`) |
| 74-127 | $9280-$9FFF | 3,456 B | LED board: the program store, 54 blocks (its kernel has no fonts) |
| EEPROM | $4000-$4054 | 85 B | The FAT (OLED board and Wren 24): header, block chain, write counts and the install count |
| EEPROM | $4055-$407F | 43 B | Program settings (`EEREAD`/`EEWRITE`) on a 128-byte EEPROM (the LED board's FAT leaves 12, from $4074) |
| EEPROM | $4080-$427F | 512 B | Program settings on a 640-byte EEPROM instead |

The OLED board's fonts have blocks of their own so that the text can improve without taking
the kernel's code room, and so that a change to the code never moves them (or a change to
them the code). The store gave up 16 blocks for them.

## Wear levelling: the FAT in EEPROM

A program may sit in any blocks of the store, in any order. The EEPROM describes them:

| EEPROM | Bytes | Contents |
|---|---|---|
| $4000 | 1 | Format version: 3 |
| $4001 | 1 | First block of the program (0-37), or $FF for no program |
| $4002 | 2 | Length of the bytecode in bytes |
| $4004 | 2 | CRC-16 of the bytecode |
| $4006 | 2 | Upload count |
| $4008 | 38 | Chain: for each block, the next block of the program (0-37), $FE for the last one, $FF for free |
| $402E | 38 | Write counts: how many times each block has been written |
| $4054 | 1 | Kernel installs, counted by Wren (stops at 255) |
| $4055 | 43 | Program settings, on a 128-byte EEPROM |

That is the OLED board's FAT. The LED board's is version 2: 54 blocks, its chain at $4008,
its counts at $403E, no install count and 12 setting bytes at $4074 (Bytecode.md).

Writing a program (Wren does this over SWIM and reads everything back):

1. Read the FAT and the whole store. A block of the new program that some store block
   already holds, byte for byte (the current program's or one left by an earlier
   program), is chained as it is and not written. The other blocks are taken from those
   left, least-written first. The old program is replaced, so all its blocks are free for
   the new one: a program can use the whole store (2,432 bytes on the OLED board, 3,456
   on the LED board).
2. Write the program's new blocks; each is one block write, one wear cycle. Changing a
   number or adding a statement near the end writes 1 block, and going back to a program
   uploaded earlier writes none; an edit near the start of the code moves all the code
   after it, so those blocks are written. The header and the glyph section come before the
   code, so they stay put unless the handlers or the glyphs drawn change.
3. Write the new FAT: chain, header and the raised write counts.
4. Read back the blocks and the FAT and compare. If anything differs, do it again.

At start-up the kernel checks the CRC, follows the chain once and builds a RAM table
from program address to physical block, so the VM finds any byte with one lookup.

How far this stretches the ~100 writes (the OLED board's 38-block store), for programs
that differ in every block (reused blocks cost nothing, so real use goes further).
Choosing the least-written blocks
keeps all 38 within one write of each other:

| Program size | Blocks | Uploads before any block reaches 100 writes |
|---|---|---|
| 128 B | 2 | about 1,900 |
| 256 B | 4 | about 950 |
| 1 KB | 16 | about 235 |
| 2,432 B (largest) | 38 | 100 |

Wren shows the write counts after every upload. The EEPROM itself is rated ~100k
writes, so the FAT outlasts the flash many times over.

Uploads go over SWIM: Wren.Link reads the FAT and the store through the programmer,
writes the new blocks, then the FAT, and verifies. It uploads only to a kernel whose info block says this
layout, and skips the upload when the Thing already holds the program.

Kernel updates go over SWIM and need the UBC lock cleared and set again. Each one
costs a wear cycle on the kernel blocks, so the kernel is developed on the emulator and
the development board and installed on a Thing only a handful of times. Before writing,
Install kernel checks the board (Digicool's firmware, a Wren kernel's info block, or an
OLED answering on I2C) and installs that board's kernel, refusing a board it cannot tell;
it checks the EEPROM's
size and records it in the kernel's info block, and counts the install in the FAT.

An OLED board whose FAT is version 2 (the 54-block store at $9280, before the fonts had
blocks of their own) keeps its program, its blocks' write counts and its settings. Install
kernel reads the FAT and the whole store before it writes anything, and refuses (writing
nothing) if one of the 16 blocks that become font tables has been written more than 80
times. Old block n + 16 is new block n at the same address, with its write count; the
program is planned again on the new store, so its blocks above the fonts stay where they
are and any among the 16 are written to the least-written blocks, which is not counted as
an upload. On a 128-byte EEPROM the 12 setting bytes move to the start of the 43. An older
Wren that puts its kernel back leaves a version 2 FAT, which the next install moves again.
A FAT of version 1 (the 47-block store at $9440) is read as version 2 first: its old block
n is version 2's block n + 7, at the same address.

## The VM

- A stack machine with 16-bit values. Each instruction is one byte of opcode, plus one
  or two bytes of operand where needed. Roughly 70 opcodes: constants, load and store of
  globals, locals and array elements, arithmetic and logic, comparisons, jumps, calls
  and returns, NEXT (a FOR loop's step, test and jump back in one), and the kernel's
  services (drawing, timers, pins), one opcode each.
- The values are on the CPU's own stack: SP points below the top value, so `ADD` is
  `POPW X`, `ADDW X,(1,SP)`, `LDW (1,SP),X`. `vm_next` fetches the opcode and jumps to its
  routine through the opcode table; the routine jumps back to `vm_next` when it is done.
- Speed: about 600 thousand simple operations a second at 16 MHz (23 to 32 cycles each,
  the fetch and the dispatch included); a `FOR` loop adding to a global, 1,000 times
  round, takes 15 ms (`programs/OledThing/Timing.bas`).
- Fetching: the VM reads the program through a window, a run of its blocks that sit one
  after another in flash (`vbase`, `vlen`, `vphys`, `vend`), and `vip` is the flash
  address of the next byte; the program address (`vpc`) is `vip - vphys + vbase`, worked
  out where it is needed (a call's return address, a fault, the debugger). A byte inside
  the window is read straight from flash; one outside it (a jump, or the next block) moves
  the window to its block, grown over the blocks stored right after it, and a program
  address at or past the program's end is fault 7. So a program uploaded to a new board,
  its blocks in a row, is one window; a scattered one moves the window at each block it
  crosses.
- Power: the CPU runs at 16 MHz and never sleeps (no WFI: SWIM cannot reach a chip in
  WFI, so the debugger could not read or pause it). Once a program is loaded, only the
  peripherals the board's kernel uses keep their clocks (`setup_exti`): TIM4 and, on the
  OLED board, I2C and the ADC; on Wren 24's own kernel UART1 too. TIM1, TIM2, SPI and AWU
  are off. The inputs' pull-ups draw nothing while the pins are open; `PULLUPS 0` turns
  them off for signals that must not be loaded.
- The OLED link never hangs the kernel: every wait on the I2C bus gives up after about
  3 ms, or at once on a bus error or a byte the panel did not acknowledge. `SHOW` then
  resets the I2C peripheral, sets the panel up again and sends the frame once more; if
  that fails too, the next `SHOW` tries again. (A tester running at 8 MHz upset DS1's
  panel often enough to freeze the kernel mid-frame before this.)
- Safety: array indexes, jump targets and the call depth are checked as the program runs.
  Pushes and pops are not: the compiler follows each routine's code (`StackDepth`) and
  refuses one that would stack more than 16 values at once, and no instruction it makes
  finds the stack short; `ENTER` checks that a routine's locals leave room for those 16
  values and 64 bytes for the services and interrupts below them (fault 1). A fault stops the
  program and shows `ERR code @ address` on the OLED (on the LED board, b7 lit with the
  code in b0-b6). The kernel itself keeps running,
  so a new program can always be uploaded.

Code density. BASIC lets one statement do a lot, and the bytecode is shaped so that it
costs few bytes:

- Every built-in statement (`HEX`, `BITS`, `TEXT`, `BOX` ...) is one kernel service:
  its arguments, then a 1-byte opcode. The work is in the kernel, written once.
- Constants 0-15, `VALUE`, the pin names and the font names are 1-byte opcodes; other
  constants up to 255 take 2 bytes. The first 16 variables are loaded and stored with
  1-byte opcodes.
- Optional arguments that are left out are filled in by the compiler with a 1-byte
  constant (`PIXEL x,y` means colour 1).
- `IF` and loops use short relative jumps (2 bytes) wherever they reach.

For example, `HEX 21, 2, shown, 2, NORMAL` is 7 bytes. The "usual views" program below
comes to 855 bytes, 14 blocks, most of it the 32 hand-drawn glyphs it carries (0-9 and
A-F at NORMAL and LARGE). That is about 270 uploads before a block
reaches its rating.

RAM budget (1 KB):

| Bytes | Use |
|---|---|
| 256 | Frame buffer (64x32, 1 bit per pixel) |
| 256 | Program variables and arrays, sharing with the block map: the map takes one byte per block the program uses (1-54) and the variables get the rest (255-202) |
| 256 | CPU stack, down from $03FF to $0300, holding the VM's values and its routines' parameters and locals too (Wren 24: 192, to $0340) |
| 64 | VM call stack, $00C0-$00FF (Wren 24: $0300-$033F) |
| 16 | Event queue (8 slots of event and value; 7 can wait) |
| 173 | Kernel variables (timers, latches, debounce, the VM's fetch window): $0000-$007F and $0090-$00BC (Wren 24: $00B8-$00E4, after its serial code's $0080-$00A7) |

## Events

Interrupts do the time-critical part and put an event in a queue; the VM runs the
matching handler, one at a time, to completion. A handler that is not defined costs
nothing.

| Handler | When it runs |
|---|---|
| `ON START` | Once, after reset |
| `ON LATCH pin [FALLING\|RISING\|BOTH] [WHILE pin LOW\|HIGH]` | An edge on PA1-PA3, PD2 or PD3 (falling unless stated), optionally only while another of those pins is at a level, e.g. `ON LATCH PD3 RISING WHILE PD2 LOW` for a clock and /WE. The interrupt reads b0-b7 first; the handler gets them as `VALUE`. The host must hold b0-b7 for 3 µs after the edge (2.7 µs worst case from PM0044's cycle counts: an instruction finishing and the interrupt entry), and about 3 µs more when the program has `EVERY`, `CHANGE`, `PINS`, `PRESS` or `RELEASE` handlers: the 1 ms tick queues their events with interrupts off (the emulator counts the same). A LATCH alone on port D (PD2 or PD3, one edge, no `WHILE`) is caught from a strobe of any length, since port D's interrupt is set to that edge and is the edge itself. Any other LATCH reads the pins back to find which pin moved, and which way, so its strobe must last about 5 µs. The port interrupts outrank the 1 ms tick, so a LATCH never waits for it; edges closer together than one interrupt's run (about 7 µs) can merge into one |
| `ON PRESS pin` / `ON RELEASE pin` | A button on PA1-PA3, PD2 or PD3, debounced (20 ms) |
| `ON PINS` | Any of PA1-PA3, PD2 or PD3 changes, debounced (20 ms), and once after `ON START` |
| `ON CHANGE` | b0-b7 differ from their last value (checked every millisecond), and once after `ON START`; `VALUE` holds the byte |
| `ON EVERY n` | Every n milliseconds (up to 4 timers) |

If events arrive faster than the handlers finish they wait in the queue (up to 7; a new
`CHANGE` or `PINS` replaces one of its kind still waiting); any lost when it is full are
counted and readable as `LOST`.

## Wren BASIC

Structured BASIC: no line numbers, one statement per line, keywords in any case,
`'` starts a comment.

- **Values:** 16-bit signed integers. `DIM name` for a variable, `DIM name(n)` for an
  array of n 16-bit values, `name(0)` to `name(n-1)`, `DIM name(n) AS BYTE` for bytes.
  Arrays are global; `DIM` inside a SUB or handler makes locals. `CONST name = value`.
  Strings appear only as literals in `TEXT`. Numbers: `123`, `&H1F` or `$1F`, `&B101`.
- **Truth:** comparisons give -1 (TRUE) or 0 (FALSE). `NOT` is logical (0 becomes -1,
  anything else 0); `AND`, `OR`, `XOR` work on bits. `ON`/`OFF` are 1/0.
- **Statements:** `name = expr`, `IF ... THEN ... ELSEIF ... ELSE ... END IF` (or on one
  line: `IF c THEN statement [ELSE statement]`),
  `WHILE ... WEND`, `FOR i = a TO b [STEP s] ... NEXT`, `SUB name(params) ... END SUB`,
  `FUNCTION name(params) ... END FUNCTION`, `CALL name(args)` (or just `name args`),
  `RETURN [expr]`, `EXIT FOR/WHILE/SUB/FUNCTION/ON`. `:` separates statements on a line;
  `'` or `REM` starts a comment. `FOR ... STEP` needs a constant step.
- **Operators:** `+ - * / MOD`, `AND OR XOR NOT`, `SHL SHR`, `= <> < <= > >=`.

Built-in services:

| Area | Statements and functions |
|---|---|
| Display | `CLS`, `SHOW` (send the frame buffer to the OLED), `PIXEL x,y[,c]`, `LINE x1,y1,x2,y2[,c]`, `BOX x,y,w,h[,c]`, `FILL x,y,w,h[,c]`, `INVERT x,y,w,h`, `CONTRAST n`, `INVERSE on`, `FLIP on` (upside down, for a Thing mounted the other way up) |
| Text and numbers | `TEXT x,y,"text"[,font]` (`""` in the text is one `"`), `HEX x,y,v,digits[,font]`, `DEC x,y,v[,font]`, `BIN x,y,v,bits[,font]`, `BITS x,y,w,h,v` (eight cells, b7 on the left: filled for a 1 bit, outlined for a 0, as the Thing's own BAR view), `BAR x,y,w,h,v,max` |
| Fonts | `TINY` (3x5: 16 columns x 5 rows; capitals only: lowercase is drawn as capitals), `SMALL` (5x7: 10 x 4), `NORMAL` (10x12 in a 12x16 cell, 5 x 2), `LARGE` (15x24 in an 18x32 cell, 3 characters on one line) |
| Inputs | `INPUTS` (b0-b7 as a byte), `PIN(PA1)` and so on (0 or 1), `ANALOG(PD2)` and `ANALOG(PD3)` (0-1023; this turns the pin's pull-up off, so that pin is then an analog input, not a button) |
| Time | `MILLIS` (wraps every 65.5 s), `WAIT ms` |
| Storage | `EEREAD(n)`, `EEWRITE n, v` for the setting bytes: on a 128-byte EEPROM 43 on the OLED board (n = 0-42) and 12 on the LED board (n = 0-11), 512 on a 640-byte one (only writes when the value changes; beyond the last, EEWRITE does nothing and EEREAD gives 0) |
| Pins | `PULLUPS mask`: bit n pulls bn up (1) or leaves it floating (0); all are pulled up at start (`PULLUPS &HFF`). The chip has no pull-downs |
| Other | `RND(n)`, `ABS(v)`, `MIN(a,b)`, `MAX(a,b)`, `LOST` |

`NORMAL` and `LARGE` have all 94 characters hand-drawn (`art/Glyphs`, 2-pixel strokes at
NORMAL and 3-pixel at LARGE; g j p q y , ; _ reach below the baseline). They are not in the kernel: the compiler works out which characters
a program can draw at those sizes and carries only those, run-length coded
(docs/Bytecode.md), so a program that draws hex digits in LARGE carries 16 glyphs, about
480 bytes; a lowercase letter costs about 15 bytes at NORMAL and 27 at LARGE. Text whose
font the compiler cannot tell, and a `DEC`'s `-`, are drawn from the 5x7 font scaled at
run time, 2x for NORMAL and 3x across by 4x down for LARGE. The kernel's own "Wren" start
screen uses hand-drawn glyphs kept in its font tables (65 bytes). TINY and SMALL stay in the kernel's font tables: at
their size, run lengths would make them larger, not smaller.
Every character in each font: [Infographics/Font_Reference.png](Infographics/Font_Reference.png).

### Examples

The Thing's usual views. As in its own firmware, pulling HEX (PA1) or BAR (PA2) low
turns that part off, and INV (PA3) low inverts the display:

```
' Hex digits and bit cells for b0-b7, chosen by the mode pins
DIM shown

ON CHANGE
  shown = VALUE
  Draw
END ON

ON PINS
  Draw
END ON

SUB Draw
  CLS
  IF PIN(PA1) AND PIN(PA2) THEN       ' both shown
    HEX 21, 2, shown, 2, NORMAL
    BITS 4, 21, 56, 9, shown
  ELSEIF PIN(PA1) THEN                ' BAR pulled low: big digits only
    HEX 16, 2, shown, 2, LARGE
  ELSEIF PIN(PA2) THEN                ' HEX pulled low: bit cells only
    BITS 0, 8, 64, 16, shown
  END IF
  INVERSE NOT PIN(PA3)
  SHOW
END SUB
```

Michael's two latched rows:

```
' PD3 latches the top row, PD2 the bottom row
DIM top, bottom

ON START
  CLS
  TEXT 0, 0, "PD3 --", SMALL
  TEXT 0, 16, "PD2 --", SMALL
  SHOW
END ON

ON LATCH PD3
  top = VALUE
  Draw
END ON

ON LATCH PD2
  bottom = VALUE
  Draw
END ON

SUB Draw
  CLS
  TEXT 0, 0, "PD3", SMALL
  HEX 24, 0, top, 2, SMALL
  BITS 0, 9, 64, 6, top
  TEXT 0, 16, "PD2", SMALL
  HEX 24, 16, bottom, 2, SMALL
  BITS 0, 25, 64, 6, bottom
  SHOW
END SUB
```

## The Thing's own behaviour

`programs/OledThing/OledThing.bas` recreates the OLED Thing's firmware in Wren BASIC: the HEX,
BAR and combined views, INV, Dice Roll, and v1.1's PD3 Latch and PD2 Hold, laid out and
timed as Digicool's firmware does them, with two exceptions: the hex digits are in Wren's
font, and the combined view is Wren's own, LARGE digits at the top over the bit cells cut
to 6 rows (y 26-31). It is 963 bytes (16 blocks), 484 of them the LARGE glyphs it carries. Its tests compare its pixels with what
Digicool's firmware showed in the emulator: its bit cells drawn by the same rule, and its
die faces as hashes (the faces are Digicool's artwork, so only their hashes are in the
tests).

## Digicool's firmware on this machine

Wren carries none of Digicool's firmware. Each time Tools → Firmware opens, `DigicoolFirmware`
(Wren.Link) lists the Firmware folders of Digicool's two GitHub repositories
(`DigicoolThings/8-bit_OLED_Thing`, `DigicoolThings/8-bit_LED_Thing`) through GitHub's public
API and fetches every `.s19` file that is missing from `%LocalAppData%\Wren\firmware\digicool`
or differs from Digicool's, compared by git's blob hash, which the listing gives. A file is
kept only if its hash matches the listing, it came from `raw.githubusercontent.com/DigicoolThings`,
and its S-records lie wholly in the S003's flash. Offline, the check says so in the log and
what was fetched before stays. **Write image…** opens that folder, or the folder an image
was last chosen from.

The board detection knows Digicool's images by their first 8 bytes (the reset and TRAP
vectors): the three published (OLED Thing v1.0 and v1.1, LED Thing) are built in, and each
image fetched or found in the folder is added, its board taken from Digicool's file name.

## How it is built and tested

- **One kernel source, two boards**: `Kernel.asm` is assembled with `BOARD` set to 1 (the
  OLED Thing and the development board) or 2 (the LED Thing, `docs/LedThing.md`), and
  `IF BOARD = BOARD_OLED ... ELSE ... ENDIF` keeps each board's parts. Adding the LED
  build left the OLED kernel's bytes unchanged, so it costs the OLED Things no flash writes.

- **Kernel** in STM8 assembly under `firmware/kernel/`, assembled by Wren.Asm when Wren
  starts. Its code must end below its info block at $9270, and on the OLED board the font
  tables follow the info block from $9280 and must end below the store at $9680 (the
  assembler refuses an overlap, Wren refuses a kernel that reaches its store, and tests
  check both).
  Kept small by: the VM calling each instruction's routine (which ends in a 1-byte
  `RET`), one dispatch table for opcodes $30-$75, the assembler's `RELAX` directive
  (`JP`/`CALL` become 2-byte `JRA`/`CALLR` where the target is near), and the vector
  slots of interrupts that are never enabled holding constant tables.
- **Wren.Script** (C#): the BASIC compiler, the FAT planner (`ProgramStore`), a bytecode
  disassembler, and `ThingSession`, which runs a program on the emulated Thing for the
  debugger: stepping by statement, line breakpoints, globals and locals.
- **Wren** shows the program with the current line, breakpoints, variables, the running
  handler and its `VALUE`, and the store's write counts. The assembly level stays hidden.
- **Wren.Link**'s `ThingDebugger` does the same on a real Thing over SWIM, with the chip's
  debug module (UM0470): data-read breakpoints on a line's first bytecode, an instruction
  breakpoint on `vm_next` for stepping, and RAM read while the CPU is stalled. `ProgramView`
  reads a program's state from memory for both.
- **Wren.Emu** models block programming and the UBC lock, so uploads and kernel installs
  through the simulated programmers are tested end to end, including an old Thing's
  program surviving the kernel update.
- **Tests** compile BASIC programs, run them on the emulated Thing with the kernel, and
  compare the OLED's pixels; FAT tests upload thousands of programs and check the
  wear spread, and that a failed upload is caught by the read-back.

## Open questions

- **Kernel space.** On the OLED board 46 bytes of code room are free below the info block,
  and 25 bytes in the font blocks (TINY 192, SMALL 475 and the start screen's "Wren" 65 use
  732 of 1,024, and kernel code 267 after them).
