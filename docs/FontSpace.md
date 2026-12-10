# Font space: a study

**Status.** Michael chose the recommendations. Layout (C) is built: the OLED board's font
tables sit in 16 blocks at $9280-$967F, the store is 38 blocks at $9680 (FAT version 3,
with an install count), the info block stays at $9270, and Install kernel migrates a
version 2 board as described below, refusing one whose font blocks are worn past 80
writes. Wren 24's kernel has the same layout, with its serial code in the store's first 12
blocks ($9680-$997F, marked $FD and under the UBC lock), so its programs get 26 blocks
(question 3). The LED board keeps its layout and kernel bytes. Still to do, in the plan's order:
TINY's N and @, smoothing, hand-drawn hex digits, then text styles. TINY's N and @ are
redrawn. Smoothing and the hex table are overtaken: NORMAL and LARGE now have hand-drawn 0-9
and A-Z that travel with each program (`docs/HandDrawnGlyphs.md`), and HUGE is gone. The
rest of this document is the study as written before the layout was built: its open
questions are answered where this note says so.

## Summary

**Recommendation.**
- Give the fonts their own region of 16 blocks (1,024 B) at $9280. Keep the info block at $9270 for good. Move the program store up to $9680. The store drops from 54 to 38 blocks.
- Make the move once, for the OLED board only. A FAT migration keeps the current program and the write counts of the 38 blocks that stay in the store. The 16 blocks that become the font region leave the FAT, and their wear is no longer tracked.
- Spend the room in this order:
  1. Redraw TINY's N and @ (free).
  2. Smooth the scaled text (about 235 B of code).
  3. Hand-drawn hex digits for LARGE and HUGE (a 320 B table and 127 B of code).
  4. Text styles, proportional spacing and any scale, if code room is left (about 170-200 B, estimated).
- Do not build a native NORMAL font or a full large alphabet now.

**Why 16 blocks.** The size comes from the font bytes. Today's two tables (667 B) plus the hex table (320 B) make 987 B, and that rounds up to 16 blocks. The size was not chosen to fit any set of programs.

**Byte budget for the recommended layout (OLED board):**

| Region | Today | Recommended | Contents |
|---|---|---|---|
| Vectors | $8000-$807F, 128 B | same | |
| Kernel code | $8080-$926F, 4,592 B, 6 B free | $8080-$926F, 4,592 B. Measured: code ends at $8FCF once the fonts leave, so 673 B are free | smoothing ~235, hex code 127, styles ~170-200, long-RAM penalty ~30-50: about 560-610 B, leaving about 60-110 B (estimate) |
| Info block | $9270-$927F, 16 B | same place | |
| Font region | none (the fonts sit inside the code) | $9280-$967F, 16 blocks, 1,024 B | SMALL 475 + TINY 192 + FontHex 320 = 987 B, leaving 37 B |
| Program store | $9280-$9FFF, 54 blocks, 3,456 B | $9680-$9FFF, 38 blocks, 2,432 B | |
| UBC lock | 74 blocks | 90 blocks: vectors, code, info and fonts | |

What it costs:
- About 30% of upload life per program on the S003: 38/54 = 70% of today.
- The largest program can be 2,432 B. That is still 2.3 times the largest sample program, Touchstone.bas (1,053 B).
- One kernel re-install on every OLED board. The maintainer accepts that. The first install rewrites 20 of the 74 old kernel blocks and writes the new font blocks (measured for the layout change alone).
- App work in C#: roughly 400-600 changed or added lines over about 15 files, mostly tests (a rough estimate, see "What changes for (C)").
- Any glyph later added past the 37 B of slack overflows the region. N then has to grow again, with another store move and another migration.

## Wear and store size

### The ratings

- **S003 (the OLED board):** program flash is rated about 100 writes per block and data EEPROM about 100,000. The repository agrees with itself on this: `docs/Design.md:18,26`, `docs/OledThing.md:7`, and `src/Wren.Emu/Stm8Device.cs:7` (`FlashEndurance` 100, `EepromEndurance` 100_000). Design.md credits these figures to RM0016. They probably come from the S003 datasheet (DS7147) instead.
- **S103 (Wren 24):** the repository contradicts itself.
  - `docs/Wren24.md:329` says "100,000 writes (ST DocID15441, Table 37)" and `docs/ProjectPlan.md:25` says "100k writes".
  - `src/Wren.Emu/Stm8Device.cs:10` gives 10,000 for flash and 300,000 for EEPROM.
  - Every strand and checker recalls the S103 datasheet as 10,000 program-flash cycles ("20 years retention at 55 °C after 10 kcycles") and 300,000 for EEPROM. So Wren24.md:329 and ProjectPlan.md:25 are probably 10 times too high.
  - **No one could open either datasheet in this study.** All of these figures need checking against the datasheets' endurance tables before anyone relies on them.

### What wears

- **Uploads.** The planner (`src/Wren.Script/ProgramStore.cs:55-130`) first matches each 64-byte block of the new program against every block the store already holds. A matched block is chained and not written (lines 78-93). Every other block goes to the least-written free block, with ties going to the lower block number (line 94). Each written block's count goes up by 1 (line 116). The count is kept in the FAT as one byte, capped at 255 (line 117).
- **Kernel installs.** `WriteChangedBlocks` (`src/Wren.Link/ThingProgrammer.cs:454-469`) writes only the kernel blocks that differ. The fonts sit in the middle of the code today (`firmware/kernel/Kernel.asm:977-981`), with the interrupt code after them (line 986, "Kept at the end"). So any change to code before the fonts moves them, and most kernel blocks get rewritten.
- **EEPROM (the FAT).** An upload rewrites at most two EEPROM blocks, $4000 and $4040. At about 100,000 cycles that allows about 100,000 uploads, about 96 times the source-edit life of OledThing.bas at 54 blocks (100,000 / 1,040). EEPROM is not the limit.

### Upload life against store size (S003, 100 cycles)

