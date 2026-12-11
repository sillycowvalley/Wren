# Wren

<img src="src/Wren.Ui/Assets/wren.png" alt="Wren, a small brown bird with its tail cocked up" width="160" align="right" />

A development environment for STM8S003F3-class microcontrollers, in C#: a Windows app
on .NET 8, and the same screens in the browser on .NET 10. Its targets are the Digicool
Things "8-bit OLED Thing" and "8-bit LED Thing"; a development board (an S103 core board
and an OLED module) is supported but hidden in the app for now.

Wren is not affiliated with STMicroelectronics or Digicool Things. STM8, ST-LINK and
SWIM are ST's names, used here to describe compatibility.

## Download

Windows builds are on the [Releases](https://github.com/sillycowvalley/wren/releases) page: a
zip to unzip and run, with nothing to install. A release is made when its notes,
`docs/ReleaseNotes/<version>.md` (such as `v0.1.0-beta.1.md`), reach main:
`.github/workflows/release.yml` runs the tests, publishes Wren self-contained for 64-bit
Windows, checks it starts, and creates the release and its tag with the zip. A version with
a suffix makes a pre-release. Pushing a version tag by hand makes one too.

Wren also runs in the browser, with nothing to install and no account:
**https://sillycowvalley.github.io/Wren/**. See [Wren on the web](#wren-on-the-web).

## What is in it

- **Wren**: the app. You edit a Wren BASIC program in it (File and Edit menus, Notepad
  style) and build, run and debug it with Visual Studio's keys: F7 builds, F5
  starts debugging (building first if the program changed), Ctrl+F5 runs without
  debugging, Shift+F5 stops, F9 toggles a breakpoint, Ctrl+Shift+F9 deletes them all, and while it is paused F11, F10
  and Shift+F11 step into, over and out and Ctrl+F10 runs to the cursor. **Debug → Target** chooses where: the
  emulated Thing chosen in **Board** (its OLED or LEDs, the inputs and pins, the current line,
  variables and the flash write counts), or a real Thing on the programmer, where the same keys upload the
  program only if it changed, run it and debug it on the chip (two breakpoints at a time).
  **Tools → Firmware…** sets a Thing up. A program saved from another editor reloads
  by itself.
- **Wren BASIC**: the Thing's language. Programs react to events (`ON CHANGE`,
  `ON LATCH PD3 RISING WHILE PD2 LOW`, `ON EVERY 100` ...) and draw with statements
  such as `HEX`, `BITS`, `TEXT` and `BOX`. See [docs/Design.md](docs/Design.md), and the
  one-page [quick reference](docs/Infographics/Wren_BASIC_Quick_Reference.png).
- **The kernel**: the Thing's firmware in STM8 assembly: the bytecode VM, graphics,
  the TINY and SMALL fonts, events and loading the program. NORMAL and LARGE are
  hand-drawn glyphs that each program carries; every character is on the
  [Font Reference](docs/Infographics/Font_Reference.png). Programs live in a wear-levelled store
  described by a table in EEPROM.
- **Wren.Script**: the BASIC compiler and the debugger's engine.
- **Wren.Asm**: an STM8 assembler using ST's instruction syntax. It writes Intel HEX
  and S-records, which ST Visual Programmer can load.
