# Wren 24

**Status: plan, awaiting Michael's approval. Nothing is captured, laid out or changed in the
firmware yet.**

Wren 24 is Wren's own board: an STM8S103F3 with a small OLED, in a 0.6" DIP-24 shape for a
breadboard or any 0.6" DIP socket, with USB-C on one end for power and programming. Its
chip pins are wired like Digicool's 8-bit OLED Thing (`docs/OledThing.md`), so Wren's
kernel and the OLED Thing's programs run on it. The design is Wren's own: none of
Digicool's artwork or names.

![Wren 24 block diagram and outline](Infographics/Wren24_Block.png)

## Decided

| Item | Decision |
|---|---|
| Name | Wren 24 |
| Shape | 0.6" DIP-24: 2 rows of 12 pins, 2.54 mm pitch, rows 15.24 mm apart |
| Chip | STM8S103F3P6, **TSSOP-20** (the UFQFPN-20 has no JLC stock) |
| Chip wiring | As the OLED Thing, except PD5/PD6, which become the USB serial port |
| OLED | A module on a through-hole 4-pin socket: 0.49" 64x32, 0.91" 128x32 and 0.96" 128x64 all fit |
| USB | USB-C, CH340N USB-serial on UART1 (PD5 TX, PD6 RX), auto-reset from RTS |
| Programming | Kernel installed once over SWIM; after that programs upload and debug over USB |
| Supply | 5 V from USB through a Schottky diode, or 2.95-5.5 V into the VCC pin (open item 1) |
| Assembly | JLC places every SMD part, **top side only**; Michael solders only through-hole parts |
| Board | 17.8 x 35.6 mm (0.7" x 1.4"), 2 layers (estimate; the layout pass confirms it) |

## DIP-24 pin map

Pin 1 is at the USB end, top left, looking down on the parts. The order follows the chip's
TSSOP-20 pins round the package, as the common blue STM8S103 board does, so a pin sits where
someone used to that board looks for it. The two extra pins on each side are at the far end.

| DIP | Name | Chip pin (TSSOP-20) | Function | Why here |
|---|---|---|---|---|
| 1 | PD4 | PD4 (1) | b7 input | Chip pin 1, the blue board's D4 |
| 2 | TX | PD5 (2) | UART1 TX; to the CH340N through 1 kΩ | Blue board's D5 |
| 3 | RX | PD6 (3) | UART1 RX; from the CH340N through 1 kΩ | Blue board's D6 |
| 4 | NRST | NRST (4) | Reset: programmer, auto-reset | Blue board's RST |
| 5 | HEX | PA1 (5) | Mode input, pull-up | Blue board's A1 |
| 6 | BAR | PA2 (6) | Mode input, pull-up | Blue board's A2 |
| 7 | GND | VSS (7) | Ground | Blue board's GND |
| 8 | 5V USB | (USB VBUS) | USB's 5 V before the diode: **out only** | Blue board's 5V |
| 9 | VCC | VDD (9) | The board's supply, in or out | Blue board's 3V3 spot |
| 10 | INV | PA3 (10) | Mode input, pull-up | Blue board's A3 |
| 11 | NC | | Spare, not connected | Extra pin |
| 12 | GND | | Ground | Corner pin, as a 74xx chip's |
| 13 | VCC | | Supply | Far-end pair with pin 12 |
| 14 | NC | | Spare, not connected | Extra pin |
| 15 | SDA | PB5 (11) | I2C data, shared with the OLED | Blue board's B5 |
| 16 | SCL | PB4 (12) | I2C clock, shared with the OLED | Blue board's B4 |
| 17 | PC3 | PC3 (13) | b4 input | Blue board's C3 |
| 18 | PC4 | PC4 (14) | b3 input | |
| 19 | PC5 | PC5 (15) | b2 input | |
| 20 | PC6 | PC6 (16) | b1 input | |
| 21 | PC7 | PC7 (17) | b0 input | |
| 22 | SWIM | PD1 (18) | SWIM, for the programmer | Blue board's D1 |
| 23 | PD2 | PD2 (19) | Hold input | Blue board's D2 |
| 24 | PD3 | PD3 (20) | Latch input | Blue board's D3 |

