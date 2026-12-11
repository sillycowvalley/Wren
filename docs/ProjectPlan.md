# Wren project plan

**Status: released as 1.2.0. The assembler, emulator, app, kernel, Wren BASIC and debugger are built and tested. Wren's kernels run on real OLED and LED boards, installed through a Raspberry Pi Pico or an ST-LINK V2, and programs are run and debugged on them from the main window.**

Wren is a C# / .NET 8 development environment for STM8S003F3-class microcontrollers.
It is driven through an ST-LINK V2 or a Raspberry Pi Pico over SWIM. Its targets are Digicool's "8-bit OLED
Thing" (STM8S003F3U, 64x32 SSD1315 OLED over I2C on PB4/PB5) and "8-bit LED Thing" (the
same chip, eight charlieplexed LEDs). Licence: MIT. Their pins are in
[OledThing.md](OledThing.md) and [LedThing.md](LedThing.md).

## Strategy: protect the Things' flash

A Thing's flash is rated for only ~100 writes, so firmware reaches it last:

1. **Emulator.** The MCU, the OLED and the LEDs are emulated in Wren. Rewrites are unlimited.
2. **Development board.** An STM8S103F3 board with a real 0.49" 64x32 OLED module wired
   to it. The firmware keeps to the S003's limits: 8 KB flash, 1 KB RAM, 128 B EEPROM.
3. **The Things.** Each Thing is flashed once with the finished kernel. After that,
   programs go to its program store, reusing what it already holds.

## Hardware

- **Development board:** STM8S103F3P6 "minimum system" boards. They have the same core,
  peripherals and pins as the S003, including I2C on PB4/PB5, so the same binary runs on
  both. 8 KB flash like the S003, but rated for far more writes than ~100 (10k in the emulator; open question 6), and 640 B
  EEPROM. The board's test LED is usually on PB5 (SDA); remove it if I2C misbehaves.
  Cheap boards sometimes carry a relabelled S003; it would still work, with an
  unguaranteed flash rating.
- **OLED:** 0.49" 64x32 I2C modules, the same as the Thing's. Pins, wiring and the bench
  check: [DevelopmentBoard.md](DevelopmentBoard.md).
- **Programmer:** ST-LINK V2 clones. They supply 3.3 V or 5 V to the target. Check the
  case's pin labels against the real wiring before first use. ST-LINK V3 models are not
  used: most have no SWIM, and the V3SET's protocol differs.

## Parts

| Project | What it is | State |
|---|---|---|
| **Wren** | The Avalonia app (Windows; Mac and Linux need libusb for the ST-LINK). | Runs and debugs Wren BASIC on the emulated board and on a real one through the programmer. |
| **Wren.Asm** | An STM8 assembler, ST's syntax (PM0044). | Done. Every instruction form checked against sdasstm8. |
| **Wren.Emu** | An STM8 emulator, the SSD1315 model and the OLED and LED boards. | Done for the boards' needs. CPU checked against ucsim. |
| **Wren.Link** | SWIM through an ST-LINK V2 (USB) or a Pico (serial), replacing STVP. | With Wren's PicoLink sketch on a Pico it installs both kernels, uploads, runs and debugs programs, and writes Digicool's firmware back, on real OLED and LED boards. Through an ST-LINK V2 it does the same on an OLED board, except writing Digicool's firmware back, not yet tried (open question 1). See [PicoLink.md](PicoLink.md). |
| **Wren.Script** | The Wren BASIC compiler, the FAT planner and the debugging session. | Done. Tested against the kernel on the emulator. |
| **Wren.Ui** | Wren's screens: the main window's content, the Firmware and Wear windows, the dialogs, the Windows 7 look. | Shared by the Windows app and the browser; `IWrenPlatform` holds what differs (files, settings, windows, reaching a board). |
| **Wren.Browser** | Wren in the browser (Avalonia on WebAssembly, .NET 10), at sillycowvalley.github.io/Wren. | The Windows app's menus and dialogs, with programs kept in this browser's cache (Open, Save As, Examples, downloads in the File menu), installable as an app. On the bench, through an ST-LINK V2 over WebUSB in Chrome, it installed the kernel, debugged a program (F5, breakpoints), wrote Digicool's firmware back, and ran the Wear report and the debug module checks on an OLED board. Wren 24 on USB and the Pico programmer need the Windows app. |

Each library has its own test project (`Wren.Asm.Tests` and so on) and stays UI-free.
Wren.Link's SWIM path is asynchronous (`ITargetLink`, `IUsbPipe`, `SwimTarget`,
`ThingProgrammer`, `ThingDebugger`), so the browser, whose USB calls are, can drive it on its
one thread; the Windows app runs the same calls on a worker thread.
The kernel lives in `firmware/kernel/`; BASIC programs in `programs/`, a folder for each
Thing. `programs/OledThing/OledThing.bas` recreates the Thing's own behaviour and is what Wren opens on
first run. The firmware design is in [Design.md](Design.md) and the bytecode in
[Bytecode.md](Bytecode.md).

