# Wren: working rules

Wren is a public (MIT) C# / .NET 8 development environment for STM8S003F3-class
microcontrollers, driven through an ST-LINK V2 or a Pico over SWIM. Its targets are the
Digicool Things "8-bit OLED Thing" and "8-bit LED Thing". See `docs/ProjectPlan.md`.

## Working with the maintainer
- Everything that lands in the repository is C#, plus STM8 assembly for firmware, and
  Arduino sketches: the Pico programmer (`firmware/PicoLink`, using pico-swimlib's BSD
  SWIM code; also shipped as a .uf2), and Arduino Mega signal sources for the
  instrument programs (`firmware/LatchFeeder`, `firmware/LogicSource` and the like; the
  maintainer compiles them in the Arduino IDE). No Python, no JavaScript, no leading
  underscore in names.
- The maintainer works on Windows: Visual Studio, Test Explorer, GitHub Desktop. Steps
  written for him are GUI steps, never command lines.
- He reviews and merges everything into main. Never push to main.
- Decisions of substance are his: ask with AskUserQuestion, recommendation first.
- Documents state current truth and open issues, never a change log.
- "rt" means "Roger that".
- Keep answers simple and direct: fewer words, each carrying meaning. The answer or the
  action first, in a line ("Merge #41. It will cause release of 1.0."); details only if
  he asks.

## Public-repo rules
- Wren never carries Digicool's factory firmware: the Firmware window fetches it from Digicool's
  GitHub at run time (`DigicoolFirmware`). Tests record what it showed instead. Never commit
  Digicool's firmware or artwork.
- Keep ST's names (STM8, ST-LINK, SWIM) out of the project's own names. Using them to
  describe compatibility is fine.