- **Every chip pin is on a DIP pin** except VCAP. PB4/PB5 are there so other I2C parts can
  share the bus; the OLED module carries the pull-ups (with no OLED fitted, add them).
- **b5 and b6 (PD6, PD5) are the serial port**, so on Wren 24 the kernel reads them as 1
  (open item 4). The 1 kΩ resistors let a breadboard device drive RX, or listen on TX,
  when USB is not in use.
- **Programmer:** SWIM pin 22, NRST pin 4, GND pin 7, and the programmer's 3.3 V or 5 V to
  VCC pin 9 (or USB for power). The same three wires as on a Thing.

## Parts

Every LCSC number below was read from its JLC part page on 2026-12-07. "JLC stock" is that
day's figure: check it again on the day of the order (TTLSim `PCB_LAYOUT_GUIDELINES.md`,
Ordering at JLC). Class: Basic or Extended as JLC's page gave it; "?" where the page did
not say.

| Ref | Part | Package | Fitted by | LCSC | Class | JLC stock |
|---|---|---|---|---|---|---|
| U1 | STM8S103F3P6TR | TSSOP-20 | JLC | C92081 | Extended | 863 |
| U2 | CH340N USB-serial, internal clock | SOP-8 | JLC | C2977777 | Extended | 47,585 |
| J1 | USB-C receptacle TYPE-C-31-M-12 | SMD, mid-mount | JLC | C165948 | Extended | 326,851 |
| D1 | B5819W Schottky, 1 A 40 V (VBUS to VCC) | SOD-123 | JLC | C8598 | ? (TTLSim lists Basic) | 1,659,659 |
| D2 | 1N4148W (RTS to NRST) | SOD-123 | JLC | C81598 | Basic | 3,111,823 |
| R1, R2 | 5.1 kΩ, CC1 and CC2 to GND, one each | 0805 | JLC | C27834 | Basic | 2,677,357 |
| R3, R4 | 1 kΩ, CH340N TXD/RXD to RX/TX | 0805 | JLC | C17513 | Basic | 33,386,698 |
| R5 | 4.7 kΩ, power LED | 0805 | JLC | C17673 | Basic | 4,946,828 |
| LED1 | Green LED, power | 0805 | JLC | C2297 | Basic | 3,483,384 |
| C1 | 1 µF, VCAP (ST asks 470 nF-3.3 µF) | 0805 | JLC | C28323 | ? | 2,847,965 |
| C2, C3, C4, C5 | 100 nF: NRST, VDD, CH340N VCC, CH340N V3 | 0805 | JLC | C49678 | Basic | 13,404,606 |
| C6 | 10 µF, bulk on VCC | 0805 | JLC | C15850 | Basic | 7,345,624 |
| P1, P2 | 1x12 male header, 2.54 mm, **turned (round) pins** | Through-hole | Michael | none (placeholder) | | |
| P3 | 1x4 female socket, 2.54 mm, for the OLED module | Through-hole | Michael | none (placeholder) | | |

**16 JLC-placed parts (11 BOM lines, 3 of them Extended) and 3 through-hole parts.**
Turned-pin headers fit DIP sockets and breadboards; square header pins are too thick for
many sockets. A through-hole part's LCSC number is only EasyEDA's placeholder, marked "Do
not place" at the order. The STM8 stock is low: C55961 (STM8S103F3P6, the same chip off a
cut tape, 778 at JLC) is the fallback.

Left out, on purpose: a reset button (reset comes from Wren over USB, or NRST to GND on the
breadboard), a polyfuse (the board draws a few mA; the host limits USB current), USB ESD
protection (open item 14), and a 3.3 V regulator (open item 1).