## What the app offers

The app offers Digicool's two boards, the OLED Thing and the LED Thing. Wren 24 (both its
modes, `docs/Wren24.md`) and the development board are in the code, the emulator, the
kernel and the tests, but hidden by one switch: `OfferedBoards.ShowUnfinishedBoards` in
`src/Wren.Script/OfferedBoards.cs`, false. True shows them in the Board menu, Debug → Target
and the Firmware window again, for work on them; `OfferedBoardsTests` fails while it is true,
so a release cannot be made with it on. Settings saved with a hidden board or target start
on the OLED Thing and the emulator, with a message. The release zip leaves out
`Wren24_Block.png`.

## Build order and what each step proves

1. **Wren.Asm and Wren.Emu with the OLED view (done).** Firmware can be written and run
   with unlimited rewrites. Assembler output is checked byte for byte against sdasstm8
   for 577 instruction forms. The CPU is checked against ucsim on 1,568 single
   instructions and on a program using calls, interrupts, pointers and far addressing.
   Board tests run HexDemo and compare the OLED's pixels with the font.
2. **Wren.Link (done).** Program a Thing from C# without STVP, and write the EEPROM (rated
   ~100k writes) without touching the flash (rated ~100). Own code, with the open-source
   stm8flash and OpenOCD as protocol references. Michael tests it on Windows, through an
   ST-LINK V2 or a Raspberry Pi Pico, which does the same job at low SWIM speed
   ([PicoLink.md](PicoLink.md)).
3. **The firmware (done).** The kernel (VM, graphics, events, the program table) fits in
   8 KB flash and 1 KB RAM beside a 2,432-byte program store (the LED board's: 3,456), its
   font tables in 16 blocks of their own, and ends with an info block
   that tells Wren its version, board and the Thing's EEPROM. It runs on a real OLED Thing.
   Like Digicool's firmware, it sets the OLED up with segment remap and reversed COM
   scan, because the Thing's module is mounted rotated 180°. It also turns on pull-ups on
   b0–b7, so inputs left open read 1 (`PULLUPS` changes that). Programs reach a Thing over
   SWIM (Wren.Link). Install kernel first tells the board from its firmware or by asking
   for the OLED on I2C, and installs that board's kernel.
4. **Wren BASIC (done).** The OLED board's own behaviour is 963 bytes of BASIC with the
   LARGE glyphs it carries, the LED board's 600.
5. **Debugging on the Thing (built).** On **Debug → Target → Thing on the programmer** the
   main window runs and debugs a program on a real Thing with the same keys as the
   emulator, through the chip's debug module and no kernel code (`ThingDebugger`):
   - a line breakpoint is a data-read breakpoint on the line's first bytecode in flash,
     checked to be the VM fetching it; the chip has two, so two lines at a time;
   - stepping and Break All use an instruction breakpoint on the kernel's `vm_next`;
   - the variables are read with the CPU stalled briefly, a few times a second (the kernel
     never enters WFI, so SWIM can always reach it); TIM4 is frozen meanwhile, so `MILLIS`
     and `EVERY` pause with it.
   The bench checks on a real Thing found all of this as UM0470 describes, and the
   emulator models the debug module the same way.

## The firmware in outline

The design is in [Design.md](Design.md) and the bytecode and FAT in [Bytecode.md](Bytecode.md).

- **Flash, written once (the kernel):** the bytecode VM, events, an I2C/SSD1315 driver with
  a 256-byte frame buffer and the drawing on the OLED board, the LED scan on the LED board.
  The OLED board's TINY and SMALL fonts sit in 16 blocks of their own; NORMAL and LARGE are
  hand-drawn glyphs that each program carries.
- **Flash, per upload (the program store):** the compiled program, wear-levelled by a FAT
  in EEPROM.
- **EEPROM:** the FAT and the program's setting bytes (`EEREAD`, `EEWRITE`).
- **Spare pins:** six besides b0-b7. PA1, PA2 and PA3 (the mode pins) have internal
  pull-ups, so a button to GND needs nothing else. PD2 and PD3 on J5 can have their
  pull-ups turned on too, and both have ADC channels. PD1 is SWIM and stays SWIM, so the
  programmer and the debugger can always reach the chip.

## The emulator's limits

- Modelled: the CPU (all instructions), GPIO with pull-ups and true open-drain on
  PB4/PB5, EXTI, the interrupt controller with priorities, the clock dividers, TIM4,
  the I2C peripheral in master mode, flash and EEPROM programming with write counts,
  ADC1 (single and continuous conversion, with analog levels set per pin), and the
  SSD1315.
- Also modelled: UART1 (for Wren 24), the window watchdog's reset, and the peripheral clock
  gates (a peripheral with its clock off gets no ticks and ignores writes).
- Not modelled: TIM1, TIM2, SPI, ADC1's buffered and scan modes, the independent watchdog,
  AWU and BEEP. Their
  registers hold values; Wren lists any the firmware touches. I2C bit-banged on PB4/PB5
  is not decoded. EXTI's "falling edge and low level" mode acts as falling edge only.
- Timing: each instruction takes the cycles in ST's PM0044 (DIV and DIVW 17, the manual's
  most), plus the wait for its bytes after a jump (the prefetch starts again at the target),
  and the OLED's I2C takes the wire's time (a `SHOW` about 6 ms at 400 kHz), so a program
  runs at the board's speed. `programs/OledThing/Timing.bas` on a real OLED board with kernel
  version 5 showed LOOP 125, SHOW 119, DRAW 69 ms, where the emulator shows 128, 119 and 68;
  with version 6 the board and the emulator both show 53, 118 and 66. With Wren 1.2's
  tighter compiler both show 51, 118 and 65. With version 7 (the VM's values on the CPU
  stack, NEXT, drawing a byte at a time) the emulator shows 15, 117 and 34; not yet seen on
  a board. The status bar shows the emulator's speed against the board's; below 100% the
  computer cannot keep up.
