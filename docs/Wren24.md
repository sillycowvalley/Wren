# Wren 24

**Status: the boards have come from JLCPCB (ordered 2026-12-08: 2 panels of 8, 16 boards),
every JLC-placed part fitted. Bring-up is [`Wren24_BringUp.md`](Wren24_BringUp.md), the whole
script in order. The board is routed, DRC'd in EasyEDA Pro, and its fab outputs are in
`hardware/Wren24/EDA/Gerbers/` (the Gerber zip, BOM and CPL).**

**The Windows app offers Wren 24** (both modes and its USB target); the browser version does
not. `OfferedBoards.ShowWren24` (`src/Wren.Script/OfferedBoards.cs`) is set by the Windows app
as it starts. The development board stays hidden (`OfferedBoards.ShowUnfinishedBoards`).

> **The board's main limitation: a full byte on D0-D7 and USB debugging cannot both be had.**
> The S103's one serial port is fixed to PD5 and PD6, which are D6 and D5, in the middle of
> the D0-D7 row that takes a byte from a bus on one 8-way lead. So Wren 24 runs in one of two
> modes, chosen by the kernel installed over SWIM (Board menu):
>
> | Board → | Kernel | D0-D7 | Programs and debugging |
> |---|---|---|---|
> | **Wren 24, 8 inputs** (the default) | The OLED Thing's | All eight inputs, as on the OLED Thing | Over SWIM (Target → Thing on the programmer); USB gives power only |
> | **Wren 24, USB debugging, 6 inputs** | Wren 24's | D5 and D6 are the serial lines and read 1 | Over USB (Target → Wren 24 on USB), no programmer |
>
> In 8-input mode a breadboard signal drives D5 and D6 through the 1 kΩ resistors (D6 into
> the CH343P's RXD input; D5 over its idle-high TXD). Checked at bring-up (open item 4).

Wren 24 is Wren's own board: an STM8S103F3 with a small OLED, in a 0.6" DIP-24 shape for a
breadboard or any 0.6" DIP socket, with USB-C on one end for power and programming. It runs
at 3.3 V or 5 V. Its chip pins are wired like Digicool's 8-bit OLED Thing
(`docs/OledThing.md`), so Wren's kernel and the OLED Thing's programs run on it. The design
is Wren's own: none of Digicool's artwork or names.

![Wren 24 block diagram and outline](Infographics/Wren24_Block.png)

## Decided

| Item | Decision |
|---|---|
| Name | Wren 24 |
| Shape | 0.6" DIP-24: 2 rows of 12 pins, 2.54 mm pitch, rows 15.24 mm apart |
| Scope | Routed board and fab outputs (Gerbers, BOM, CPL); ordered: 2 panels of 8 at JLCPCB |
| Chip | STM8S103F3P6, **TSSOP-20** (Michael kept it over USB-native chips; below: TSSOP-20 or UFQFPN-20) |
| Chip wiring | As the OLED Thing; PD5/PD6 (D6, D5) also go to the USB serial chip, so they are inputs or the serial port, by the kernel (see the limitation above) |
| Pin names | **D0-D7** for the 8 input bits, as on the OLED Thing's silk |
| OLED | A module on a through-hole 4-pin socket: 0.49" 64x32, 0.91" 128x32 and 0.96" 128x64 all fit |
| USB | USB-C; **CH343P** USB-serial on UART1 (PD5 TX, PD6 RX); auto-reset from DTR |
| Reset | No button: DTR auto-reset over USB, SWIM, or the NRST pin |
| LEDs | Power; USB TX and RX activity; a user LED shared with D7 (PD4), which `LEDS` lights |
| Programming | Over SWIM with the OLED Thing's kernel (8 inputs), or over USB with Wren 24's kernel (6 inputs) |
| Supply | **3.3 V or 5 V.** From the DIP pins: whatever VCC it is given (2.95-5.5 V). From USB: a 3-pin header and shunt chooses 5 V, 3.3 V, or none |
| Assembly | JLC places every SMD part, **top side only**; Michael solders only through-hole parts |
| Board | 43.18 x 17.78 mm (1.7" x 0.7"), 4 layers (GND plane on Inner1, VCC on Inner2; it would not route on 2), all SMD on the top |

## DIP-24 pin map

Pin 1 is at the USB end, top left, looking down on the parts. The pins are grouped by job:
the eight input bits in order down one edge, then the I2C group in the OLED's own order;
the other edge carries the inputs PD2 and PD3, the mode inputs, USB's 5 V and the
programmer group in the ST-LINK's order. VCC and GND sit in the corners a 24-pin 74xx uses
(24 and 12), with a second pair (11, 22) so each edge has its own.

```
               ┌──── USB-C ────┐
        D0   1 │●             │ 24  VCC    ┐
        D1   2 │              │ 23  SWIM   │ ST-LINK:
        D2   3 │              │ 22  GND    │ RST GND SWIM 3.3V
        D3   4 │              │ 21  NRST   ┘
        D4   5 │              │ 20  5V USB
     D5 RX   6 │   Wren 24    │ 19  NC
     D6 TX   7 │              │ 18  NC
        D7   8 │              │ 17  INV
  ┌    SDA   9 │              │ 16  BAR
  │    SCL  10 │              │ 15  HEX
  │    VCC  11 │              │ 14  PD3
  └    GND  12 │   OLED row   │ 13  PD2
  OLED: GND VCC SCL SDA
               └──────────────┘
```

The silk names the 8 input bits **D0-D7**, as the OLED Thing's does (`docs/OledThing.md`
calls them b0-b7). Every other port pin is named in full (PD2, PD3, PA1...), never a bare
"D2", so D2 the bit (PC5) is never mistaken for port pin PD2.