## Outline

To scale in the infographic. USB-C at the top end, flush with the edge.

| Zone (from the USB end) | mm | Holds |
|---|---|---|
| USB | 0-8.5 | J1, centred between the pin rows |
| Power | 8.5-11 | R1, R2, D1 |
| USB serial | 11-18.5 | U2, C4, C5, R3, R4, D2 |
| Chip | 18.5-27 | U1, C1, C2, C3, C6, LED1, R5 |
| OLED socket | 28-35.6 | P3 (and its second row, below) |

- **Width 17.8 mm**: the pin rows at 1.27 mm from each edge. JLC's 2.5 mm SMD-to-edge rule
  leaves a 12.8 mm strip for the SMD parts between the rows.
- **Length 35.6 mm**: the 12 pins span 27.9 mm (a DIP-24 body is 30.5 mm). The board runs
  5.1 mm (two pitches) past pin 1 at the USB end, which is room for the USB-C and the parts
  beside it. In a DIP socket the USB end overhangs the socket by that much.
- **One side fits** at this size, on paper. Two sides would bring it to the DIP-24 body's
  30.5 mm, but costs more and TTLSim's layout tools refuse bottom-side SMD parts today
  (below). If the layout pass cannot route it, the board grows longer at the USB end before
  it goes two-sided.
- **The OLED module** stands on P3 at the far end and lies back over the board, face up. A
  standard female socket (8.5 mm) holds it clear of the SMD parts and of the USB-C plug.
  - 0.49" (64x32): over the far half of the board.
  - 0.96" (128x64, about 27 x 27 mm): over most of the board, about 5 mm past each long
    edge. It sits above breadboard wires next to the board, not on them.
  - 0.91" (128x32, about 38 x 12 mm, pins on a short end): about 6 mm past the USB end,
    above the plug. It can also face outward, off the far end.
- **VCC/GND order.** Most modules are GND, VCC, SCL, SDA; some are VCC, GND, SCL, SDA. The
  board has **two rows of four holes** for P3, side by side 2.54 mm apart: row A "GND
  first", row B "VCC first", each labelled in silk. Michael solders the socket into the row
  that matches the module's own printing. `docs/Wren24.md` and the silk both say to check
  the module before soldering.
- **No SMD part under a through-hole part**: all SMD parts are on top, so the header and
  socket legs have only solder joints underneath.

### One side or two

| | Top side only (chosen) | Both sides |
|---|---|---|
| JLC service | Economic PCBA | Standard PCBA (Economic is top side only) |
| Setup fee | $8.18 | $51.12 ($25.56 one side) |
| Stencil | $1.53 | $16.42 ($8.21 one side) |
| Extended parts | $3 loading fee each (3 here) | Standard charges feeder loading on Basic parts too |
| Board | 17.8 x 35.6 mm | could be 17.8 x 30.5 mm |
| TTLSim tools | Work as they are | `check` and the pass fail "SMD part on the bottom": tool work first |

The fees are from JLC's "PCB assembly price" help page, read 2026-12-07, not from a quote:
the order page has the last word. About $58 more per order for 5 mm less board. **Top
side only.**

## Power

| Source | What happens |
|---|---|
| USB only | VBUS through D1 (about 0.3-0.4 V drop): VCC about 4.6-4.7 V. Chip, CH340N and OLED all on VCC |
| VCC pin only | 2.95-5.5 V from the breadboard or the programmer. CH340N idles (no USB) |
| Both | The higher wins. D1 stops VCC feeding back into the computer's USB |

- The STM8 runs at 2.95-5.5 V. The CH340N runs at 5 V (its V3 pin takes a 100 nF) or at
  3.3 V (V3 tied to VCC): at 5 V it is fed from VCC, after D1, so its TXD/RXD always match
  the chip's levels.