- Speed: a loop that writes no RAM and touches no peripheral (the kernel's idle loop) is
  fast-forwarded to the next timer or I2C event rather than run, with the same result to the
  cycle (`Stm8Device.FastForward`; `FastForwardTests`). Programs that are mostly idle run
  many times faster than the Thing; the emulator is paced to real time.

## Open questions

1. **ST-LINK beyond Connect.** Through ST's own ST-LINK driver (STSW-LINK009), with no
   Zadig, an ST-LINK V2 (firmware JTAG 37, SWIM 7) connects to an OLED Thing powered
   from its 3.3 V pin: it reads the target voltage, enters SWIM, and reads the board,
   kernel and program, and uploads a program that then runs. The ST-LINK runs SWIM at
   high speed, so every write to SWIM_CSR keeps its HS bit (`SwimTarget.WriteSwimCsr`):
   clearing it leaves the chip at low speed and the ST-LINK reports no response. An
   error from READSTATUS fails only once it has repeated four times, 10 ms apart, as
   stm8flash waits; an SRST that resets SWIM too (SWIM_CSR.RST, as Run does) may go
   unacknowledged, and Run carries on. The debugger's start resets with SWIM kept
   (`SwimTarget.ResetKeepingSwim`): an unacknowledged SRST is logged, the chip gets five
   reads of SWIM_CSR to answer, and one that answers only at low speed has HS set again.
   Installing a kernel, uploading, Ctrl+F5 and F5 work through it on the bench; which of
   the reset's cases the maintainer's ST-LINK needs, the diagnostic log's `Reset:` lines
   say, not yet read. Writing Digicool's firmware back through it is not yet tried. A USB
   failure names the command, its
   bytes, the pipe and the Windows error, in the Firmware window's log and the
   diagnostic log. Mac and Linux need libusb, which is not written yet. The Pico
   programmer works anywhere.
2. **ST-LINK clones.** Do the clones behave like a genuine V2 (firmware version, SWIM
   speed)?
3. **Extra EEPROM.** Do all of Michael's Things have the S103's 640 B of EEPROM
   ($4000-$427F) rather than the 128 B the S003's datasheet promises? The first OLED Thing
   checked does, and keeps it through a power cycle. Install kernel writes and reads
   back one block at $4080 and, if it holds, gives the program 512 setting bytes there
   instead of 43 (12 on the LED board); the kernel's info block records which. Install the kernel on the other
   Things and note the EEPROM size the Firmware window shows for each.
4. **DIV and the Z flag.** ucsim 0.6.4 sets Z after DIV/DIVW when the quotient is not
   zero; ST's PM0044 says Z is set when it is zero. Wren follows PM0044. Confirm on the
   development board with a two-line test.
5. **The LED board's store.** Its kernel ends at $8B30, leaving about 1.8 KB (28 whole
   blocks) unused below the info block; a larger store there needs another table layout
   (`docs/LedThing.md`).
6. **Datasheets.** To confirm: the S103's program-flash endurance (the emulator assumes
   10,000; some notes said 100,000), the S003's 100 and 100,000 and which document states
   them, how the UBC option byte counts pages (the emulator and Design.md take a value of v
   to lock pages 0 to v-1), and that real silicon refuses SWIM writes inside UBC, as the
   code and the emulator assume.
7. **Version 1 boards.** Install kernel still reads a version 1 FAT (the 47-block store at
   $9440). If no board with it is left, `MigrateVersion1` can go.
8. **A faster OLED link.** Board → OLED link speed builds the kernel for 800 kHz or 1 MHz
   instead of the 400 kHz the chip and the OLED are specified for: a `SHOW` takes 3.2 or
   2.4 ms instead of 5.9 in the emulator. Install a kernel built for each on an OLED board
   and watch for wrong pixels or a frozen screen; until one passes, 400 kHz stays the
   default.