Program sizes are from `Compiler.Compile`. OledThing.bas is 509 B (8 blocks) and Touchstone.bas is 1,053 B (17 blocks).

- **Worst case:** every block of the program changes on every upload. Uploads = floor(N x 100 / b), where N is the store's blocks and b the program's.
- **Source edit:** 200 single-statement source edits of the real programs were compiled, and the blocks that differed were counted. On average 5.2 of OledThing's 8 blocks were rewritten and 8.3 of Touchstone's 17. Uploads ≈ N x 100 / that average.

The source-edit figures are the better guide. An earlier model that edited the bytecode directly gave figures about 25% too optimistic, because a source edit often changes jumps before the edit point (absolute JMPW/JZW/JNZW, `docs/Bytecode.md:98`).

| Fonts take | Store blocks | Store bytes | OledThing worst / source edit | Touchstone worst / source edit | Life vs today | Setting bytes (128-B EEPROM only) |
|---|---|---|---|---|---|---|
| 0 (today) | 54 | 3,456 | 675 / ~1,040 | 317 / ~650 | 100% | 12 |
| 4 | 50 | 3,200 | 625 / ~960 | 294 / ~600 | 93% | 20 |
| 8 | 46 | 2,944 | 575 / ~880 | 270 / ~550 | 85% | 28 |
| 12 | 42 | 2,688 | 525 / ~810 | 247 / ~510 | 78% | 36 |
| **16** | **38** | **2,432** | **475 / ~730** | **223 / ~460** | **70%** | **44** |
| 17 | 37 | 2,368 | 462 / ~710 | 217 / ~445 | 69% | 46 |
| 20 | 34 | 2,176 | 425 / ~650 | 200 / ~410 | 63% | 52 |
| 22 | 32 | 2,048 | 400 / ~615 | 188 / ~385 | 59% | 56 |
| 24 | 30 | 1,920 | 375 / ~580 | 176 / ~360 | 56% | 60 |
| 30 | 24 | 1,536 | 300 / ~460 | 141 / ~290 | 44% | 72 |

- The worst-case column at 54 blocks agrees with `docs/Design.md:83-88`.
- Setting bytes = 128 - 8 - 2N, on boards with 128 B of EEPROM. Boards with 640 B keep 512 setting bytes at $4080 whatever the store size (`ThingProgrammer.cs:280`).
- The source-edit figures compare each image only with the one before it. A store that has built up over many uploads holds more old blocks to match, so real figures may be slightly better.

**For a single program under edit, life falls in a straight line with store size:** each block taken costs 1/54 = 1.85%.

**When programs are rotated, there is a knee at the size of the working set.** Freed blocks keep their bytes and are matched again, so switching between programs costs nothing while the store can hold them all. Simulated with `ProgramStore.Plan` itself, 150 uploads taking the programs in turn:

| Rotation | Store blocks | Total block writes | Highest block count |
|---|---|---|---|
| OledThing + Touchstone + SevenSegment (37 blocks) | 37 to 54 | 37 | 1 |
| | 34 | 331 | 10 |
| | 30 | 699 | 24 |
| | 24 | 1,234 | 52 |
| Touchstone + RotatedHex + Snake, the three largest samples (47 blocks) | 47 to 54 | 47 | 1 |
| | 46 | 144 | 4 |
| | 42 | 509 | 13 |
| | **38** | **852** | **23** |
| | 30 | 2,350 | 79 |

- The first set was chosen only as an example. Nothing shows which programs anyone uses every day.
- That the first set fits in 38 blocks is a coincidence. N = 16 comes from the font bytes, not from this set.
- The three largest samples do not fit in 38 blocks. Someone who rotates between them would spend about 23 of a block's 100 cycles every 150 uploads, so the most-worn block would be used up after roughly 650 uploads. Today they fit, and the same rotation costs only its first 47 writes.