- **5 V is recommended** (open item 1): breadboard logic, Arduino Mega signal sources and
  74HC parts are 5 V, the OLED Thing itself runs at 5 V on its programmer, and the OLED
  modules take 3.3-5 V.
- **Back-feed into the breadboard:** with USB plugged in, VCC is about 4.6 V and reaches the
  breadboard's rail through the VCC pins. A rail fed by a 5 V supply is fine (the higher
  wins). A 3.3 V rail would be pushed to 4.6 V: open item 6.
- **Pin 8 (5V USB)** brings USB power out to the breadboard, before D1: never feed it
  (open item 5).

## Compared with the common blue STM8S103 board

| | Blue STM8S103F3 board | Wren 24 |
|---|---|---|
| Shape | Two 10-pin rows, plus a 4-pin SWIM header across the end | DIP-24, 0.6", all pins on the two long edges |
| Chip | STM8S103F3, TSSOP-20 | The same |
| USB-C | Power only | Power **and** programming (CH340N) |
| Supply | AMS1117-3.3: chip at 3.3 V | 5 V through a diode (open item 1) |
| Program upload | SWIM only | SWIM once, then USB |
| OLED | None | 4-pin socket for 0.49", 0.91", 0.96" modules |
| Mode inputs | Bare pins | HEX, BAR, INV named, with pull-ups in the kernel |
| LEDs | PWR, and TEST on PB5 (fights I2C SDA) | PWR only; nothing on PB5 |
| Reset | Tact button | Auto-reset from Wren over USB; NRST on pin 4 |
| Pin order | Chip order round the package | The same order, two spare pins at each far end |

## Firmware

### Space: the OLED kernel is full

Measured on this branch's kernel with Wren.Asm:

| Kernel | Ends at | Bytes | Free below the info block ($9270) |
|---|---|---|---|
| OLED Thing | $925C | 4,686 | **19** |
| LED Thing | $89CA | 2,429 | 2,213 |

The serial loader cannot fit below $9270 beside the OLED code. **Plan: the Wren 24 kernel
puts its serial code in the first 12 blocks of the program store** ($9280-$957F, 768 bytes)
and its FAT marks those blocks reserved with a new value, $FD ("kernel"). The FAT format,
its version, the info block's place and the store address all stay as they are; Wren's
planner treats $FD as never free; programs on Wren 24 get 42 blocks (2,688 bytes; the OLED
Thing's own program is 502). The info block's store fields already tell Wren what a
kernel offers.

### Kernel serial loader: estimate

| Part | Bytes |
|---|---|
| UART1 at 115200 baud (16 MHz HSI), RX interrupt and a 16-byte ring in RAM | 50 |
| Frames: command, length, payload, checksum; replies | 120 |
| Hello (version, board, info block), read memory, write RAM, write EEPROM (FAT) | 90 |
| Write a 64-byte store block (word programming, CPU stalls; no RAM code) | 60 |
| Run, stop, reset | 40 |
| Breakpoints: a table of 8 bytecode addresses checked in `vm_next` while debugging; stop loop; step one opcode | 120 |
| Kernel update: a small updater copied into RAM, polling the UART and writing any flash block | 160 |
| **Total** | **about 640 (12 blocks reserved: 768)** |

The protocol sketch (Wren sends, the kernel answers; one frame at a time):

| Command | Payload | Answer |
|---|---|---|
| `H` hello | | Kernel version, board, the 16-byte info block |
| `r` read | address, count | The bytes (RAM, EEPROM or flash) |
| `w` write RAM | address, bytes | Status |
| `e` write EEPROM | address, bytes | Status (the FAT, settings) |
| `f` write flash block | block number, 64 bytes | Status; refuses the kernel's and reserved blocks |
| `g` / `s` / `x` | | Run / stop / reset (the chip's software reset) |
| `b` breakpoints | up to 8 bytecode addresses | Status |
| `t` step | | Runs one opcode, then stops |
| `c` continue | | Status |
| `U` update | | The RAM updater takes over: `f` to any block, then `x` |
| (kernel to Wren) `B` | the VM's program address | Sent when a breakpoint or step stops the program |

Stepping by line is Wren's work, as now: it steps opcodes until the line changes. The
variables are read with `r` at any time, with no stall. A power cut during a kernel update
leaves a board that only SWIM can mend: SWIM stays on pin 22 for that.

### The kernel source

- `BOARD` gains `BOARD_WREN24 equ 3`. Today the kernel writes `IF BOARD = BOARD_OLED ...
  ELSE` (LED) `... ENDIF`; those become `IF BOARD <> BOARD_LED` where Wren 24 shares the
  OLED code, with Wren 24's own code (UART, PD5/PD6 pull-ups off, b5/b6 read as 1, the
  breakpoint check) in `IF BOARD = BOARD_WREN24` blocks, nested where needed (Wren.Asm's
  `IF` nests).
- **The OLED Thing's and LED Thing's kernels stay byte-identical.** Before the first kernel
  change a test records the SHA-256 of both images from this branch; the test then holds
  them to it for the whole project.
- Kernel opcodes do not change: the loader is not in the opcode table.

### Wren.Link: a serial transport to the kernel

- A new `KernelLink` beside `ThingLink`: the CH340N's COM port (found by USB vendor 1A86),
  the frames above, and memory reads and writes. `ThingProgrammer`'s upload (FAT in EEPROM,
  then store blocks) and its wear readings run through it as they run through SWIM today,
  behind a small memory interface both transports offer.
