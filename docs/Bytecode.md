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
| 3 | 3 each | N handlers: event number, then code address. `LATCH` handlers have 1 more byte, the LATCH settings; `EVERY` handlers have 2 more: the interval in ms |
| ... | | Code |

LATCH settings: bit 0 falling edge, bit 1 rising edge, bit 2 a qualifier is used,
bit 3 the qualifier's level (1 high), bits 4-6 the qualifier pin, bit 7 solo: the only
LATCH on PD2 or PD3, with one edge and no qualifier. The kernel sets port D's
interrupt to a solo LATCH's edge and fires it from that interrupt alone, without
reading the pins back, so a strobe of any length is caught.

Event numbers: 0 START, 1 CHANGE, 2 PINS, 3-7 LATCH, 8-12 PRESS, 13-17 RELEASE
(pins PA1, PA2, PA3, PD2, PD3 in that order), 18-21 EVERY (first to fourth).

## The FAT (EEPROM)

The program store is the last 54 blocks of flash, $9280-$9FFF. Block n is at
$9280 + 64 n.

| Address | Bytes | Contents |
|---|---|---|
| $4000 | 1 | FAT version: 2 |
| $4001 | 1 | First block of the program (0-53), $FF for none |
| $4002 | 2 | Program length in bytes |
| $4004 | 2 | CRC-16/CCITT (start $FFFF, polynomial $1021) of the program |
| $4006 | 2 | Upload count |
| $4008 | 54 | Next block for each block (0-53), $FE last, $FF free, $FD the kernel's (Wren 24: blocks 0-11) |
| $403E | 54 | Times each block has been written |
| $4074 | 12 | Program settings on a 128-byte EEPROM (`EEREAD`, `EEWRITE`, n = 0-11) |

On a Thing with a 640-byte EEPROM the program settings are $4080-$427F instead (n =
0-511); the kernel's info block says which. FAT version 1 was the 47-block store at
$9440 (with 26 setting bytes from $4066); Install kernel rewrites a version 1 table as
version 2, the program in place: old block n is new block n + 7.

The kernel image also sets the UBC option byte to 74 blocks, so firmware can never
write the kernel ($8000-$927F); only a SWIM programmer can.

Wren 24's kernel keeps its serial code (`Serial.inc`) in the store's first 12 blocks,
$9280-$957F: its FAT marks them $FD, never free, so programs get the other 42 blocks
(2,688 bytes), and its UBC option byte is 86 blocks ($8000-$957F). The store's address,
its 54 blocks and the FAT's layout are the same as on the Things.

## The kernel info block

Sixteen bytes at $9270, the end of the kernel's last block, which Wren reads on Connect.
Wren fills in bytes 11-15 for each Thing as it installs the kernel, after checking the
Thing's EEPROM.

| Offset | Bytes | Contents |
|---|---|---|
| 0 | 4 | "WREN" |
| 4 | 1 | The block's format: 1 |
| 5 | 1 | Kernel version: 2 |
| 6 | 1 | Board: 1 the OLED Thing, 2 the LED Thing, 3 Wren 24 |
| 7 | 1 | FAT version: 2 |
| 8 | 2 | Program store address: $9280 |
| 10 | 1 | Program store blocks: 54 |
| 11 | 1 | The Thing's EEPROM in 64-byte units: 2 (128 bytes) or 10 (640) |
| 12 | 2 | Where the program settings start in EEPROM: $4074 or $4080 |
| 14 | 2 | How many setting bytes there are: 12 or 512 |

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

Opcodes from $30 are dispatched through one table in the kernel, so they stay
contiguous: a new opcode goes on the end.

The kernel is built for one board (`BOARD` in `Kernel.asm`). The OLED Thing's kernel
ends its table at $75, so `LEDS` is a bad opcode there. The LED Thing's kernel has
`LEDS`, and treats the OLED's services (`CLS` to `BAR`, `FLIP`, `ANALOG`) as bad opcodes.
Wren 24's kernel has the OLED Thing's services and `LEDS`. The compiler refuses a word
the board has not got before any of these happens.

Colours: 0 clear, 1 set, 2 invert. Pins: PA1 0, PA2 1, PA3 2, PD2 3, PD3 4; on the LED
Thing, M2 (PA1) 0, M1 (PA2) 1, M0 (PA3) 2.
Fonts: SMALL 0, NORMAL 1, LARGE 2, BIG 3.

## Calls

`CALL` saves the return address and the frame pointer on the VM's call stack.
`ENTER p, l` makes the frame: the p arguments already pushed become parameters 0 to p-1
and l locals (set to 0) follow. `RET` and `RETV` remove the frame. A `RET` with an empty
call stack ends the event handler.

## Faults

A fault stops the program and shows `ERR n` and the program address on the OLED (on
the LED Thing, b7 lit with n in b0-b6):
1 value stack full, 2 value stack empty, 3 call stack full, 4 array index,
5 division by zero, 6 bad opcode, 7 jump outside the program.