**Recommended size 16 blocks; ceiling 22 blocks** (store 32, 59% of today's life). Below the ceiling, the store holds little more than two typical programs, and Touchstone's worst case falls under 190 uploads.

### Kernel installs and the blocks the fonts take over

- Each S003 kernel block has about 100 cycles. One went to Digicool's factory programming. Each round trip to Digicool's firmware and back costs 2 more. Each install costs at most 1 on each block that differs.
- **No one knows how many cycles today's kernel blocks have used, and it cannot be read back.** Nothing counts installs: `KernelInfo.cs` and `ProgramStore.cs` have no install counter, and the FAT counts only store blocks. The development boards have had many installs. The fonts sit mid-kernel, and recent work has been font reviews (HEAD is "Refine 11 more glyphs in a second font review"), so each font tweak that was installed rewrote most of the 74 blocks.
- The font region is made from old store blocks 0..15, so it carries their upload wear. After 500 OledThing source edits at 54 blocks, that is about 500 x 5.2 / 54 ≈ 48 writes a block. A board used for its full upload life may have almost nothing left in those blocks.
- **Budget for a block that becomes kernel:** 100 - 1 (factory) - its FAT count - 2 per Digicool round trip, minus the installs still to come.
  - Install kernel should read the FAT counts of blocks 0..15 before it moves the boundary.
  - It should warn, or refuse, when a count plus the installs still expected would pass about 90.
  - Once the blocks leave the FAT, nothing tracks their wear. Install should log those counts.
- **An install budget can only be enforced with a counter.** Proposed: one EEPROM byte that Install kernel raises on each install. It could sit in the FAT header if a header byte is spare (not checked), or take one setting byte on a 128-B board. It cannot recover the installs already made.
- Under the recommended layout the fonts sit at a fixed address. An install that changes only code leaves the font blocks alone, and one that changes only fonts leaves the code blocks alone. But every glyph change that ships costs one cycle per changed font block on every board.

**The first install under (C), measured.** A scratch kernel was assembled with only the layout change: the fonts at $9280, STORE at $9680, INFO fixed at $9270. Compared block by block with today's image:
- 20 of the 74 old kernel blocks differ. They are $8000, $8100, $8140, $81C0, $8240, $82C0, $8CC0 and $8C80 (references to moved labels and to STORE and the settings), and $8F80-$9240 (the interrupt code moves down 667 B, and the info block changes).
- The 11 font-region blocks that hold today's tables ($9280-$951A) are written once, on top of the upload wear they carry. The hex table adds 5 more when it ships.
- The UBC byte changes from 74 to 90.
- Steps 3 and 4 add code inside `text_char` ($8D0A). Installed together with the layout, they move everything after them as well, so more blocks would differ. That was not measured. Putting the new routines in the free room after the existing code, with only the hook calls inside `text_char`, limits this.

### Wren 24 (S103)

- Wren 24 already gives 12 store blocks to its serial loader (`docs/Wren24.md:330-335`). Its store would be 42 - N blocks: 26 blocks (1,664 B) at N = 16. That is still 1.6 times Touchstone.
- **Store size does not matter for wear on Wren 24, but a bug does.**
  - The 8-bit write counts saturate at 255. Once every count reaches 255 they all tie, and the planner always picks the lowest-numbered blocks (`ProgramStore.cs:94,117`). Wear levelling stops.
  - Life then falls to about C - 255 + 255N/b, whatever the store size: roughly 10,500 to 16,000 uploads at 10,000 cycles.
  - Fix it by rebasing the counts (subtract the minimum when one reaches 255). That keeps the format.
  - Widening the counts to 16 bits would also work, and costs no setting bytes on the S103's 640-B EEPROM, whose settings sit at $4080.
  - With the fix, even 24 blocks gives tens of thousands of uploads at 10,000 cycles.
  - The S003 never reaches 255 and keeps 8-bit counts.

## Flash layout

### What the fonts need from the layout

The tables can sit anywhere in flash, and moving them costs no code:
- `set_font` loads each table base as a 16-bit immediate (`firmware/kernel/Graphics.inc:281,290`).
- `text_char` computes `(ch-32)*tcols` with `mul x,a`, adds the base and reads with `ld a,(x)` (`Graphics.inc:334-352`).
- The only other user of the labels is `tests/Wren.Script.Tests/Panels.cs:63`, which looks them up by name.

That holds only for tables in today's format: one byte per column, at most 8 rows. A taller glyph or another table needs new code in `set_font` and `text_char`. That cost is counted under each font option below.

The labels are swapped against the BASIC names: `FontNormal` (`firmware/kernel/Fonts.inc:12`) holds SMALL, and `FontSmall` (`Fonts.inc:109`) holds TINY.

### The options

**(A) Move the store up N blocks and keep INFO = STORE - 16.**
- The cost is the same 64N bytes as (C), and the fonts end up under UBC.
- But the info block moves. `DetectBoard` (`ThingProgrammer.cs:157-169`) finds a Wren kernel only through the info block at `KernelInfo.Address`. A new app would not recognise an LED board that holds today's kernel.
- The app can fix that with a fallback read of $9270. `KernelInfo.Parse` already checks for "WREN".
- An old app could not even downgrade an LED board that holds a new kernel: it finds no info block, the probe fails, and Install kernel refuses.
- Code and fonts still share one budget, and the fonts still move whenever code changes.

**(B) Keep the store where it is and reserve its top N blocks for fonts, marked $FD (the Wren 24 idea).**
- Blocks at the top of flash can never be under UBC, which covers only blocks 0 to UBC-1 from $8000.
- The current planner never reads chain values. It picks free blocks by write count alone (`ProgramStore.cs:92`) and resets every chain byte to $FF (line 113). Any app without $FD support would write a program over the fonts.
- So (B) needs a FAT version bump anyway, and gives less protection than (C).
- **The same hole is in Wren 24's plan.** It keeps FAT version 2 and never mentions UBC (`docs/Wren24.md:328-336`). Today's app would upload over its 12 $FD blocks. That plan needs either a FAT version bump or UBC raised over those blocks.

**(C) Recommended: the info block fixed at $9270, a font region from $9280, the store above it.**
- `INFO equ $9270` becomes a constant. Add `FONTS equ $9280` and `STORE equ FONTS+64*N`.
- `include "Fonts.inc"` moves after the info block, under `org FONTS`, still inside `IF BOARD = BOARD_OLED`.
- The UBC expression `(STORE-$8000)/64` (`Kernel.asm:194`) then locks vectors, code, info and fonts.
- Code room becomes 673 B (measured: code ends at $8FCF in the scratch build). Font room is 64N B.
- The fonts no longer move when code changes. Old apps still find "WREN" and the board byte at $9270. They refuse uploads on a new board through the `StoreAddress` check (`ThingProgrammer.cs:385`), which is safe, although its message ("kernel is older") is worded wrongly for this case.

**Not examined: trimming existing code instead.** The kernel has about 3,925 B of code. No one looked for savings in it, so this study cannot say whether 230 B or more could be found there without taking store blocks. Trimming would not give the fonts a fixed address or UBC-locked room of their own.

### One layout for both boards, or one for each

As written, `STORE` is not inside `IF BOARD` (`Kernel.asm:22`). `Compiler.StoreBlocks` (`src/Wren.Script/Compiler.cs:50-51`) and `ProgramStore.StoreAddress` (`ProgramStore.cs:11`) are constants for every board.

- **Recommended: give each board its own store.**
  - The LED board keeps STORE $9280, FAT version 2 and its kernel bytes. That follows the CLAUDE.md rule. The LED kernel has 2,213 B free, so it gains nothing from a font region.
  - Wren reads `StoreAddress` and `StoreBlocks` from the info block (`src/Wren.Script/KernelInfo.cs:19`) instead of from constants.
  - This is a refactor. `Blocks`, `StoreAddress`, `ChainOffset`, `CountsOffset`, `SettingsOffset` and `SettingsSize` are constants (`ProgramStore.cs:9-20`). They and `Compiler.StoreBlocks` are used about 55 times in 13 files, including `ThingProgrammer.cs` (14 uses), `KernelInfo.cs:53`, the wear and main windows, and `KernelTests.cs`/`StoreTests.cs` (9 each).
  - **The compiler needs the target board too.** `Compiler.StoreBlocks` checks a program's size at compile time (`Compiler.cs:207-208`), with no board or `KernelInfo` in hand. With two geometries, compiling has to know the target board, or check against the smaller store (38 blocks) and let a larger program through only for the LED board at upload.
  - Wren 24 needs its own geometry anyway.
- **The simpler alternative:** one layout for both boards. The LED board then loses 16 store blocks (30% of its upload life) for nothing, and its kernel bytes change.

### What changes for (C)

**Kernel (`firmware/kernel/Kernel.asm`):**
- Lines 22-24: `INFO` constant, `FONTS`, `STORE`.
- `FAT_FORMAT` 3 and `KERNEL_VERSION` 3 for the OLED build. The info block's `StoreAddress` field is enough; no new field is needed.
- Move the Fonts.inc include from line 981 to under `org FONTS`.
- Fix the stale comment at line 191, which says "81 blocks, $8000-$943F". That is left from the v1 layout; the value today is 74.
- Add a label after the last table (`FONTS_END`).

**Wren.Script:**
- `ProgramStore`'s geometry constants become per-board values (see above), plus `FatVersion`.
- `Compiler`: the store size comes from the target board, not from the hard-coded `0x9280`.
- `KernelInfo.Address = 0x9270` as its own constant.
- Remove or rework `MigrateVersion1` (`ProgramStore.cs:163-181`). Its shift `(0x9440-StoreAddress)/64` goes negative once the store is above $9440, which it is at N = 16 ($9680). Either chain v1 through v2 or drop v1. No one has checked whether any v1 boards still exist.
- Add `MigrateVersion2`:
  - New block n is old block n+16. Shift chain values by -16 and carry the write counts over.
  - Old blocks 0..15 leave the FAT, and with them their counts.
  - **On a 128-B EEPROM:** copy the 12 setting bytes from $4074 to $4074 - 32 = $4054. Clear the other 32 bytes to whatever the kernel treats as unset. Otherwise EEREAD 12 and up would return old wear counts. The kernel finds the settings and their size through `INFO_SETTINGS`/`INFO_SETSIZE` (`firmware/kernel/Vm.inc:832-834, 981-983`).
  - **On a 640-B EEPROM:** the settings stay at $4080 with 512 bytes (`ThingProgrammer.cs:280`) and are not touched. The FAT shrinks, and the bytes it frees below $4080 are simply unused.
  - Run the migration whenever a v2 FAT is found, not only on a board's first install. An old app can downgrade the kernel and upload into blocks 0..15 again.
- `Kernel.Assemble` (`src/Wren.Script/Kernel.cs:46-48`): today it throws on any byte at or above `StoreAddress`, so the fonts at $9280 fail it. Bound by the board's new STORE, and add `kernel_end <= INFO` and `FONTS_END <= STORE`. The assembler's overlap check (`Assembler.cs:269-274`) catches code that runs into the info block. It cannot catch fonts that run past STORE, because nothing is placed there.

**Wren.Link (`ThingProgrammer.InstallKernel`, lines 270-291).** Today it writes the kernel first and reads and migrates the FAT afterwards (`WriteImage` at line 281, the FAT read and `MigrateVersion1` at 282-289). The new layout needs the opposite order, so the method has to be restructured, not extended:
1. Read the FAT and the whole old store, including the program's bytes in blocks 0..15, before anything is written.
2. Check the write counts of blocks 0..15 (see Wear).
3. Migrate the FAT to version 3, for the board's EEPROM size.
4. Run `WriteImage`. The option-byte code needs no change (`ThingProgrammer.cs:299-325`).
5. If the program used blocks 0..15, re-plan it with `ProgramStore.Plan(migratedFat, program, store)`.
   - `store` must be the new 38-block image: the old image from block 16 up. `Plan` throws unless the length is `Blocks*64` (`ProgramStore.cs:80`).
   - The migrated FAT must already say version 3, or `Plan` zeroes every count and reuses nothing.
   - `Plan` adds 1 to the upload counter (line 110).
6. Write the FAT.
- If the session aborts between steps 4 and 6, the new kernel sees FAT v2 and treats the store as empty (`Kernel.asm:344-345`). That is safe, but the program has to be uploaded again unless the app keeps a copy.
- The recognition rule at `ThingProgrammer.cs:98-100` counts a board as `WrenKernelOtherBuild` only when differing blocks x 4 <= blocks. The layout change alone makes 20 of 74 old blocks differ (80 > 74), so until the rule is adjusted such a board will read as "not Wren's" (`LinkWindow.axaml.cs:232`). One fix is to trust a board whose info block reads "WREN".

**Tests:**
- `KernelTests.cs:15-29` already checks `INFO == KernelInfo.Address` and `STORE == StoreAddress`.
- `KernelEndsBelowTheProgramStore` (`KernelTests.cs:15-19`) only fails once a byte lands in the store, so it is weak. Add `kernel_end <= INFO` for the OLED kernel; only the LED kernel is checked today, at line 63. Add a font-region bound check.
- Update `StoreTests.cs:165` and `DebugModuleTests.cs:50`, which hard-code $9280.
- Add migration tests:
  - a program wholly above block 16;
  - a program partly below it;
  - settings carried over and the new setting bytes cleared, on a 128-B board;
  - settings untouched on a 640-B board;
  - a migration repeated after a downgrade;
  - the install order: nothing written before the FAT and store are read.

**Rough size of the C# work** (an estimate, nothing written):

| Part | Rough size |
|---|---|
| Per-board store geometry in `ProgramStore`, and its ~55 uses | 100-150 lines |
| Compiler takes the target board | 10-30 lines |
| `MigrateVersion2`, both EEPROM sizes | 40-60 lines |
| `InstallKernel` reordered, with the wear check and the re-plan | 50-80 lines |
| Recognition rule | 10-20 lines |
| Tests | 150-250 lines |
| **Total** | **about 400-600 lines over about 15 files** |

**Docs:**
- `docs/Design.md:38-46, 60-68, 79-88, 97-105, 306-307, 330-332`.
- `docs/Bytecode.md:32-33, 51-52, 56-75`.
- `docs/Wren24.md:322-335, 447`. Lines 322-325 say the kernel ends at $925C with 19 B free; it ends at $926A with 6 B free. Line 329 has the endurance figure.
- `docs/ProjectPlan.md:25, 63` and `docs/LedThing.md:99`.
- CLAUDE.md's $9270/$9280 line.
- The infographics `Wren_BASIC_Quick_Reference.html:184,329` and `Wren24_Block.html:205`, then their PNGs. Line 358 of the Quick Reference also leaves HUGE out of the font constants.

### Old and new boards with old and new apps (OLED board)

| | Old board (FAT v2, store $9280) | New board (FAT v3, store $9680) |
|---|---|---|
| **Old app** | as today | Connects and knows the board. Refuses upload and debug (safe, wrong wording). Its Install kernel downgrades: the old kernel is written with UBC 74, the fonts are no longer locked, the FAT reads as unformatted and the wear history is lost. The flash is not damaged. |
| **New app** | Finds the info block at $9270, sees store $9280 and FAT 2, and offers Install kernel, which migrates the FAT and keeps the program | normal |

### Not verified

- How the S003/S103 option-byte table counts UBC pages. The emulator (`Stm8Device.cs:129`) and `docs/Design.md:31` assume a UBC value of v protects pages 0..v-1. If the datasheet counts differently, today's UBC 74 already locks store block 0, and the new value would behave the same way.
- Whether real silicon refuses SWIM writes inside UBC. The code and the emulator assume it does (`SwimTarget.cs:288`, `Stm8Device.cs:349`).

## What the programs draw

Every `TEXT`, `HEX`, `DEC` and `BIN` call was surveyed in the 21 programs in `programs/OledThing`, plus the kernel's own screens. FontViewer.bas draws every glyph only to test the fonts, so it is left out.

| Font | Calls (approx.) | What it draws |
|---|---|---|
| TINY | ~64 | Capitals, digits, `- /`. No lowercase, which fits the decision that TINY needs none |
| SMALL | ~43 | Mixed-case messages ("No clock", "Waiting..."), labels, the kernel's error screen |
| NORMAL | ~26 | Decimal and hex readouts. Touchstone's test words (`Touchstone.bas:171-193`). "Hz" (`Frequency.bas:69`). The kernel's "Wren" splash (`Kernel.asm:179`) |
| LARGE | 9 | Hex 0-F (the board's own view, `OledThing.bas:69-70`, and Touchstone), decimal 1-5 and "42", one `?` (`Touchstone.bas:39`) |
| HUGE | **0** | No program uses it. It appears only in `Font_Reference.html:196` and its test |

The TINY and SMALL counts are approximate, give or take 2. The LARGE, NORMAL and HUGE rows were checked twice.

- **LARGE needs only 0-9, A-F and `?`.** HUGE's intended use is two hex digits drawn separately at x = 2 and 34. A two-digit `HEX ..., 2, HUGE` would clip its second digit: `text_char` advances by pitch x sx = 36, so the second digit starts at x = 38, and `fill16` clips at x = 64 (`Graphics.inc:124-126`).
- **NORMAL text** is digits plus the capitals A-I, K-P, R-W and Y. W appears only in the kernel's splash; J, Q, X and Z never appear. Its only lowercase strings are "Hz" and "Wren".
- Three programs draw a NORMAL decimal point with `FILL ... 3, 3`, because `.` takes a whole 12-pixel cell (`Frequency.bas:67`, `Voltmeter.bas:40`, `Stopwatch.bas:70`). `DEC` can print `-` (`Graphics.inc:482`).
- The board's own program redraws on an input change, not continuously: its `Draw` (`OledThing.bas:51-65`) clears the screen, draws the two LARGE digits and the bit cells, and shows them.
- Programs already work around the scaled hex:
  - `RotatedHex.bas` carries its own 5 x 9 hex font with corner smoothing (`RotatedHex.bas:62-79`, 144 B in the program).
  - `SevenSegment.bas` draws bars.

| Font | Cell (px) | Digit/capital ink | Fits on 64 x 32 |
|---|---|---|---|
| TINY | 4 x 6 | 3 x 5 | 16 x 5 |
| SMALL | 6 x 8 | 5 x 6 | 10 x 4 |
| NORMAL | 12 x 16 | 10 x 12 | 5 x 2. Six-letter words do not fit, so Touchstone falls back to SMALL (`docs/Touchstone.md:62-63`) |
| LARGE | 18 x 32 | 15 x 24 | 3 x 1 |
| HUGE | 36 x 40 | 30 x 30 | 1 cell |

`docs/Design.md:192` gives TINY as 3x5. That is its ink and is correct; the cell is 3 x 6 (`Fonts.inc:8`).

## The font options

The mock-ups are numbered on one sheet: [Infographics/FontSpace_Mockups.png](Infographics/FontSpace_Mockups.png).

![Font space mock-ups](Infographics/FontSpace_Mockups.png)

Code figures marked "measured" were assembled with Wren.Asm and run in Wren.Emu. Figures marked "estimate" were hand-counted. Every picture comes either from the emulator or from a model of the drawing rule checked against it. None has been seen on a real panel.

**HUGE drives none of these choices.** No program uses HUGE. The hex table is shared between LARGE and HUGE, so treating LARGE only would save no table bytes, only a few bytes of the HUGE branch. What HUGE does decide is the smoothing corner size (open question 4), because the case for triangles over single pixels rests on HUGE.

### Option 1: smooth the scaled text

**What it does.**
- A dark pixel in the glyph gets a corner fill when two of its lit neighbours meet only at that corner. The rule tests the diagonal pixel between them, so the inside corners of L and T junctions are left square.
- The fill is a stair triangle inside the dark cell, k = min(sx, sy) - 1 pixels on a side. That is 1 pixel at NORMAL, 3 at LARGE and 10 at HUGE.
- TINY and SMALL (k = 0) stay exactly as they are.
- The rule follows `RotatedHex.bas:62-79`. That code skips the diagonal test and always fills a single pixel.

**What it changes.**
- It rounds 0, 2-9, A-D, G, J, K, N-S, U-Z.
- It leaves 1, E, F, H, I, L, M and T unchanged. M stays unchanged at every scale: each of its diagonals meets a stem.
- W's outer bottom corners round. Its inner joints stay stepped.
- At HUGE the steps are 6 across by 5 down. A diagonal comes out at about 40 degrees, nearly continuous, but heavier than the stems, with a square joint where 2's diagonal meets its base.

**Cost.**

| Item | Figure |
|---|---|
| Code (measured) | 221 B as subroutines: `sm_col` 120, `sm_row` 28, `sm_fill` 67, two calls 6. About 213 B inlined |
| Guards | Two `tnz sm_k / jreq` guards, about 8 B (estimate), so SMALL and TINY pay only about 3 cycles a cell. `sm_k` must then be worked out in `set_font`. That is safe: every text path calls `set_font` first (`Vm.inc:749,767`, `Graphics.inc:403`) |
| Hex skips smoothing (with option 2) | About 4-6 B (estimate). Not in either measured figure; see "Options 1 and 2 together" |
| Total used in the budget | about 235 B |
| Single-pixel corners | About 183-191 B |
| Tables | 0 B |
| RAM | No new bytes alone. It uses $69-$73, 11 of the 14 line-drawing bytes $69-$76, which text never uses |
| Speed (emulator) | About 0.6 ms more per HUGE digit, 0.4 ms per LARGE character, and about 0.8 ms per redraw of the board's two-digit view. NORMAL is +24% until the guards are in. How accurately the emulator counts cycles is not verified |
| Stack | About 8 B deeper. The CPU stack is 141 B ($0373-$03FF, `Kernel.asm:120`). It has not been measured with TEXT HUGE inside a nested SUB while an interrupt fires; do that before shipping |
| Under today's layout | 4 store blocks (54 to 50) |
| Under (C) | Fits in the 673 B of code room |

To ship it, `Panel.Text` in `tests/Wren.Script.Tests/Panels.cs:60` needs the same rule, and Font_Reference must be regenerated.

Board view 7E: only the 7's diagonal changes. The bit cells at y 26-31 survive only because BITS is drawn after HEX, the same as today.

*Mock-up 1: LARGE board view 7E, before.*
*Mock-up 2: LARGE board view 7E, after.*

HUGE A5: before, with the triangle corners, and with RotatedHex's single-pixel corners, which barely show at 6x5. No program draws HUGE, so this comparison alone does not justify the triangle's extra 25-30 B.

*Mock-up 3: HUGE A5, before.*
*Mock-up 4: HUGE A5, after.*
*Mock-up 5: HUGE A5, single-pixel corners.*

NORMAL WREN MAX: R, N, A and X round. M is unchanged. W's outer corners round and its inner joints stay stepped.

*Mock-up 6: NORMAL WREN MAX, before.*
*Mock-up 7: NORMAL WREN MAX, after.*
*Mock-up 8: NORMAL 24AKX Z7E3F, before.*
*Mock-up 9: NORMAL 24AKX Z7E3F, after.*

### Option 2: hand-drawn hex digits for LARGE and HUGE

**What it is.**
- One 10 x 16 master grid for 0-9 and A-F, stored as 2-byte columns. The table is 16 x 10 x 2 = 320 B.
- It is drawn at two sizes:
  - LARGE: 15 x 24 at 1.5x, using width and height masks ($055A, $55AA). Same box and pitch as today, so `OledThing.bas` needs no change.
  - HUGE: 30 x 32 at 3x2. It must be drawn at y = 0, not 1, or its bottom row is clipped. That also changes `FontReferenceTests.cs:25`. No program uses HUGE, so this is only for the reference sheet.
- Every other character still comes from scaled SMALL.

**Cost (measured, in a scratch build).**
- Text code grows from 228 B to 355 B (+127 B), plus the 320 B table: 447 B in all.
- No new RAM alone: it aliases $69-$72.
- Under today's layout the store moves 7 blocks, to $9440 (store 47). That is exactly the v1 layout the project has just left.
- Under (C): 5 of the font region's 16 blocks and 127 B of the code room.

**Speed.**
- Each LARGE hex character makes 192 `fill16` calls of 1 pixel, against 48 of 12 pixels today.
- The emulator measured 6.2 ms against 8.1 ms for two LARGE digits, and 9.9 ms against 13.0 ms for two HUGE digits: +31%. That is an emulator ratio only.

**Shape facts.**
- At LARGE, uprights and the top and bottom bars are 3 px. Strokes on grid columns 3-4 and rows 7-8 are 4 px. Diagonals step 3 to 5 px.
- 4's crossbar sits on rows 8-9 (3 px), while the other digits' middle bars sit on rows 7-8 (4 px). Move it so they all match.
- 8 and B have a smaller upper bowl, 6 px against 7 px.
- A hex digit now clears an 18 x 24 cell at LARGE (32 rows today) and 36 x 32 at HUGE (40 today).
- **The weight does not match the fallback.** At LARGE, hex horizontals are 3 px and scaled SMALL's are 4 px. Touchstone's `?` sits beside two hex digits (`Touchstone.bas:39-40`) and will look heavier. At HUGE, hex glyphs are 32 rows tall with 4-px bars, against 30 rows and 5-px bars for scaled characters.

**What it buys.** Today's font already tells the pairs apart:
- Today's D differs from 0 by its square left corners and 0's slash.
- Today's B differs from 8 at its three left-hand corners.

The gain is roundness and weight, not telling glyphs apart. The new 0 is an oval with no slash. D and B have square backs. 5 has a real bowl.

**More glyphs in the table.** The programs survey suggested adding `? - . :` and space to the hex set. At 20 B each that is 100 B (80 B without space, which can stay a blank). Either way it passes the region's 37 B of slack:
- It needs a 17th block: store 37 blocks, about 69% of today's life.
- It would cure the `?` weight mismatch on Touchstone's screen.
- Not recommended now. If it is wanted, decide it before the move, so the store moves only once. Any glyph added after the move means moving N again, with another migration.

**Install wear.** The scratch build put the new code inline. That moved everything after `set_font`, so 45 of 81 kernel blocks differed on its first install. Under (C) the table does not move again. Keep the new code after the existing code where it can go there.

*Mock-up 10: Board view today.*
*Mock-up 11: Board view option 2.*
*Mock-up 12: HUGE 3F today.*
*Mock-up 13: HUGE 3F option 2.*
*Mock-up 14: HUGE 0D today.*
*Mock-up 15: HUGE 0D option 2.*
*Mock-up 16: LARGE 8B0D today.*
*Mock-up 17: LARGE 8B0D option 2.*

### Options 1 and 2 together

This combination has not been built. Two things must be settled when it is.

**The mechanisms conflict.**
- `sm_col` builds its 8-bit row masks from the one-byte `tbits`, which holds rows 0-7 only.
- Hex glyphs use 16-row columns. At HUGE they are drawn with tsx 3 and tsy 2, so k = min - 1 = 1, and smoothing would run on the top half of each column only.
- So "hex skips smoothing" needs explicit code: force k = 0 when the hex table is chosen. That is about 4-6 B (estimate), counted in option 1's total above and in neither measured figure.
- Scaled SMALL characters drawn through option 2's 16-bit loop keep the high byte at 0, so smoothing still sees their whole glyph.

**Page-0 RAM runs short (estimate).**

| User | Page-0 bytes it needs |
|---|---|
| Smoothing (step 3) | 11 ($69-$73) |
| Hex and the generalised loop (step 4) | 9-10 ($69-$72) |
| Text styles (step 5) | 2-3 |
| PROP (step 5) | 2 |
| **Total** | **about 24-26** |

- Available to text: the 14 line-drawing bytes $69-$76 (text never draws lines) plus the 5 free bytes on the OLED build ($15, $16, $1B, $7E, $7F). That is 19.
- Overlap is limited. A scaled SMALL character at LARGE needs the loop's position and mask state and smoothing's state at the same time. Only a hex-table character can drop smoothing's.
- So about 5-7 bytes would move to long RAM, at +1 B per access. At 5-8 accesses each, that is about 30-50 B of code. That penalty is in the budget table, and it cuts the code room left after steps 3-5 from about 110-140 B to about 60-110 B.

**Redraw time for the board's main screen (emulator).**
- Two LARGE digits: 6.2 ms today, 8.1 ms with hex digits. Hex characters skip smoothing, so smoothing adds almost nothing to this pair. Without the skip it would add about 0.8 ms (about 8.9 ms).
- CLS, BITS and SHOW are not included in these figures and were not measured.
- The board redraws only when an input changes (`OledThing.bas:43`), so about 2 ms more per redraw should not be noticeable. That has not been checked on a board.

### Option 3: a native NORMAL font

**What it is.**
- 10 x 12 glyphs in today's 12 x 16 cell, so every program still lines up.
- Uprights and bars are 2 px. Diagonals are 2-3 px per row, with 1-px steps.
- Column data exists for 0-9 and A-F only. Other letters exist only in scratch, and G, J and Q are still to draw.

**Cost.** None of this is assembled; the code figures are estimates. Under today's layout every 64 B past the 6 free bytes takes a store block.

| Choice | Table + code | Store blocks under today's layout |
|---|---|---|
| Hex only, 16 glyphs, 12-bit columns | 240 + 75-115 B | 48 |
| 0-9 and A-Z, 36 glyphs, 12-bit columns | 540 + 75-115 B | 43 |
| 0-9 and A-Z, 16-bit columns | 720 + ~100 B | 41 |
| All 95 | 1,710-1,900 B + 45-70 B | 23-26 |

- **Speed:** 2-3 times slower per NORMAL character (estimate). It needs measuring.
- **RAM:** a second `tbits` byte. $7F is free.
- **Byte order:** 16-bit columns read with `ldw x,(x)` are big-endian. The stored order must match.

**Coverage.** The 36-glyph subset covers every NORMAL string in the programs except "Hz". Lowercase, `.` and `-` fall back to scaled SMALL. The weight matches, but the style does not: the fallback z keeps 2-px stairs beside 1-px native steps.

**Verdict.** It overlaps option 1, which also improves NORMAL. The 36-glyph table (540 B) with today's fonts and the hex table makes 1,527 B, about 24 blocks. That is past both the recommended size of 16 and the ceiling of 22. Not recommended now.

*Mock-up 18: Hex A5 3F / 7E 09, today (SMALL x2).*
*Mock-up 19: Hex A5 3F / 7E 09, native NORMAL.*
*Mock-up 20: 9.5Hz / 8B0D, native subset.*

### Option 4: other uses of the bytes

All code figures here are estimates, none assembled.

| Idea | Cost | Notes |
|---|---|---|
| Redraw TINY N and @ | 0 B | The proposed N ($1F,$01,$1E) differs from D by one pixel. Choose a diagonal form such as $1F,$02,$1F, checked against M, and show N next to D before deciding |
| Text styles: clear the cell once, then ink only lit pixels, with flags in font bits 3-7 | ~80-100 B, 2-3 RAM | Flags: REVERSED, TRANSPARENT, DOTS, BOLD (scale 2 and up). `set_font` already masks the font with `and a,#7` (`Graphics.inc:278`). Opaque text is about as fast or a third slower, not faster: clearing an 18 x 32 cell is 576 plots. Only TRANSPARENT text is faster. DOTS at scale 1 needs a guard, or the text is invisible. `set_font` has three callers (`Vm.inc:749,767`, `Graphics.inc:403`) |
| Proportional spacing (PROP, TEXT only) | ~60 B, 2 RAM | Mixed-case SMALL lines get 15-25% shorter: "Hello, world!" goes from 78 to 60 px. Keep HEX/DEC monospaced |
| Narrow NORMAL decimal point | 0 B with PROP; about 10-15 B as a special case without it | `TEXT x, y, ".", NORMAL+PROP` would advance only the dot's own width plus a gap, so it replaces the `FILL ..., 3, 3` in `Frequency.bas:67`, `Voltmeter.bas:40` and `Stopwatch.bas:70`. Covered by PROP, so no separate step. Without PROP it is not worth 10-15 B: the FILL works and costs each program a few bytes of store |
| Any scale, from the font argument's high byte | ~30 B | For example 4x4 digits (24 px pitch). Opaque digits clear their whole 24 x 32 cell, so a tab or BITS beside them must be redrawn after each HEX |
| Seven-segment font | ~44 B table + 100-130 B | Only if seven segments are to be the board's look. SevenSegment.bas already does it in BASIC |
| Outline, bold SMALL, a READOUT statement, 6-row TINY capitals | - | Not worth it |

The styles, PROP and any-scale items come to about 170-200 B. They change the same drawing loop as options 1 and 2, so they must be designed and assembled after those, within the RAM limits above.

*Mock-up 21: Before: SMALL monospaced.*
*Mock-up 22: After: SMALL proportional.*
*Mock-up 23: After: dot-matrix LARGE board view.*
*Mock-up 24: After: big digits plus label.*
*Mock-up 25: After: TINY with N and @ redrawn.*

## Ranked plan

Ranked by value per byte, and by what has to come first.

| Order | Step | Kernel bytes | Store cost | Value |
|---|---|---|---|---|
| 1 | Redraw TINY N and @, choosing an N that cannot be read as D | 0 | 0 | Readable labels for free |
| 2 | Layout (C): the font region at $9280 with N = 16, OLED board only, FAT v3 with migration, per-board store geometry, reordered Install kernel, recognition fix, an install counter | 0 B of kernel code, but about 400-600 lines of C# and tests (rough estimate) | 16 blocks, once (store 38, 70% of upload life). First install: 20 of 74 kernel blocks plus the font blocks | Code room goes from 6 B to 673 B. The fonts are under UBC and stop moving. The store moves once rather than once per feature |
| 3 | Smoothing at NORMAL, LARGE and HUGE, with guards | ~235 B of code | 0 (code room) | Improves every scaled glyph, including the board view and all NORMAL readouts |
| 4 | Hand-drawn hex for LARGE and HUGE, with 4's bar fixed, assembled together with step 3, hex skipping smoothing | 320 B table + 127 B code | 0 (font region) | Rounder hex on the board's main screen |
| 5 | Text styles, PROP (which also gives a narrow NORMAL point) and any scale, if the code room and page-0 RAM left allow | ~170-200 B, plus ~30-50 B for state moved to long RAM | 0 if it fits | Layout freedom for labels and readouts |
| - | `? - . :` and space in the hex table | 80-100 B | a 17th block (store 37) | Matches Touchstone's `?`; decide before the move or not at all |
| - | Native NORMAL, a full large alphabet, large lowercase | 600 B or more | Past both the recommended size and the ceiling | Not justified by what the programs draw |
| - | Trimming existing kernel code instead | unknown | 0 | Not examined |

If step 4 is not wanted, N = 11 holds today's 667 B of fonts (704 B), and N = 12 adds 101 B of slack. The store would then be 43 or 42 blocks.

Steps that go with step 2:
- Rebase Wren 24's write counts.
- Correct the S103 endurance figure once it has been checked against the datasheet.
- Close the $FD hole in Wren 24's plan.

## Open questions for the maintainer

1. **Font region size.** Recommended: N = 16 (store 38 blocks, 2,432 B), sized for today's fonts plus the hex table, and moved once. The alternatives are N = 12 (store 42) without hand-drawn hex, or N = 17 (store 37) with `? - . :` and space added to the hex set.
2. **One layout or two.** Recommended: the font region on the OLED board only. The LED board keeps $9280 and its kernel bytes, and Wren reads the store geometry from the info block, with the compiler told the target board. The alternative is one layout for both boards, which costs the LED board 16 blocks for nothing.
3. **Wren 24.** Should its serial loader also move into a UBC-locked region below the store, instead of 12 $FD blocks that today's planner would overwrite? Either way, its store would be 26 blocks at N = 16.
4. **Smoothing corner size.** The triangle (about 213 B inlined, plus guards) shows clearly at HUGE, which no program uses. At LARGE it is 3 px against RotatedHex's single pixel (about 183-191 B), and no LARGE single-pixel picture has been made. Recommended: render LARGE both ways first; if they look alike, take the single pixel and save 25-30 B.
5. **Hex glyphs.**
   - Accept that hex digits look lighter than scaled neighbours such as Touchstone's `?`?
   - Drop the slash from 0?
   - Draw HUGE at y = 0? (Only the reference sheet is affected.)
6. **Worn blocks and install counting.** What should Install kernel do when the blocks that become fonts carry heavy wear: warn, or refuse? Recommended: refuse when a count plus the expected installs passes about 90. Should an EEPROM install counter be added, so that future installs can be budgeted? The installs made so far cannot be recovered.
7. **v1 boards.** Do any boards with the old store at $9440 still exist? If not, drop `MigrateVersion1`.
8. **Datasheets.** Please confirm from the datasheets:
   - the S103's program-flash endurance (probably 10,000, not 100,000);
   - the S003's 100 and 100,000, and which document states them;
   - how the UBC option byte counts pages.