- A `KernelDebugger` beside `ThingDebugger`: breakpoints in the kernel's table (8 lines at
  a time, not the debug module's 2), steps, variables.
- Tests: a `FakeWren24` in `tests/Wren.Link.Tests` (like `FakePico`) answers from the
  emulator running the real Wren 24 kernel, over the emulated UART.

### Wren.Emu and the app

- Wren.Emu gains UART1 (registers, RX/TX interrupts, a byte stream to the outside) and a
  `Wren24` board: an S103, the OLED as on the OLED Thing, PD5/PD6 on the UART.
- The app's **Board** menu gains **Wren 24**; **Debug → Target** gains **Wren 24 on USB**.
  Install kernel stays a SWIM job (PicoLink or ST-LINK) and writes the Wren 24 kernel and
  the reserved FAT entries. The info block's board byte is 3.

## Where the hardware lives

`hardware/Wren24/` in Wren:

| File | What it is |
|---|---|
| `Wren24.ttlproj` | The capture, in TTLSim |
| `EDA/Wren24.epro2` | The EasyEDA Pro board: export, layout pass, route |
| `EDA/Wren24.board.json` | The layout pass's description (`edgeRails: true` for the flush USB-C) |
| `Wren24_BOM.md` | The parts table above, kept current |

The tools are TTLSim's (sillycowvalley/TTLSim): its capture and headless EasyEDA export,
`reggie16-layout pass`, `check` and `smd-place`, and the `board-round` skill, with
`Documentation/PCB_LAYOUT_GUIDELINES.md` (USB-C, Surface-mount parts, Ordering at JLC).
TTLSim knows the USB-C, TSSOP-20, SOIC-8, SOD-123 and 0805 footprints already; it has no
STM8S103 or CH340N part yet (open item 3).

## Phases after approval

| # | Phase | Who | Gate |
|---|---|---|---|
| 2 | Capture, export, layout pass (`board-round` steps 1-6) | Claude | Export clean (no `EDA`/`TTL` warnings); `check` clean: SMD on top, 2.5 mm from edges, USB-C flush with edge rails |
| 3 | Route, DRC, Gerbers (`board-round` steps 7-11) | Michael routes; Claude checks the routed board | Routed check (every net, every supply pin), DRC, Gerbers checked; stock checked on the day; order |
| 4 | Kernel: `BOARD_WREN24`, serial loader, debug hooks; Wren.Emu UART and `Wren24` board | Claude | OLED and LED kernel hashes unchanged; all tests pass; emulator tests: upload, run, breakpoints, step, variables, kernel update over the emulated UART |
| 5 | Wren.Link `KernelLink`, `KernelDebugger`, `FakeWren24` | Claude | Wren.Link.Tests pass against `FakeWren24` |
| 6 | App: Board **Wren 24**, Target **Wren 24 on USB** | Claude | App tests pass |
| 7 | Bring-up on the real boards | Michael | Install kernel over SWIM; upload, debug and update the kernel over USB; OLED reads the right way up |