| DIP | Silk | Chip pin (TSSOP-20) | Function |
|---|---|---|---|
| 1 | D0 | PC7 (17) | Input bit 0 |
| 2 | D1 | PC6 (16) | Input bit 1 |
| 3 | D2 | PC5 (15) | Input bit 2 |
| 4 | D3 | PC4 (14) | Input bit 3 |
| 5 | D4 | PC3 (13) | Input bit 4 |
| 6 | D5 RX | PD6 (3) | Input bit 5; UART1 RX, from the CH343P through 1 kΩ |
| 7 | D6 TX | PD5 (2) | Input bit 6; UART1 TX, to the CH343P through 1 kΩ |
| 8 | D7 | PD4 (1) | Input bit 7; **user LED** (active low, cut-trace J3) |
| 9 | SDA | PB5 (11) | I2C data, shared with the OLED |
| 10 | SCL | PB4 (12) | I2C clock, shared with the OLED |
| 11 | VCC | VDD (9) | The board's supply, in or out |
| 12 | GND | VSS (7) | Ground |
| 13 | PD2 | PD2 (19) | Hold input |
| 14 | PD3 | PD3 (20) | Latch input |
| 15 | HEX | PA1 (5) | Mode input, pull-up |
| 16 | BAR | PA2 (6) | Mode input, pull-up |
| 17 | INV | PA3 (10) | Mode input, pull-up |
| 18 | NC | | Spare, not connected |
| 19 | NC | | Spare, not connected |
| 20 | 5V USB | (USB VBUS) | USB's 5 V, raw: **out only** |
| 21 | NRST | NRST (4) | Reset: ST-LINK RST, DTR auto-reset |
| 22 | GND | VSS | Ground: ST-LINK GND |
| 23 | SWIM | PD1 (18) | ST-LINK SWIM |
| 24 | VCC | VDD | Supply: ST-LINK 3.3V |

- **Every chip pin is on a DIP pin** except VCAP: all 16 port pins reach the breadboard. PB4/PB5 are there so other I2C parts can
  share the bus; the OLED module carries the pull-ups (with no OLED fitted, add them).
- **D5 and D6 (PD6, PD5) are also the serial port.** Under Wren 24's kernel they are the
  USB serial lines and read 1; under the OLED Thing's kernel they are inputs, a breadboard
  signal driving them through the 1 kΩ resistors (the limitation at the top).
