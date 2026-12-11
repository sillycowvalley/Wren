# The development board

A blue STM8S103F3P6 "minimum core board" (USB-C, RST button, PWR and TEST LEDs) on a
breadboard, wired to a 0.49" 64x32 SSD1306 OLED module on I2C. Its chip pins are used as
on the OLED Thing (`docs/OledThing.md`), so it runs the OLED Thing's kernel and every
program in `programs/OledThing` unchanged: same screen, same fonts, same pins.

**In the app it is hidden:** Board → Development board (STM8S103F3) shows only with
`OfferedBoards.ShowUnfinishedBoards` true. Until then, choose Board → OLED Thing for it.

## The core board's pins

Silk as on the board, the USB-C end at breadboard row 1.

| Row | Left side | Wren's name | Right side | Wren's name |
|---|---|---|---|---|
| 1 | D4 | b7 | D3 | PD3 (latch) |
| 2 | D5 | b6 | D2 | PD2 (hold) |
| 3 | D6 | b5 | D1 | SWIM |
| 4 | RST | NRST | C7 | b0 |
| 5 | A1 | HEX | C6 | b1 |
| 6 | A2 | BAR | C5 | b2 |
| 7 | GND | | C4 | b3 |
| 8 | 5V | USB 5 V, in to the regulator | C3 | b4 |
| 9 | 3V3 | the chip's supply | B4 | SCL |
| 10 | A3 | INV | B5 | SDA |

- **USB-C gives power only.** It feeds a 3.3 V regulator; there is no USB serial chip.
- **TEST LED** sits on B5 (SDA): it flickers while the screen updates. Harmless; if I2C
  ever misbehaves, remove it.
- b0-b7 left open read 1: the kernel turns their pull-ups on.

## Wiring

The breadboard sheet, every wire by hole: [Infographics/DevelopmentBoard_Breadboard.png](Infographics/DevelopmentBoard_Breadboard.png).

Everything runs at 3.3 V. Use one power source: the ST-LINK's 3.3 V, with USB-C unplugged.

| From | To | Wire |
|---|---|---|
| Core board 3V3 (row 9, left) | Left + rail (red stripe) | Red |
| Core board GND (row 7, left) | Left − rail (blue stripe) | Black |
| OLED VCC | + rail | Red |
| OLED GND | − rail | Black |
| Core board B4 (row 9, right) | OLED SCL | Any colour |
| Core board B5 (row 10, right) | OLED SDA | Any colour |
| ST-LINK pin 5 SWIM | Core board D1 (row 3, right) | Yellow |
| ST-LINK pin 1 RST | Core board RST (row 4, left) | Blue |
| ST-LINK pin 3 GND | − rail | Black |
| ST-LINK pin 7 3.3V | + rail | Red |

The OLED module carries its own I2C pull-ups. The maintainer's module reads SDA SCL VCC GND
from the pin furthest from the USB-C end; other makers' differ, so read the silk.

## Bench check

1. Board → OLED Thing. Tools → Firmware… → Install kernel.
2. The screen shows **Wren** in the middle.
3. Open `programs/OledThing/OledThing.bas`, Debug → Target → Thing on the programmer, F5.
   The screen shows **FF** above eight filled cells.

## Open items

1. **Which way up.** The OLED Thing's kernel turns the picture 180° (its module is
   mounted rotated). On the breadboard the picture may come out upside down; then a
   flipped kernel build for this board is the fix, decided at the bench.
2. **S103 or S003?** These boards are sold with either chip (the maintainer's bag says
   "003F3P6"); read the chip's top marking. Both run the same kernel, but an S003's flash
   is rated for about 100 writes, an S103's for far more.