Phases 2-3 and 4-6 can run side by side: the firmware needs no board until phase 7.

## Open items

1. **5 V or 3.3 V?** Recommended: 5 V, USB through D1, no regulator (matches breadboard
   logic and the Things). The other choices: 3.3 V from an AMS1117 as on the blue board
   (the breadboard then needs 3.3 V logic or level care), or a solder jumper choosing
   either (Michael would solder a bridge).
2. **Store blocks for the loader.** Reserving 12 store blocks with FAT value $FD is the
   plan; say if Wren 24 should rather drop an OLED kernel feature to keep all 54.
3. **TTLSim has no STM8S103 or CH340N part.** The capture needs both. They are added to
   TTLSim on a branch there (Michael merges), or Wren 24's capture is drawn by hand in
   EasyEDA instead. Recommended: add them to TTLSim.
4. **b5 and b6 are lost.** On Wren 24 they read 1. A program that reads all eight b inputs
   runs, but sees those two as open.
5. **Pin 8 (5V USB) can be fed by mistake.** Feeding it from a breadboard supply would push
   into the computer's VBUS. Keep it (useful for powering the breadboard from USB) or make
   it NC?
6. **USB with a 3.3 V breadboard rail** pushes the rail to 4.6 V. The rule "a 3.3 V rail
   and USB never together" goes in the board's sheet, unless open item 1 picks 3.3 V.
7. **HSI accuracy at 115200 baud.** The HSI is trimmed to 1 % at 25 °C and drifts with
   temperature; UART wants under about 3 %. Checked at bring-up; 57600 is the fallback.
8. **Auto-reset from RTS.** Windows may toggle RTS when a port opens, resetting the board,
   and another terminal program may hold it in reset. Wren drives RTS itself. The CH340N's
   pins (RTS on pin 4) are checked against WCH's datasheet at capture.
9. **The OLED's orientation.** The kernel flips the display for the OLED Thing's module,
   which is mounted turned 180°. On Wren 24 the module may need the other way: a Wren 24
   `IF` block if so, found at bring-up.
10. **Larger OLEDs.** The kernel stays 64x32 in this project. 128x32 and 128x64 modules fit
    the board but show the 64x32 picture in their corner until later kernel work.
11. **Two OLED rows, one wrong.** Soldering the socket into the wrong row reverses the
    module's power. The silk names each row; the bring-up sheet shows both.
12. **Support the blue board directly?** It has the same chip. Wren already emulates it with
    an OLED wired on (Board → Development board). With a USB-serial dongle on PD5/PD6 and
    an OLED on PB4/PB5 it could run the Wren 24 kernel unchanged: a later Board choice.
13. **STM8 stock.** 863 at JLC on 2026-12-07 (C92081), 778 of C55961. Checked on the day.
14. **No USB ESD protection.** Normal for a hobby board; a USBLC6-2 (SOT-23-6) would add a
    line and some room if wanted.
15. **Board detection.** Install kernel tells the OLED Thing from the LED Thing; Wren 24 and
    an OLED Thing both answer with an OLED. The Board menu's choice decides, and Install
    kernel checks the chip's 640 B EEPROM (an S103) before writing a Wren 24 kernel.
16. **CH340 driver on Windows.** Windows 10 and 11 usually fetch it on first plug-in; the
    bring-up sheet says what to do if not.