- **Wren.Emu**: an STM8 emulator with the SSD1315 OLED, the OLED Thing and the LED Thing.
- **programs/**: Wren BASIC programs, a folder for each Thing. `OledThing/OledThing.bas` and
  `LedThing/LedThing.bas` are the two Things' own behaviour; each folder also has two
  scanner demos, `KnightRider.bas` and `Cylon.bas`; the OLED Thing's has `Snake.bas` and
  `Pong.bas`, which play themselves, `SevenSegment.bas`, the inputs in seven-segment
  digits at any of four angles, `RotatedHex.bas`, the same in a smoothed font of its own, and `FontViewer.bas`, which steps
  through the kernel's font a character at a time (PD3 on, PD2 back). **Board → LED Thing** builds for the
  LED Thing (`LEDS`, the mode pins `M0`-`M2`).
- **art/**: the wren, as hand-written SVG sources: `wren.svg` (the full drawing),
  `wren-icon.svg` (simplified for small icons), `wren-16.svg` (hand-placed 16 x 16 pixels)
  and `wren-oled.svg` (1-bit, as the 64 x 32 OLED would show it). The PNGs and the `.ico`
  the app uses are in `src/Wren/Assets`. `art/Glyphs` holds the hand-drawn NORMAL and
  LARGE glyphs ([sheet](docs/Infographics/Glyphs.png)).

- **Wren.Link**: programming a real Thing through an ST-LINK V2 (Windows, WinUSB) or a
  Raspberry Pi Pico or RP2040 Plus running Wren's PicoLink sketch ([docs/PicoLink.md](docs/PicoLink.md)): install
  the kernel, upload programs through the FAT, read the wear history. Only blocks that
  change are written. In Wren: **Tools → Firmware…**.

- **Wren.Ui**: Wren's screens (the main window, the Firmware and Wear windows, the dialogs,
  the Windows 7 look), shared by the Windows app (**Wren**) and the browser (**Wren.Browser**).
  What differs between the two (files, settings, windows, how a board is reached) is behind
  `IWrenPlatform`.
- **Wren.Browser**: Wren on the web (below).

See [docs/ProjectPlan.md](docs/ProjectPlan.md).

## Wren on the web

The same app, menus and dialogs as on Windows, in the browser (Avalonia drawn by
WebAssembly), at https://sillycowvalley.github.io/Wren/. Nothing to install, no account.

What differs is only around the File menu:

- Programs are kept in this browser's cache (its local storage, for that site only). **Open…** and
  **Save As…** list the programs kept in this browser's cache; Open can delete one.
- **Examples ▸ OLED Thing ▸ / LED Thing ▸** opens a copy of any program from `programs/`, as
  the Arduino IDE does.
- **Open from this computer…** takes .bas files, or a zip of them; **Download this
  program…** and **Download all programs (zip)…** save to the computer. Clearing the
  browser's site data clears the programs kept in this browser's cache, so download a zip to keep.
- No Exit (the browser closes the tab) and no log folder (Tools → Copy diagnostic log works).

Also:

- Chrome and Edge offer to install it as an app (the install button in the address bar):
  then Wren opens in its own window, with its own icon.
- The other windows (Firmware, Wear, the dialogs) are panels over the page: drag them by the
  caption, resize them from the corner.
- Text is in Selawik and code in Cascadia Mono, Microsoft's open fonts made to match Segoe UI
  and Consolas, which a browser cannot carry (`src/Wren.Browser/Assets/Fonts`, with their
  licences).
- Help's quick reference and the Firmware window's wiring sheets open on their own in a new
  tab.
- Ctrl+N is the browser's own (a new window): use File → New.
- A real board is reached through an ST-LINK V2 on USB, in Chrome or Edge (WebUSB; Firefox
  and Safari have none): Debug → Target → Thing on the programmer, and Tools → Firmware…, as on
  Windows. The browser asks which ST-LINK the first time. On Windows the ST-LINK needs ST's
  ST-LINK driver, as for the Windows app; close the Windows app first, since only one program
  can hold the ST-LINK. Wren 24 on USB and the Pico programmer need the Windows app.
- The emulator runs at about a quarter of the Windows app's speed (AOT build).
- JavaScript: `src/Wren.Browser/wwwroot/main.js` starts .NET, and `stlink.js` passes the
  ST-LINK's bytes, as browsers give USB to JavaScript alone. The protocols are Wren.Link's C#.

`.github/workflows/web.yml` publishes it to GitHub Pages whenever main changes what it is
built from. To try it in Visual Studio, see [Building](#building).

## Building

Open `Wren.sln` in Visual Studio 2022 (with the .NET 8 SDK), set **Wren** as the startup
project and run it. The tests are in Test Explorer.

The browser version has its own solution, as it needs .NET 10: open `Wren.Browser.sln` in
Visual Studio 2026 (with the .NET 10 SDK and, from the Visual Studio Installer's Individual
components, ".NET WebAssembly build tools"). **Wren.Browser** is the startup project; run it
and Visual Studio opens it in the browser.

Wren remembers its window positions and sizes, the width of the column beside the program,
the Board choice, the last programmer connected to and the last program opened in
`%AppData%\Wren\Settings.json`. Delete that file to go back to the defaults.

## Wren BASIC at a glance

The whole language on one page: the events, statements, drawing and fonts, numbers, pins
and limits, for both Things. In Wren it is **Help → Wren BASIC quick reference**.

[![The Wren BASIC quick reference](docs/Infographics/Wren_BASIC_Quick_Reference.png)](docs/Infographics/Wren_BASIC_Quick_Reference.png)

## A taste of Wren BASIC

```
' Two rows: PD3 latches the top one, PD2 the bottom one
DIM top, bottom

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
  HEX 0, 0, top, 2, NORMAL
  HEX 0, 16, bottom, 2, NORMAL
  BITS 30, 2, 32, 12, top
  BITS 30, 18, 32, 12, bottom
  SHOW
END SUB
```

## Assembler syntax

Instructions follow ST's PM0044 manual: `ld a,#$12`, `ld a,($10,x)`, `ld a,[$80.w]`,
`ldw x,([$80.w],y)`, `btjt $5001,#3,label`. Numbers are `$FF` or `0xFF` (hex), `%1010`
(binary), `255` or `'A'`. Expressions use `+ - * / % & | ^ ~ << >>` and `HIGH()`,
`LOW()`, `PAGE()`.

```
        include "stm8s003.inc"
COUNT   equ 10

        org $8000
        int start           ; reset vector

        org $8080
start:  ldw x,#COUNT
loop:   decw x
        jrne loop
        bset PD_ODR,#3
        jra start

table:  dc.b 1,2,3,"text"
        dc.w $1234
buffer  ds.b 16
```

A label starts in column 1 (the colon is optional there) or ends with a colon.
Directives: `ORG`, `DC.B`/`DB`, `DC.W`/`DW`, `DS.B`/`DS`, `DS.W`, `EQU` or `=`,
`INCLUDE`, `RELAX` (from there on `JP` and `CALL` become 2-byte `JRA`/`CALLR` where the
target is in reach), `END`. Placing two things at the same address is an error.

## Licence

MIT. See [LICENSE](LICENSE). Some files are others' work under their own terms:
- `firmware/PicoLink`'s `swimlib.c`, `swim.h` and `swim.pio.h`: Richard Hulme's pico-swimlib,
  BSD 3-Clause (`LICENSE-pico-swimlib.txt`).