- **The user LED shares D7 (PD4)**, so it costs no pin. It is wired VCC → D6 → R8
  6.8 kΩ → J3 → PD4: it lights when the pin is low. With the pin high or open (the
  kernel's pull-up) there is no voltage across it, so D7 still reads 1 when left open.
  When something drives D7 low, the LED shows it, and that driver sinks **0.47 mA at 5 V,
  0.22 mA at 3.3 V** ((VCC − 1.8 V) / 6.8 kΩ); a 74HC or Mega output does not notice. The
  red NCD0805R1 is bright enough at 0.2 mA to see indoors. J3 is a cut-trace jumper (two
  pads joined by a thin trace): a knife cut takes the LED off the pin for good, no
  soldering. Why D7: not PB5 (I2C), not PD5/PD6 (the UART), not PC4, PD2 or PD3 (their
  analog inputs would read the LED's current).
- **Wren BASIC reaches it with `LEDS`**, the LED Thing's opcode ($76): on Wren 24, `LEDS 1`
  makes PD4 an output, low, and the LED lights; `LEDS 0` makes PD4 an input with its
  pull-up again (D7 back to an input). The Wren 24 kernel's opcode table ends at $76, as
  the LED Thing's does, and the compiler allows `LEDS` on both.
- **Mode inputs (HEX, BAR, INV).** The OLED Thing ties HEX and INV low with solder jumpers.
  On Wren 24 they are DIP pins with the kernel's pull-ups: a wire to GND on the breadboard
  does what the Thing's jumper does, and can be moved.
- **Programmer:** pins 21-24 are NRST, GND, SWIM, VCC, the order of the common ST-LINK V2
  dongle's RST, GND, SWIM, 3.3V pins, so a 4-way lead goes straight across. For a 5 V board
  take VCC from the dongle's 5.0V pin, or power the board from USB.

## Parts

The parts, with their designators, LCSC numbers and stock, are in
[`hardware/Wren24/Wren24_BOM.md`](../hardware/Wren24/Wren24_BOM.md), the board's parts key.

| Kind | Parts |
|---|---|
| Placed by JLC, top side | U1 STM8S103F3P6TR, U2 CH343P, U3 XC6206P332MR, J1 USB-C, D1 B5819W, D2 1N4148W, D3-D6 LEDs (PWR green, RX and TX yellow, USER red), R1-R8, C1-C9: 27 parts, 17 BOM lines, 3 Extended (U1, U2, J1) |
| Fitted by Michael | H1, H2: 1x12 turned-pin headers (the DIP rows); one 1x4 female socket in H3 (the OLED row); J2: 1x3 header and shunt |
| Copper only | J3, the USER LED's cut-trace jumper |

Turned-pin headers fit DIP sockets and breadboards; square header pins are too thick for
many sockets. A through-hole part's LCSC number is only EasyEDA's placeholder, marked "Do
not place" at an order. The STM8 stock is low: C55961 (the same chip off a cut tape) is
the fallback.

**The USB activity LEDs** need no special pins: the CH343P has none for them, so each LED
hangs from VCC through 2.2 kΩ onto a serial line that idles high, and flickers as the line
carries data. D4 (RX, data into the board) sits on the CH343P's TXD; D5 (TX, data out
of the board) on PD5 itself, on the chip's side of R4, so each LED is on a line a
push-pull output drives directly. They draw 1.4 mA at 5 V, 0.6 mA at 3.3 V, only while a
bit is low.

Left out, on purpose: a reset button (Michael's decision: DTR auto-reset, SWIM, or the
NRST pin), a polyfuse (the board draws a few mA; the host limits USB current) and USB ESD
protection (open item 14).

### TSSOP-20 or UFQFPN-20

The OLED Thing has its S003 in UFQFPN-20 (3 x 3 mm) on the back, which is part of why it is
only about 18 x 25 mm.

| | TSSOP-20 (chosen) | UFQFPN-20 |
|---|---|---|
| JLC stock today | C92081: 863; C55961: 778 | C18209: 0; C443979: 0 |
| Footprint with pads | about 6.5 x 7.3 mm | about 4 x 4 mm |
| Board saved | | about 2.5 mm of length |
| Joints | Leads visible: a bad joint can be seen and touched up | Under the body: X-ray only, no rework by Michael |

The QFN cannot be bought placed today, and 2.5 mm hardly matters on a 40 mm board.
**TSSOP-20.** (The CH343P is a QFN; no SOP part has the separate I/O supply that lets the
board run at both voltages.)

## Power: 3.3 V or 5 V

The STM8S103 runs at 2.95-5.5 V. The OLED modules take 3.3-5 V (the 0.91" and 0.96" have
their own regulator; the OLED Thing runs its 0.49" module straight from VCC up to 5.5 V).
What makes both voltages easy is the USB-serial chip: the **CH343P** takes its core supply
(VDD5) from USB's 5 V, and its TX/RX pins from its own **VIO** pin, which is wired to the
board's VCC. So its serial levels are always the chip's levels, 3.3 V or 5 V, with no level
shifter. A CH340 cannot do this: it must be wired for one voltage or the other (its V3 pin).

From WCH's CH343 datasheet (CH343DS1):

| Point | What the board does |
|---|---|
| VIO powered while VDD5 and V3 are at 0 V (USB unplugged) | Allowed: VIO draws nothing with the inputs high or open, and feeds nothing back into VDD5 or V3 |
| VBUS pin (9) | Straight to USB VBUS (6.5 V maximum, internal pull-down): the chip sleeps when USB goes |
| V3 (6) | 100 nF to GND only, since VDD5 is 5 V |
| DTR# (12) | No pull-down: a pull-down at power-up turns it into TNOW (half duplex). D2's anode is on NRST, so it pulls nothing down |
| ACT# (10), DCD#, RTS#, DSR#, CTS#, RI# | Left open (ACT# is an output; the inputs have pull-ups) |
| Windows | Windows' own CDC driver works; WCH's VCP driver is optional |

**From the DIP pins**, the board simply runs at the VCC it is given. **From USB**, the
selector J2 (a 3-pin header beside the OLED socket, with one shunt) decides:

| J2 shunt | VCC from USB | Use it |
|---|---|---|
| **5V** (pins 1-2) | VBUS through D1: about 4.6 V | USB alone, 5 V |
| **3V3** (pins 2-3) | U3 LDO from VBUS: 3.3 V | USB alone, 3.3 V |
| **Off** (parked on one pin) | None: the breadboard's VCC runs the board | On a breadboard with its own rail, 3.3 V or 5 V |

With the shunt **off**, USB still reaches the CH343P's VDD5 (and pin 20), so uploading and
debugging work, but **USB and the breadboard rail never touch**: nothing flows into the
rail from USB, or from the rail into the computer. That is the answer to back-feed: the
silk says "on a powered rail, shunt off".

| What can go wrong | What stops it |
|---|---|
| Shunt on **5V**, board on a rail | D1 stops the rail feeding the computer. A 5 V rail is fine (the higher wins); a 3.3 V rail would be pushed to 4.6 V: the silk says shunt off |
| Shunt on **3V3**, board on a 5 V rail | The rail would push back into the LDO's output: the silk says shunt off |
| Something feeds pin 20 | Pin 20 is raw VBUS, out only (open item 5) |

Why a shunt and not something cleverer: an automatic power switch (ideal-diode chips, a
second regulator) would add parts and a part number to verify for a case a shunt settles
in a second. A shunt is through-hole, costs nothing, and shows its state.

## Outline

The board lies with the USB-C at its west end, flush with the edge; H1 (DIP pins 1-12)
runs along the south edge and H2 (pins 24-13) along the north, pin 1 at the west of each.
The capture is `hardware/Wren24/Wren24.ttlproj`, the board `hardware/Wren24/EDA/Wren24.epro2`
and its layout description `Wren24.board.json`.

| Zone (from the USB end) | x, mm | Holds |
|---|---|---|
| USB | 0-8.5 | J1, centred between the pin rows; J3 beside its tails |
| USB serial and power | 8.5-21 | C4, C6, C7, C8 in a column; U2 with U3 above it; D1, C5 below; R1-R4 in a column |
| Chip | 21-28 | U1; D2, C1, C2 below it; C3, C9, D3, R5 above |
| LEDs | 28-34 | D4-D6 and R6-R8 in three columns |
| Supply selector | 35.6 | J2, between the last DIP pins |
| OLED row | 38.7 | H3 |

- **43.18 x 17.78 mm**: the pin rows 1.27 mm from each long edge, 15.24 mm apart. The 12
  pins span 27.9 mm (a DIP-24 body is 30.5 mm), pin 1 at 8.89 mm from the USB end, so the
  names of pins 1 and 24 clear the USB-C's plated slots on the back. In a DIP socket both
  ends overhang.
- **Every SMD part on the top**, 2.6 mm or more from the edges, at JLC's spacing or more,
  each capacitor's silk 1.55 mm or more from its IC's (TTLSim's checks).
- **The OLED row stands past the DIP pins**, so the pin names at that end keep their room,
  and the module lies back west over the board from them, face up. A standard female
  socket (8.5 mm) holds it clear of the SMD parts, the USB-C plug and J2's shunt (a shunt
  stands 8.5 mm; the module's own header puts its board about 11 mm up). To move the
  shunt, unplug the module.
  - 0.49" (64x32): over the LEDs and U1.
  - 0.96" (128x64, about 27 x 27 mm): over most of the board, about 5 mm past each long
    edge, above the breadboard wires beside it.
  - 0.91" (128x32, about 38 x 12 mm, pins on a short end): to about the USB end.
- **VCC/GND order.** H3 is GND, VCC, SCL, SDA, the order most modules use, as are DIP pins 12-9; the
  back's silk names each hole. A module printed VCC, GND, SCL, SDA must not go in it.
- **No SMD part under a through-hole part**, so the header and socket legs have only solder
  joints on the back.
- **3D view as fitted.** In EasyEDA's 3D view H1 and H2 hang below the board, pins down, as
  they go into a breadboard (the description's `under3d`); J2 stands on top with its shunt; H3
  shows only its holes (`no3d`), since its socket and module vary.

### The route

Four layers (JLC04161H-7628): signal on Top and Bottom, a GND plane on Inner1, VCC on
Inner2. Routed by Michael in Freerouting from `Wren24.dsn` and written into the board from
`Wren24.ses`:

| Figure | Value |
|---|---|
| Tracks | 540 segments, about 0.8 m, all 0.2 mm |
| Vias | 83, 0.45 mm on a 0.2 mm drill (JLC's free small via) |
| Nets joined by their own copper | 33 of 33 |
| Clearance under 0.152 mm | none |
| Planes | GND and VCC each one piece; every pin of theirs on its plane |
| Routing boundary | 0.3 mm inside the edge |

J3's two sides are routed as separate nets, with a keep-out over the link, so no track
bypasses the cut; its pads are on the top alone, and both D7 tracks reach them there. The
board then lays the link as a D7 track and names both sides D7, so EasyEDA sees one connected
net. TTLSim's layout pass, `check` (given the capture, so it measures every decoupler) and the
routed check are clean on the routed board, and again on the board as Michael saved it from
EasyEDA. The Gerbers: outline 43.18 x 17.78 mm, 83 vias, 35 plated holes besides them (the
headers and the USB-C shell), 2 unplated (the USB-C pegs), both planes filled in one piece. The 3D view (bottom silk, the USB-C, the headers)
has been checked by Michael.

## Silk

The board is too narrow for TTLSim's house silk on the top, so it uses TTLSim's bottom silk
(the description's `bottomSilk`): the back carries, mirrored, every DIP pin's name beside
its pin, each header's designator and name (`H1  PINS 1-12`, `J2  USB SUPPLY` with its ends
`5V` and `3V3`, `H3  OLED` with `GND`, `VCC`, `SCL`, `SDA` beside its holes, `J3  LED CUT`)
and the board's name. The top keeps the designators that fit beside their parts.
By Michael's rule for every board, a JLC-placed SMD part carries only its designator, with
no value: JLC places those parts from the BOM and CPL. The through-hole parts keep their
designator and name on the back. `Wren24_BOM.md` lists every part's value for the order.
The Tigger has no room.

### Sizes compared

| Board | Size | Pins |
|---|---|---|
| OLED Thing | about 18 x 25 mm | 0.1" pins on all four sides; S003 (UFQFPN-20) and 3 caps on the back, OLED on the front |
| Blue STM8S103 board | about 18 x 36 mm (estimated from its two 10-pin rows and end header) | Two 10-pin rows, a 4-pin SWIM header across the far end |
| Wren 24 | 17.8 x 43.2 mm | DIP-24 on the long edges only; SMD on top only |

### One side or two

| | Top side only (chosen) | Both sides |
|---|---|---|
| JLC service | Economic PCBA | Standard PCBA (Economic is top side only) |
| Setup fee | $8.18 | $51.12 ($25.56 one side) |
| Stencil | $1.53 | $16.42 ($8.21 one side) |
| Extended parts | $3 loading fee each (4 here) | Standard charges feeder loading on Basic parts too |
| Board | 17.8 x 43.2 mm | about 17.8 x 35 mm |
| TTLSim tools | Work as they are | `check` and the pass fail "SMD part on the bottom": tool work first |

The fees are from JLC's "PCB assembly price" help page, read 2026-12-07, not from a quote:
the order page has the last word. About $58 more per order for about 7 mm less board.
**Top side only.**

## Compared with the common blue STM8S103 board

| | Blue STM8S103F3 board | Wren 24 |
|---|---|---|
| Shape | Two 10-pin rows, plus a 4-pin SWIM header across the end | DIP-24, 0.6", all pins on the two long edges |
| Chip | STM8S103F3, TSSOP-20 | The same |
| USB-C | Power only | Power **and** programming (CH343P) |
| Supply | AMS1117-3.3: chip at 3.3 V | 3.3 V or 5 V, chosen by a shunt (or the rail's own VCC) |
| Program upload | SWIM only | SWIM once, then USB |
| OLED | None | 4-pin socket for 0.49", 0.91", 0.96" modules |
| Mode inputs | Bare pins | HEX, BAR, INV named, with pull-ups in the kernel |
| LEDs | PWR, and TEST on PB5 (fights I2C SDA) | PWR, USB RX and TX, a user LED shared with D7; nothing on PB5 |
| Reset | Tact button | No button: DTR auto-reset over USB; NRST on pin 21 |
| Pin order | Chip order round the package | Grouped by job: D0-D7 in order, I2C in the OLED's order, the programmer in the ST-LINK's |

## Firmware

### Space: the OLED kernel's room

Measured with Wren.Asm. The OLED board's fonts sit in 16 blocks of their own between
the info block and the store ($9280-$967F):

| Kernel | Code ends at | Free below the info block ($9270) | Store |
|---|---|---|---|
| OLED board | $91FA | 118 | $9680, 38 blocks |
| Wren 24 | $920A | 102 | $9680, 38 blocks, the first 12 its serial code |
| LED board | $8A63 | 2,061 | $9280, 54 blocks |

The OLED kernels' code includes drawing the hand-drawn glyphs programs carry
(`docs/Bytecode.md`), so the serial code lives outside the code room: **the Wren 24 kernel
takes the room from its own program store**, in the Wren 24 build only. Wren 24's chip,
the S103, is rated for far more flash writes than the S003's 100 (10,000 in the emulator;
to be checked against the datasheet, `docs/ProjectPlan.md` open question 6), so it needs
less spare store for wear-levelling. **The Wren 24 kernel keeps its serial code in the first 12 blocks of the
program store** ($9680-$997F, 768 bytes): its FAT marks them $FD ("kernel") and its UBC
lock covers them (102 blocks), so programs on Wren 24 get 26 blocks (1,664 bytes; the
OLED board's own program is 963, 16 blocks). Only a Wren that knows FAT version 3 uploads to such a
board, and it plans around the $FD blocks. One thing is open: the FAT's 8-bit write counts
stop at 255, after which wear-levelling picks the lowest blocks every time, which matters
only on the S103.

### The kernel's serial code

Built and tested in the emulator (`firmware/kernel/Serial.inc`, `tests/Wren.Script.Tests/Wren24SerialTests.cs`):

| | Wren 24's kernel |
|---|---|
| Main code | The OLED board's, ending at $8FDF: 657 bytes under the info block. Wren 24 adds 16 bytes there: the hook in `vm_next`, `uart_init`'s call, D5/D6 reading 1, and `LEDS` in the opcode table |
| Fonts | The OLED board's, at $9280-$967F |
| Serial code | In the store's first 12 blocks' 768 bytes ($9680-$997F): UART1, the start-up window, frames, breakpoints, stepping, `LEDS` |
| RAM | $0080-$00A7 for the serial code (frame, 8 breakpoints, flags); the kernel's other variables follow at $00A8, and its CPU stack, which holds the VM's values, is $0340-$03FF, above the call stack at $0300-$033F |
| UART1 | 115200 baud (16 MHz HSI, UART_DIV 139), receive interrupt at level 2: above the tick, below the port interrupts, so a LATCH never waits for a flash write |
| The Things | The LED Thing's kernel is byte for byte as before; the OLED Thing's changed once since, on purpose, for its fonts' blocks (`KernelHashTests`) |

A frame is a command byte, a length (0-16), that many payload bytes, and a checksum (the
sum of the rest, modulo 256). The receive interrupt collects a frame and acts on it there,
so Wren is answered while a handler runs or the program is stopped. Every answer is a frame
of the same shape. Wren sends one frame and waits for its answer before the next.

| Command | Payload | Answer |
|---|---|---|
| `H` hello | | Kernel version, board, the debug flags, `vm_fault`, then the 16-byte info block |
| `r` read | address, count | The bytes: RAM, registers, EEPROM or flash |
| `w` write | address, 1-14 bytes | RAM and registers directly; EEPROM and flash programmed, 4 bytes on a 4-byte boundary as one word. A write into the kernel's protected blocks is refused |
| `b` breakpoints | up to 8 program addresses | None clears them |
| `s` stop | | Stops before the next instruction |
| `t` step | | Runs one instruction, then stops |
| `g` go | | Runs on |
| `x` reset | | Then the chip restarts (the window watchdog); RAM is cleared by the kernel's start-up |
| (kernel to Wren) `B` | the program address | Sent when a stop, step or breakpoint stops the program |
| (kernel to Wren) `R` | | Sent as the kernel starts (after a reset or power-on); it answers frames for the next 100 ms, then loads and starts the program |
| (kernel to Wren) `!` | error: 1 checksum, 2 unknown command, 3 length, 4 write refused | |

- **Stopping** is at `vm_next`, before an instruction, as Wren's SWIM debugger stops. While
  stopped the receive interrupt still answers, so variables are read with `r` at any time.
  A step at a handler's last instruction stops at the first instruction of the next handler
  that runs. Stepping by line is Wren's work: it steps until the line changes.
- **An upload**: Wren writes `vm_fault` (with `w`) to park the dispatcher, plans the upload
  around the 12 kernel blocks (`ProgramStore.Plan`'s `reserved`), writes the blocks and the
  FAT 4 bytes at a time, then a reset. The kernel says R as it starts, answers frames for
  100 ms (a debugger sets its breakpoints and stop then, since the reset cleared them), then
  starts the program with interrupts off for a few milliseconds: a frame lost then is sent
  again after a resync.
- **Out of step**: a lost byte leaves the kernel mid-frame. Three zero bytes are a frame
  (command 0, length 0, checksum 0) that the kernel answers "!" 2; Wren sends them until it
  gets that answer, and is in step again.
- **Kernel update over USB** is not built yet (open item 20). Install kernel stays a SWIM job.

### The kernel source

- `BOARD_WREN24 equ 3`. Wren 24 shares the OLED Thing's code, so those parts are in
  `IF BOARD <> BOARD_LED`; Wren 24's own parts are in `IF BOARD = BOARD_WREN24`, and its
  serial code is `Serial.inc`, assembled at `LOADER` ($9680, the store's first block) after
  the info block and the fonts. The
  vector table puts UART1's receive vector ($8050) among the OLED's message tables.
- **Wren 24's parts never change the OLED Thing's and LED Thing's kernels**: they are all in
  `IF` blocks, and `KernelHashTests` holds both images' SHA-256, so a change to either is
  deliberate.
- Kernel opcodes do not change: the serial code is not in the opcode table; `LEDS` ($76)
  is the LED Thing's opcode.

### Wren.Link: Wren 24 over USB serial

Built and tested against the emulated board (`tests/Wren.Link.Tests/KernelDebuggerTests.cs`):

- **`SerialKernelPort`**: the CH343P's COM port at 115200 baud, opened with DTR off (DTR on
  would hold NRST low through D2); a DTR pulse resets the chip. `Find` lists the serial
  ports, WCH's (USB vendor 1A86) first.
- **`KernelLink`**: the frames, each answered before the next. One not answered is sent
  again after a resync (three zero bytes), three times, then a `LinkException`. The kernel's
  R and B frames are kept as notices. Reads go 128 bytes a frame; writes 14 bytes a frame to
  RAM, and 4-byte words (one programming cycle each) to EEPROM and flash. `Reset` pulses
  DTR, waits for R and acts in the kernel's start-up window. `UploadIfChanged`: nothing
  written when the store holds the program; otherwise a stop, `vm_fault` set, the blocks
  planned around the kernel's 12, written, the FAT last, all read back.
- **`KernelDebugger`**, with the same surface as `ThingDebugger` (`IThingDebugger`): up to 7
  breakpoint lines, one table entry kept for stepping; Step Into runs one instruction at a
  time (`t`) until a statement starts; Step Over and Step Out set a breakpoint on the call's
  return address and run to it; Run to cursor, Break All (`s`), and the variables read while
  the program runs. Start with debugging resets the chip and sets the breakpoints (and the
  stop at the first statement) in the kernel's start-up window, so they hold from the
  program's first instruction. Stopping debugging clears the breakpoints and lets it run.
- **One difference from the Things**: stepping over the end of an event handler stops at the
  first statement of the next handler that runs, where a Thing's debugger runs on.

### Wren.Emu and the app

- Wren.Emu has UART1 (8N1 at the divider's line time, TXE/TC, RXNE and overrun, IRQ 17
  and 18), the window watchdog's reset, and a `Wren24` board: an S103, the OLED as on the
  OLED Thing, UART1 to the CH343P (`FromComputer`, `ToComputer`), the user LED on D7
  behind J3.
- Wren.Script knows `Board.Wren24`: the OLED Thing's words and `LEDS`.
- The app: **Board → Wren 24, 8 inputs** builds for the OLED Thing's kernel and emulates
  Wren 24's board with all eight inputs; it is run and debugged on the real board through a
  programmer (Target → Thing on the programmer), and Install kernel puts the OLED Thing's
  kernel on. **Board → Wren 24, USB debugging, 6 inputs** builds for Wren 24 (the OLED
  Thing's words and `LEDS`) and emulates it; an OLED Thing testbench plays on it too. **Debug → Target → Wren
  24 on USB** runs (Ctrl+F5) and debugs (F5) on the board through its USB port, uploading only
  when the program changed; the port that answered last is tried first. A kernel from another
  build of Wren gives a warning in Messages: its flash is compared byte for byte, since two
  builds can share a version number. **Tools →
  Firmware… → Install kernel**, over SWIM (PicoLink or ST-LINK), puts Wren 24's kernel on an
  OLED board while Board → Wren 24 is chosen, and its FAT keeps the store's first 12 blocks
  (a program that used them is read first and written back above them).
- **Tools → Firmware… over USB**: the list names a Wren 24 on its own port (`Wren 24 on COM13
  (USB)`). Connect reads what the kernel can tell (the EEPROM size, whether the kernel is this
  Wren's build, the program's length) and **Wear report…** the store's write counts. The port is
  open only while it reads. Everything that writes flash there needs a programmer.
- **A programmer's wires taken off before Disconnect** leave the chip stopped, and NRST does not
  clear that (UM0470: SWIM_CSR is cleared only by a power-on reset). Wren says to unplug the
  board's USB cable and plug it in again.
- The emulated Wren 24 is the emulator's `Wren24` board (always the S103). Its panel names
  the inputs D7-D0, with D6 and D5 shown as TX and RX and not clickable (the serial lines
  read 1); it shows the PWR, RX, TX and USER LEDs (USER lights while D7 is low, from `LEDS 1`
  or from outside), a J3 cut box, and the mode pins as wires to GND (no jumpers).

## Where the hardware lives

`hardware/Wren24/` in Wren:

| File | What it is |
|---|---|
| `Wren24.ttlproj` | The capture, in TTLSim |
| `EDA/Wren24.epro2` | The EasyEDA Pro board: export, layout pass, route |
| `EDA/Wren24.board.json` | The layout pass's description (`edgeRails: true` for the flush USB-C) |
| `EDA/Wren24.dsn`, `EDA/Wren24.ses` | Freerouting's input and Michael's route |
| `EDA/Gerbers/` | The fab outputs from EasyEDA Pro: `Wren24.zip` (Gerbers and drills), `Wren24_BOM.csv`, `Wren24_Pick.csv` (CPL) |
| `Wren24_BOM.md` | The parts table above, kept current |

The tools are TTLSim's (sillycowvalley/TTLSim): its capture and headless EasyEDA export,
`reggie16-layout pass`, `check` and `smd-place`, and the `board-round` skill, with
`Documentation/PCB_LAYOUT_GUIDELINES.md` (USB-C, Surface-mount parts, Ordering at JLC).
TTLSim knows the USB-C, TSSOP-20, SOT-23, SOD-123 and 0805 footprints already; it has no
STM8S103, CH343P (QFN-16) or XC6206 part yet (open item 3).

## Phases after approval

| # | Phase | Who | Gate | When |
|---|---|---|---|---|
| 2 | Capture, export, layout pass (`board-round` steps 1-6) | Claude | Export clean (no `EDA`/`TTL` warnings); `check` clean: SMD on top, 2.5 mm from edges, USB-C flush with edge rails | Done |
| 3 | Route, DRC, fab outputs (`board-round` steps 7-11) | Michael routes; Claude checks the routed board | Routed check (every net, every supply pin), DRC, Gerbers checked; Gerbers, BOM and CPL in `hardware/Wren24/EDA/Gerbers/` | Done |
| 4 | Kernel: `BOARD_WREN24`, serial loader, debug hooks, `LEDS`; Wren.Emu UART and `Wren24` board | Claude | OLED and LED kernel hashes unchanged; all tests pass; emulator tests: upload, run, breakpoints, step, variables, user LED, kernel update over the emulated UART | Done but the kernel update (open item 20) |
| 5 | Wren.Link `KernelLink`, `KernelDebugger`, `FakeWren24` | Claude | Wren.Link.Tests pass against `FakeWren24` | Done |
| 6 | App: Board **Wren 24**, Target **Wren 24 on USB** | Claude | App tests pass | Done; Michael tries it on Windows |
| 7 | Bring-up on the real board (`Wren24_BringUp.md`) | Michael, with Claude reading the results | Every step's figures within their limits; open items 4, 7, 8, 9, 15 and 17 settled | Boards here; not started |

Phase 3 ended in an order (2026-12-08):

| Order | |
|---|---|
| Panel | 2 x 4 boards, 86.36 x 81.12 mm, V-cut, 5 mm edge rails top and bottom (JLC's minimum panel is 70 x 70 mm) |
| Quantity | 2 panels, 16 boards, all assembled on the top |
| Not placed | H1, H2, H3, J2 (Michael fits them); J3 is copper only (JLC's "J3 designator don't exist in the BOM file": Continue) |
| Placement | Corrected by hand in JLC's preview: U3 and U2 90° clockwise, D3-D6 180°. TTLSim's CPL put them out (SOT-23, QFN-16, LED0805); its fix is TTLSim's `claude/cpl-rotation` |

Phase 7, bring-up on the real board, is [`Wren24_BringUp.md`](Wren24_BringUp.md): inspection
and resistance, first power, the shunt, the headers, SWIM and the 8-input kernel, the inputs
from a Mega, the USB kernel (upload, debugging, the bit time, DTR reset), the user LED, and a
breadboard supply.

## Open items

<!-- 1 retired -->

2. **Store blocks for the serial code.** Wren 24 keeps 12 of its 38 store blocks for its
   serial code (FAT value $FD), leaving programs 26. The code room (102 bytes free on Wren
   24) is too small to hold the serial code instead.

<!-- 3 retired -->

4. **D5 and D6 under the two kernels** (the limitation at the top). Under Wren 24's kernel
   they read 1. Under the OLED Thing's kernel they are inputs; at bring-up, check that a
   74HC or Mega output low on D5 reads 0 with USB plugged in (the CH343P's TXD holds it high
   through 1 kΩ), and that D6 reads both levels with the CH343P powered and unpowered
   (`Wren24_BringUp.md` step 6).
5. **Pin 20 (5V USB) can be fed by mistake.** Feeding it from a breadboard supply would push
   into the computer's VBUS. Keep it (useful for powering the breadboard from USB) or make
   it NC?
6. **J2 left on a powered rail.** With the shunt on 5V or 3V3 while a rail also feeds VCC,
   the two supplies meet (Power, above). The silk says "on a powered rail, shunt off".
7. **HSI accuracy at 115200 baud** (at bring-up: step 7.4). The HSI is trimmed to
   1 % at 25 °C and drifts with temperature; UART wants under about 3 %. 57600 is the fallback.
8. **Auto-reset from DTR.** Windows may toggle DTR when a port opens, resetting the board,
   and another terminal program may hold it in reset. Wren drives DTR itself. The CH343P's
   DTR pin is checked against WCH's datasheet at capture; on the board at bring-up, step 7.5.
9. **The OLED's orientation** (at bring-up: steps 5.4 and 5.5). The kernel flips the display
   for the OLED Thing's module, which is mounted turned 180°. On Wren 24 the module may need the other way: a Wren 24
   `IF` block if so, found then.
10. **Larger OLEDs.** The kernel stays 64x32 in this project. 128x32 and 128x64 modules fit
    the board but show the 64x32 picture in their corner until later kernel work.
11. **A VCC-first OLED module.** H3 takes GND-first modules only; a module printed VCC, GND,
    SCL, SDA plugged in reverses its power. The silk names each hole.
12. **Support the blue board directly?** It has the same chip. Wren already emulates it with
    an OLED wired on (Board → Development board). With a USB-serial dongle on PD5/PD6 and
    an OLED on PB4/PB5 it could run the Wren 24 kernel unchanged: a later Board choice.
13. **Stock** for a reorder. STM8: 863 at JLC on 2026-12-07 (C92081), 778 of C55961.
    CH343P: 15,003.
14. **No USB ESD protection.** Normal for a hobby board; a USBLC6-2 (SOT-23-6) would add a
    line and some room if wanted.
15. **Board detection.** Install kernel tells the OLED Thing from the LED Thing; Wren 24 and
    an OLED Thing both answer with an OLED. The Board menu's choice decides, and Install
    kernel checks the chip's 640 B EEPROM (an S103) before writing a Wren 24 kernel.
<!-- 16 retired -->

17. **The RX LED (D4) with USB unplugged.** With VIO powered and VDD5 not, WCH's datasheet says VIO
    draws nothing and feeds nothing back, but not what TXD does; if it sat low it would light
    the RX LED steadily. Checked at bring-up (steps 5.1, 6.3 and 9.1).

<!-- 18 retired -->

<!-- 19 retired -->

20. **Kernel update over USB.** Not built. The UBC option byte protects the kernel and the
    serial code from firmware writes, and a change to it counts only after a reset, so an
    update needs the protection lifted, a reset, a small updater in RAM writing the new
    kernel, then the protection set again. About 160 bytes; the serial code has about 140 left.
    Until then a new kernel goes on over SWIM, as on the Things.

<!-- 21 retired -->