## Layout
- `src/Wren.Ui` (the app's screens, shared), `src/Wren` (the Windows app around them),
  `src/Wren.Browser` (the same screens in the browser, in its own `Wren.Browser.sln` as it
  needs .NET 10, published to GitHub Pages by `web.yml`; what differs is behind `IWrenPlatform`), `src/Wren.Asm`, `src/Wren.Emu`, `src/Wren.Script` (BASIC
  compiler, FAT, debugging session), `src/Wren.Link` (ST-LINK V2 over WinUSB or a Pico
  over serial, SWIM, kernel install and program upload); tests in `tests/`.
  `tests/Wren.Link.Tests` has a simulated ST-LINK (`FakeStLink`) and PicoLink sketch
  (`FakePico`) that answer from the emulator.
- Wren.Link's protocol comes from the open-source stm8flash and OpenOCD (both GPL): read
  them for the protocol, never copy their code into this MIT repository.
- `firmware/kernel/` (the kernel, STM8 assembly), `firmware/include/stm8s003.inc`,
  `firmware/demo/HexDemo.asm` (an early test program), `firmware/PicoLink` (Wren's Pico
  programmer sketch and its .uf2; its wiring is in `docs/PicoLink.md`), and the Arduino Mega
  signal sources for the instrument programs (`firmware/LatchFeeder`, `firmware/LogicSource`, ...; each one's wiring
  is in its opening comment).
- `programs/` holds Wren BASIC programs in a folder for each board (`programs/OledThing`,
  `programs/LedThing`, `programs/Wren24` with Wren 24's bring-up programs); `OledThing.bas` and `LedThing.bas` in them are the two
  Things' own behaviour. The kernel builds for either board (`BOARD` in `Kernel.asm`; the
  LED Thing's parts are in `IF` blocks and `Leds.inc`); a change to it must leave the
  other board's kernel bytes unchanged unless that is the point.
- `art/` holds the SVG sources for the wren and `art/Glyphs`, the hand-drawn NORMAL and LARGE
  glyphs (built into Wren.Script; a program carries the ones it draws); `src/Wren.Ui/Assets` holds the pictures the app uses
  (`wren.png`, `wren-oled.png`) and `src/Wren/Assets` the Windows icon (`wren.ico`).
- `docs/ProjectPlan.md` (plan, state), `docs/Design.md` (firmware design),
  `docs/Bytecode.md` (VM and FAT formats), `docs/OledThing.md` and `docs/LedThing.md`
  (the two Digicool boards' pins), `docs/Wren24.md` and `docs/Wren24_BringUp.md` (Wren's own board and
  its bring-up script), `docs/DevelopmentBoard.md` (the hidden development board: an
  S103 core board and an OLED module on a breadboard), `docs/Touchstone.md` (the Touchstone-86 chip tester's
  display code, `Touchstone.bas` and its testbenches), `docs/Testbench.md` (testbench
  files, played into the emulator's pins).
- `programs/OledThing/Testbench` holds the Touchstone-86's testbenches. TTLSim writes them
  from its test ROM and holds them to it: copy them in unchanged, never edit them here.
- Infographics live in `docs/Infographics`: each PNG sits beside the one HTML file it is
  rendered from, and the render steps are in that file's opening comment.
- The maintainer works in Wren BASIC; the app never shows assembly or CPU registers.

## Reference data in the tests
- `tests/Wren.Asm.Tests/Data/Encodings.txt`: bytes from sdasstm8 (SDCC 4.2.0) for every
  instruction form. sdasstm8 gets forward branches to plain numbers wrong, so branch
  offsets there are computed (target - next address).
- `tests/Wren.Emu.Tests/Data/Flags.txt` and `Programs/CpuMix.expected`: results from
  ucsim 0.6.4 (`sstm8 -t STM8S103`). ucsim's Z flag after DIV/DIVW is inverted against
  PM0044; the tests skip that bit and Wren follows PM0044.
- Regenerating needs `sdcc` and `sdcc-ucsim` in a Linux container; the maintainer never needs them.

## Code rules
- Avalonia UI for the app, in a Windows 7 look: the Simple theme with `src/Wren.Ui/Styles/Win7.axaml`
  (Segoe UI 9 pt, Aero light blues, glossy buttons, gradient menu bar, captioned group boxes). Commands
  live in a standard menu bar with the usual shortcuts, not in toolbars. Each library is
  UI-free and has its own test project, so it can be tested headless.
- The apps offer the OLED and LED boards; the Windows app also Wren 24 (`OfferedBoards.ShowWren24`,
  set as it starts; the browser leaves it off). `OfferedBoards.ShowUnfinishedBoards` (Wren.Script)
  hides the development board. Anything new that names a board in the app goes through
  `OfferedBoards`.
- Firmware is STM8 assembly. There is no C compiler.
- Firmware must fit the S003's limits: 8 KB flash, 1 KB RAM, 128 B EEPROM (some Things
  have 640 B; Install kernel checks and records it in the kernel's info block). The kernel
  must end below its info block at $9270. On the OLED board the font tables follow from
  $9280, then some kernel code (`Loops.inc`, `Views.inc`), and all must end below the program
  store at $9680 (FAT version 3); the LED board's
  store stays at $9280 (FAT version 2). The assembler refuses an overlap and tests check.
- Wren.Asm directives beyond ST's syntax: `RELAX` (short JRA/CALLR where in reach),
  `IF expr` / `ELSE` / `ENDIF` (expr may be `a = b` or `a <> b`), predefined symbols
  (`Assembler.Defines`), and overlapping output is an error. Kernel opcodes $30 up are one contiguous table:
  add new opcodes at the end and keep `Op.cs`, `Vm.inc` and `docs/Bytecode.md` in step.
- A cloud session cannot reach USB. The maintainer tests Wren.Link on Windows.
- The Pico sketch is compile-checked in a session with the Pico SDK and
  `firmware/PicoLink/sdk` (which also builds its .uf2); the SDK and the ARM toolchain are
  installed outside the clone. SWIM itself can only be tested on the maintainer's hardware.
