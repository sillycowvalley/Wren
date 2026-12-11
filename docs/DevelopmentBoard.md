# The development board

A blue STM8S103F3P6 "minimum core board" (USB-C, RST button, PWR and TEST LEDs) on a
breadboard, wired to a 0.49" 64x32 SSD1306 OLED module on I2C. Its chip pins are used as
on the OLED board (`docs/OledThing.md`), so it runs the OLED board's kernel and every
program in `programs/OledThing` unchanged: same screen, same fonts, same pins.

In the app it is hidden (it has no USB, so Wren 24 replaces it): choose the Board menu's
**"OLED Thing"** for it. `OfferedBoards.ShowUnfinishedBoards` true shows Board → Development board,
whose emulator shows the module the way it sits here.

## The core board's pins

Silk as on the board. It sits in breadboard columns 1 to 10, USB-C at column 1; one row of
pins in row H (left of the channel), the other in row D.

| Column | Row H | Wren's name | Row D | Wren's name |
|---|---|---|---|---|
| 1 | D3 | PD3 (latch) | D4 | b7 |
| 2 | D2 | PD2 (hold) | D5 | b6 |
| 3 | D1 | SWIM | D6 | b5 |
| 4 | C7 | b0 | RST | NRST |
| 5 | C6 | b1 | A1 | HEX |
| 6 | C5 | b2 | A2 | BAR |
| 7 | C4 | b3 | GND | |
| 8 | C3 | b4 | 5V | USB 5 V, in to the regulator |
| 9 | B4 | SCL | 3V3 | the chip's supply |
| 10 | B5 | SDA | A3 | INV |

At the board's far end (beyond column 10) a 4-pin right-angle header carries 3V3, SWIM, GND
and NRST: the programmer plugs onto it.

- **USB-C gives power only.** It feeds a 3.3 V regulator; there is no USB serial chip.
- **TEST LED** sits on B5 (SDA) and lights while SDA idles high. The OLED works with it
  in place.
- **A stuck OLED** shows a screen of random dots and ignores the chip, even after RST: it
  was left halfway through a transfer, holding SDA low. A power cycle frees it.
- b0-b7 left open read 1: the kernel turns their pull-ups on.

## Wiring

The breadboard sheet, every wire by hole: [Infographics/DevelopmentBoard_Breadboard.png](Infographics/DevelopmentBoard_Breadboard.png).

Everything runs at 3.3 V. Use one power source: the ST-LINK's 3.3 V, with USB-C unplugged.

| From | To | Wire |
|---|---|---|
| Core board 3V3 (A9) | Right + rail (A+9) | Red |
| Core board GND (A7) | Right − rail (A−7) | Black |
| OLED VCC (J23) | Left + rail (J+23) | Red |
| OLED GND (J22) | Left − rail (J−22) | Black |
| Core board B4 (J9) | OLED SCL (J24) | Green |
| Core board B5 (I10) | OLED SDA (J25) | Violet |
| Rail bridges at the top | + to +, − to − | Red, black |
| ST-LINK pin 1 RST | Core header NRST | Blue |
| ST-LINK pin 3 GND | Core header GND | Black |
| ST-LINK pin 5 SWIM | Core header SWIM | Yellow |
| ST-LINK pin 7 3.3V | Core header 3V3 | Red |

The OLED module carries its own I2C pull-ups. The maintainer's module reads SDA SCL VCC GND
from the pin furthest from the USB-C end; other makers' differ, so read the silk.

## Which way up

The module sits the other way up from the OLED board's, so the kernel's picture shows upside
down. A program for this board turns it upright first:

```
ON START
  FLIP 1
END ON
```

The emulator under the Board menu's "OLED Thing" shows the OLED board's way up, so there a program with
FLIP shows upside down.

## Bench check

1. Board → "OLED Thing". Tools → Firmware… → Install kernel.
2. The screen shows **Wren** in the middle.
3. Open `programs/OledThing/OledThing.bas`, Debug → Target → "Thing on the programmer", F5.
   The screen shows **FF** above eight filled cells.

## Open items

1. **FLIP after a stuck bus.** If a transfer to the OLED fails, the kernel sets the OLED up
   again with the OLED board's orientation, and the picture turns upside down until the program
   runs FLIP again.
2. **S103 or S003?** These boards are sold with either chip; read the chip's top marking.
   The maintainer's reads STM8S103F3 (despite a bag saying "003F3P6"): flash rated for
   far more writes than an S003's ~100, and 640 B of EEPROM. Both run the same kernel.