# Wren 24: bring-up

The whole bring-up of a Wren 24 board, in order, cheapest and safest first. Each step says
the board's state before it, what to do, what to measure and what to expect, and what to
paste back. **Stop at any "Stop" line** and paste back what the step asks for, with what you
saw; carry on only once it is understood.

The board is described in [`Wren24.md`](Wren24.md); its parts and designators are in
[`hardware/Wren24/Wren24_BOM.md`](../hardware/Wren24/Wren24_BOM.md). Where a step settles one of
`Wren24.md`'s open items, it says which.

## Before you start

**The board as it arrives.** JLC has fitted U1 (STM8S103F3), U2 (CH343P), U3 (XC6206 3.3 V
regulator), J1 (USB-C), D1 (Schottky), D2 (1N4148W), D3-D6 (LEDs), R1-R8 and C1-C9. J3 (the
user LED's cut trace) is intact. H1 and H2 (the DIP rows), H3 (the OLED socket) and J2 (the
supply header) are empty holes.

**The tools.** A meter, the 4-channel scope with ×10 probes, the ST-LINK V2, an Arduino
Mega, a 0.49" 64x32 OLED module, a breadboard, the bench supply, a magnifier, a USB-C cable
(USB-A to C or C to C).

**Wren.** The Windows app offers Wren 24: the Board menu lists **Wren 24, 8 inputs
(STM8S103F3)** and **Wren 24, USB debugging, 6 inputs (STM8S103F3)**, and Debug → Target lists
**Wren 24 on USB**. Nothing needs turning on. (The browser version does not offer Wren 24.)

**Names used below** are the ones on the infosheet,
[`Wren24_Block.png`](Infographics/Wren24_Block.png), "The board from above, to scale": USB-C at
the top, parts facing you. A pin is its name with its small number in brackets. From the
back the two rows change sides; the silk there carries the same names.

| Name | Where it is |
|---|---|
| D0 side | The left row, from the USB end: D0 (1), D1 (2), D2 (3), D3 (4), D4 (5), D5 RX (6), D6 TX (7), D7 (8), SDA (9), SCL (10), VCC (11), GND (12). The back's silk calls it H1 |
| SWIM side | The right row, from the USB end: VCC (24), SWIM (23), GND (22), NRST (21), 5V USB (20), NC (19), NC (18), INV (17), BAR (16), HEX (15), PD3 (14), PD2 (13). The back's silk calls it H2 |
| J2 5V, J2 middle, J2 3V3 | J2 USB SUPPLY's three holes, left to right: diode D1's output, VCC, U3's output |
| H3 GND, H3 VCC, H3 SCL, H3 SDA | The H3 OLED socket's four holes, left to right |
| GND | GND (12) or GND (22) (and the USB-C shell, once step 1.3 has shown it is GND) |
| VCC | VCC (11) or VCC (24) |
| LED D4, diode D1 | Parts, not pins. D1-D6 name both on the infosheet: here a part always says what it is, and a pin has its number |

Before step 4 the pins are plated holes, probed from either side; after it, header pins.

Every reading below is to GND unless it names two points.

---

## Step 1. Inspection and resistance, unpowered

**State:** as it arrived. Nothing plugged in, nothing fitted.

### 1.1 Look

Under the magnifier, top side:

1. U1 (TSSOP-20): every lead on its pad, no bridge between neighbours (0.65 mm pitch), the pin 1 dot
   matching the silk's mark.
2. U2 (QFN-16) and U3 (SOT-23): square on their pads. JLC's placement was corrected by hand (U2
   and U3 turned 90° clockwise, the LEDs 180°): the check for the LEDs is 1.4.
3. J1 (USB-C): the 12 signal tails with no bridge, the shell legs soldered.
4. J3: the thin trace between its two pads is there.
5. No solder balls, no lifted part.

**Stop** if anything is bridged or missing: a photo of it.

### 1.2 Shorts on the supplies

Meter on resistance (the 20 kΩ range, or auto). A reading that climbs and settles is a
capacitor charging: read it after 5 seconds. Put the probes on, then swap them over, and give
the lower of the two.

| Probes | Expect | Stop if |
|---|---|---|
| 5V USB (20) and GND | Over 10 kΩ (many meters end at OL) | Under 100 Ω |
| VCC (24) and GND | Over 5 kΩ | Under 100 Ω |
| J2 3V3 and GND | Over 10 kΩ | Under 100 Ω |
| J2 5V and GND | OL | Under 1 MΩ |
| 5V USB (20) and VCC (24) | Over 10 kΩ (no shunt: they are not joined) | Under 100 Ω |
| NRST (21) and GND | Over 10 kΩ (C2 charges) | Under 100 Ω |

### 1.3 The nets that should join, and the neighbours that should not

Meter on continuity (beep).

| Probes | Expect |
|---|---|
| GND (12), GND (22), H3 GND, the USB-C shell | All beep to each other |
| VCC (11), VCC (24), H3 VCC, J2 middle | All beep to each other (a short chirp then silence on GND is C9 charging, not a short) |
| H3 SCL and SCL (10); H3 SDA and SDA (9) | Beep |
| Every pair of neighbours down the D0 side (D0-D1, D1-D2 ... VCC-GND) and down the SWIM side (VCC-SWIM, SWIM-GND ... PD3-PD2) | **No** beep |
| J2 5V and J2 middle; J2 middle and J2 3V3 | **No** beep |

**Stop** if a neighbour pair beeps (which pair), or a net does not join (which point).

### 1.4 The diodes and LEDs, one at a time

Meter on diode test. The meter's current lights an LED faintly: look for the glow.

| Part | Red probe | Black probe | Expect | Then swap the probes: expect |
|---|---|---|---|---|
| Diode D1 (Schottky) | 5V USB (20) | J2 5V | 0.10-0.40 V | OL |
| Diode D2 (1N4148W) | NRST (21) | Diode D2's pad that does **not** beep to NRST (21) | 0.40-0.80 V | OL or over 1.5 V |
| LED D3 (PWR, green) | LED D3's pad that does **not** beep to GND | LED D3's pad that beeps to GND | Glows green; 1.7-2.6 V | OL, no glow |
| LED D4 (RX, yellow) | VCC (24) | LED D4's pad that does **not** beep to VCC (24) | Glows yellow; 1.6-2.4 V | |
| LED D5 (TX, yellow) | VCC (24) | LED D5's pad that does **not** beep to VCC (24) | Glows yellow; 1.6-2.4 V | |
| LED D6 (USER, red) | VCC (24) | LED D6's pad that does **not** beep to VCC (24) | Glows red; 1.5-2.2 V | |

For LEDs D4-D6 find the pads with continuity first: one pad of each beeps to VCC (24) (its
anode); the black probe goes on the other.

**Stop** if an LED does not glow the right way round (it is fitted reversed), or diode D1
reads the other way.

### 1.5 The resistors that matter at power-up

Meter on resistance, probes on the resistor's own two pads.

| Part | Expect |
|---|---|
| R1, R2 (USB-C CC, 5.1 kΩ) | 5.0-5.2 kΩ each. Without them a USB-C charger or C-to-C cable gives no 5 V |
| R3, R4 (1 kΩ, the serial lines) | 0.95-1.05 kΩ |

**Paste back** (fill in):

```
Step 1
1.1 look: ok / (what)
1.2 5V USB-GND ____  VCC-GND ____  J2 3V3-GND ____  J2 5V-GND ____  5V USB-VCC ____  NRST-GND ____
1.3 GND joined: yes/no  VCC joined: yes/no  SCL/SDA: yes/no  neighbours: none beep / (which)
1.4 diodes: D1 ____ / ____  D2 ____   LEDs: D3 ____ glow?  D4 ____ glow?  D5 ____ glow?  D6 ____ glow?
1.5 R1 ____  R2 ____  R3 ____  R4 ____
```

---

## Step 2. First power, no shunt

### 2.1 From the bench supply, current-limited

**State:** as after step 1. **No USB cable.** Nothing fitted.

5V USB (20) is USB's raw 5 V. With no cable in J1 it can be fed from the bench supply, whose current
limit protects the board if something is wrong. (Never feed 5V USB (20) while a USB cable is in.)

1. Set the bench supply to **5.00 V, current limit 50 mA**, output off.
2. Push a male jumper wire's pin into 5V USB (20) and one into GND (22), and hold or
   clip them so they touch the plating. Supply + to 5V USB (20), − to GND (22).
3. Output on. Read the supply's current at once.

| Measure | Expect | Stop if |
|---|---|---|
| Supply current | Under 20 mA (U2 and U3 only; VCC is off) | Over 30 mA, or the supply goes into current limit |
| J2 3V3 (U3's output) | 3.23-3.37 V | Outside |
| J2 5V (diode D1's output, no load) | 4.5-5.0 V | Under 4.3 V |
| VCC (24) | Under 0.5 V (no shunt: nothing feeds VCC) | Over 0.5 V: something feeds VCC from USB's 5 V |
| The four LEDs | All dark | Any lit |

4. Output off. Take the wires out.

### 2.2 From USB

**State:** as after 2.1. No bench supply, nothing fitted, no shunt (J2 is still holes).

1. Open **Device Manager** (right-click Start → Device Manager) and expand **Ports (COM & LPT)**.
2. Plug the USB-C cable into J1 and the computer.

| Measure | Expect | Stop if |
|---|---|---|
| 5V USB (20) | 4.75-5.25 V (4.6 V on a long or thin cable) | Under 4.4 V |
| J2 3V3 | 3.23-3.37 V | Outside |
| VCC (24) | Under 0.5 V | Over 0.5 V |
| The four LEDs | All dark | Any lit |
| Device Manager | Either a new port appears, or nothing: with VCC off the CH343P's serial side has no supply, and whether it still enumerates is not known. Not a fault either way: write down which. Step 3.2 must see it | Windows says "USB device not recognised" |

3. Unplug the cable.

**Paste back:**

```
Step 2
2.1 current ____ mA  J2 3V3 ____ V  J2 5V ____ V  VCC ____ V  LEDs dark: yes/no
2.2 5V USB ____ V  J2 3V3 ____ V  VCC ____ V  LEDs dark: yes/no  Device Manager: (new port name, or nothing, or an error)
```

---

## Step 3. The shunt positions: VCC at 3.3 V and about 4.6 V

**State:** as after step 2. USB unplugged.

### 3.1 Fit J2

J2 is the one header this step needs, so it goes on now; the rest follow in step 4.

1. Put the 1x3 header in J2's holes from the top (the parts' side), short ends through.
2. Solder one pin on the back, check the header stands square, then the other two.
3. Continuity: J2 middle beeps to VCC (24); J2 5V and J2 3V3 do not beep to each other or to
   J2 middle.

### 3.2 The board's current, with the meter as the shunt

No shunt on J2 yet. The meter, on its mA range (200 mA, or auto mA), stands in for the shunt,
so the reading is everything VCC draws. The chip is blank, so this is the chip at reset, the
PWR LED and the CH343P's serial side.

1. Meter on DC mA. **3V3 first:** red probe on J2 3V3, black on J2 middle, with clip leads
   (hands are wanted for Device Manager).
2. Plug in USB.

| Measure | Expect | Stop if |
|---|---|---|
| Meter current | 0.5-6 mA | Over 15 mA |
| PWR (LED D3) | Lit, green | Dark |
| RX, TX, USER | Dark (a blank chip runs nothing; a faint glow is possible: note it) | Brightly lit |
| Device Manager, Ports | A new port: **USB-SERIAL CH343 (COM*n*)** with WCH's driver, or **USB Serial Device (COM*n*)** with Windows' own | No new port: **stop** |

3. While it is plugged in: in Device Manager, double-click the new port → **Details** tab →
   Property **Hardware Ids**. The first line should begin `USB\VID_1A86&PID_55D3` (1A86 is
   WCH; 55D3 is the CH343; another PID is not a fault). Right-click it → Copy.
4. Unplug USB. **5V:** red probe on J2 5V, black on J2 middle. Plug in USB.

| Measure | Expect | Stop if |
|---|---|---|
| Meter current | 0.5-8 mA | Over 15 mA |
| PWR LED | Lit, brighter than at 3V3 | |

5. Unplug USB.

### 3.3 VCC on each shunt position

Always move the shunt with USB unplugged.

| Shunt on J2 | Plug in USB, then measure | Expect | Stop if |
|---|---|---|---|
| **3V3** (J2 middle and J2 3V3) | VCC (24) | 3.23-3.37 V | Outside 3.15-3.45 V |
| | 5V USB (20) | 4.75-5.25 V | |
| **5V** (J2 5V and J2 middle) | VCC (24) | 4.5-4.9 V (5V USB less diode D1's drop) | Outside 4.3-5.1 V |
| **Off**, parked on J2 3V3 alone, its other half hanging past the end of J2 | VCC (24) | Under 0.5 V, PWR dark | Over 0.5 V |

Leave the shunt **parked** (off) and USB unplugged.

**Paste back:**

```
Step 3
3.1 J2 fitted; J2 middle to VCC: yes/no
3.2 3V3: ____ mA  5V: ____ mA  PWR lit: yes/no  others dark: yes/no
    port: (name as Device Manager shows it, COM number)
    Hardware Ids: (first line)
3.3 3V3: VCC ____ V  5V USB ____ V   5V: VCC ____ V   off: VCC ____ V
```

---

## Step 4. Fitting the headers

**State:** J2 fitted, shunt parked, nothing plugged in.

### 4.1 The two rows of pins (H1 the D0 side, H2 the SWIM side)

The turned-pin headers hang **below** the board, as a chip's legs, and are soldered on the top
(the parts' side). The breadboard holds them straight while they are soldered:

1. Push the two 1x12 turned-pin headers into the breadboard, one each side of the centre
   channel, 0.6" apart (on a standard breadboard, rows d and h), lined up column for column. Lay
   the board over them, parts up, USB-C hanging off the end, so every pin comes up through its
   hole.
2. Solder the four corners: D0 (1), GND (12), VCC (24) and PD2 (13). Check the board sits
   flat on all four.
3. Solder the rest. Each joint a small cone round the pin; no solder near U1 or the parts by
   the edge.
4. Lift the board out.

### 4.2 H3, the OLED socket

The 1x4 female socket stands on the **top**, soldered on the back. Solder one pin, check it
is square, then the rest. No module yet.

### 4.3 Check again

Meter on continuity, probes on the pins now:

1. Each neighbouring pair down the D0 side and the SWIM side (as 1.3): **no** beep.
2. GND (12), GND (22) and H3 GND: beep together. VCC (11), VCC (24) and H3 VCC: beep together.
3. VCC to GND (resistance, after 5 s): over 5 kΩ.

Then shunt on **3V3**, USB in: VCC (24) 3.23-3.37 V, PWR lit. USB out, shunt parked.

**Stop** if a neighbour pair beeps: a bridge to clear before power.

**Paste back:**

```
Step 4
neighbours: none beep / (which)   VCC-GND ____   VCC at 3V3 ____ V
```

---

## Step 5. SWIM with the ST-LINK: Connect, Install kernel, a program, the OLED's way up

**State:** all headers fitted, **shunt parked (off), USB unplugged**, no OLED module.

### 5.1 Wiring

1. Put Wren 24 on the breadboard across the centre channel, every pin in its own column.
2. Four wires from the ST-LINK V2 dongle (the label on its case names its pins), by name:

| ST-LINK pin | Wren 24 pin |
|---|---|
| RST | NRST (21) |
| GND | GND (22) |
| SWIM | SWIM (23) |
| 3.3V | VCC (24) |

The board runs from the ST-LINK's 3.3 V. That is why the shunt is parked and USB unplugged:
the ST-LINK's 3.3 V and the board's own supply must never meet.

3. Plug the ST-LINK into the computer. PWR lights.

| Measure | Expect | Stop if |
|---|---|---|
| VCC (24) | 3.1-3.4 V | Under 3.0 V |
| 5V USB (20) | Under 0.3 V: the CH343P does not feed USB's side from VCC | Over 0.3 V |
| RX (LED D4) | Dark (open item 17: the CH343P unpowered, its TXD on VCC's side) | Lit: note it, carry on |
| TX, USER | Dark | |

### 5.2 Connect, with no OLED

1. In Wren, **Board → Wren 24, 8 inputs (STM8S103F3)**.
2. **Tools → Firmware…**. The list shows the ST-LINK; choose it and click **Connect**.

The log names the ST-LINK and the voltage it sees (a clone says "not measured"), then a line
beginning `SWIM connected;` with the SWIM_CSR value, then these two:

```
Board: not known
Firmware: empty
```

"Board: not known" is right here: Wren tells an OLED board by its OLED answering on I2C, and
there is none yet. "Firmware: not Wren's (Install kernel replaces it)" instead of "empty" is
also fine (something on the chip from the factory): say which.

3. Click **Copy** under the log, and keep it for pasting back.
4. Click **Disconnect**. Unplug the ST-LINK from the computer.

**Stop** if Connect fails: the log's last lines. Check the four wires first.

### 5.3 The OLED

1. Look at the module's pin labels. They must read **GND, VCC, SCL, SDA** in the order of H3's
   holes (the back's silk names them). **Stop** if the module reads VCC, GND, SCL, SDA: it must
   not go in (open item 11).
2. Plug the module into H3, lying back over the board, face up.
3. Plug the ST-LINK in again. **Tools → Firmware… → Connect.**

```
Board: OLED Thing
Firmware: empty
```

"OLED Thing" is right: an OLED answered at $3C, and Wren 24 looks like an OLED Thing over
SWIM. The OLED shows nothing yet (no one has set it up).

**Stop** if it still says "not known": the I2C path (H3, SDA (9), SCL (10)), or the module.

### 5.4 Install the kernel, 8 inputs

1. Still with **Board → Wren 24, 8 inputs**, click **Install kernel**, then **Click again to
   install**. It takes a few seconds.
2. The log should include these lines, character for character:

```
The board: an OLED answered at I2C address $3C.
EEPROM: 640 bytes, so the program settings get 512 bytes at $4080.
```

and end with:

```
Board: OLED Thing, 640 bytes of EEPROM
Firmware: Wren's kernel, up to date
Program: none
```

640 bytes is the S103's EEPROM (open item 15: Install kernel tells the S103 by it).

3. Click **Copy** under the log. Click **Disconnect**: the kernel starts. The OLED shows
   **Wren** in large letters and **No program** under it.
4. **Open item 9, first look.** Note which way "Wren" reads, with the board held USB-C to the
   left and the OLED end to the right:
   - upright (its top toward the SWIM side), upside down (its top toward the D0 side), or
     turned (its top toward the USB end or the OLED end);
   - and whether it is mirrored (it should not be).
5. Close the Firmware window.

### 5.5 A program over SWIM, and the OLED's way up

1. **Debug → Target → Thing on the programmer.**
2. **File → Open…**, `programs\Wren24\Orientation.bas` in your Wren folder.
3. **Ctrl+F5** (Debug → Start Without Debugging). Messages:

```
Starting the program on the Thing…
```

then the upload, the programmer's name, and:

```
The Thing is running the program.
```

4. The OLED shows a one-pixel frame round the whole screen, an arrow into one corner with
   **TOP** beside it, and **FF** (the eight inputs, all open) in the opposite corner.

| Look | Expect | Stop if |
|---|---|---|
| The frame | All four edges, each a one-pixel line, none missing or doubled | An edge missing or the picture shifted: the module is not a 64x32 SSD1306/SSD1315 at column 32 |
| The inputs | FF | Anything else: which bits read 0 |
| Which way TOP reads | As in 5.4 | |

5. **Open item 9.** With the board USB-C to the left: which edge of the board is the top of
   the text toward (SWIM side, D0 side, USB end, OLED end)? Mirrored? A photo helps. The board works either
   way; how Wren 24 should show is Michael's decision, then a Wren 24 `IF` block in the
   kernel if it needs one.

**Paste back:**

```
Step 5
5.1 VCC ____ V  5V USB ____ V  RX LED: dark/lit
5.2 log: (paste the Firmware window's log)
5.3 Board: ____
5.4 log: (paste)   "Wren" reads: upright / upside down / top toward USB / top toward OLED end; mirrored: no/yes
5.5 Messages: (paste)   frame: all four edges / (which missing)   inputs: ____   TOP reads: (as above)
```

---

## Step 6. The inputs D0-D7, driven from a Mega, with USB in and out

**State:** the 8-input kernel (the OLED Thing's) on the board, Orientation.bas in its
store, OLED fitted, shunt parked, USB unplugged, the ST-LINK on its four wires.

### 6.1 The Mega and its sketch

`firmware/InputSource/InputSource.ino` drives D0-D7 open-drain: a 0 pulls a line low, a 1
lets it go and the kernel's pull-up raises it to Wren 24's VCC. So the Mega never drives a
line high, and Wren 24 may run at 3.3 V.

1. In the Arduino IDE open `firmware\InputSource\InputSource.ino`, **Tools → Board → Arduino
   Mega or Mega 2560**, its port, **Upload**.
2. **Tools → Serial Monitor**, 115200 baud, line ending **New Line**. It prints
   `D7-D0 = FF  (11111111)`.
3. With the Mega powered from its USB, wire: Mega **A0-A7** to Wren 24 **D0 (1)** to **D7 (8)**
   in order (A0 to D0 (1), A5 to D5 RX (6), A6 to D6 TX (7), A7 to D7 (8)), Mega **GND** to
   Wren 24 **GND (12)**. Nothing to the Mega's 5V.

### 6.2 The program that shows the inputs

1. **Board → Wren 24, 8 inputs**, **Debug → Target → Thing on the programmer**.
2. **File → Open…** `programs\OledThing\OledThing.bas` (the OLED Thing's own behaviour: the
   inputs as two hex digits over eight bit cells, b7 on the left, filled for 1).
3. **Ctrl+F5.** The OLED shows **FF** and eight filled cells.

### 6.3 USB unplugged: the CH343P unpowered

The board runs from the ST-LINK's 3.3 V.

1. In the Serial Monitor type `w` and Enter. The Mega walks one line low at a time, 2 s each:
   FE, FD, FB, F7, EF, DF, BF, 7F, then FF and 00, round and round.
2. Watch two rounds.

| Mega puts out | OLED shows | LEDs |
|---|---|---|
| FE ... 7F | The same hex; the one outlined cell moves from the right (b0) to the left (b7) | DF: RX lit or dark, either (open item 17: note which); BF: TX lit (D6 TX (7) is the TX LED's line); 7F: USER lit |
| FF | FF, all filled | All but PWR dark |
| 00 | 00, all outlined | TX and USER lit; RX as at DF |

3. Type `s`, Enter, then `00`, Enter (all lines low). Meter: D5 RX (6) and D6 TX (7):
   under 0.2 V each.
4. Type `FF`, Enter. D5 RX (6) and D6 TX (7): within 0.2 V of VCC.

**Stop** if a hex digit is wrong for a step: which step, and what it showed (a bit stuck, or
two bits swapped).

### 6.4 USB in: the CH343P powered (open item 4)

The CH343P's TXD now holds D5 RX (6) high through R3 (1 kΩ), and the Mega must pull against it.

1. Unplug the ST-LINK from the computer, and take its **3.3V wire off VCC (24)** (RST, GND and
   SWIM stay). Its 3.3 V and USB's must never meet.
2. Shunt on **3V3**. Plug in USB. Plug the ST-LINK in again (for uploads only).
3. Type `w`, Enter, and watch a round as in 6.3. Now RX stays dark throughout.
4. Type `s`, then:

| Type | Measure | Expect | Stop if |
|---|---|---|---|
| `DF` (D5 RX low) | OLED; D5 RX (6) | DF; under 0.4 V (the Mega sinks 3.3 mA through R3) | OLED shows FF: D5 RX is not pulled low enough (open item 4) |
| `BF` (D6 TX low) | OLED; D6 TX (7) | BF; under 0.2 V; TX lit | |
| `FF` | OLED; D5 RX (6) and D6 TX (7) | FF; both within 0.2 V of VCC | |

5. Unplug USB, shunt on **5V**, plug USB in, and repeat the `DF` row: DF, D5 RX (6)
   under 0.5 V.
   Then unplug USB and park the shunt.

### 6.5 The mode, hold and latch pins

With USB in and the shunt on **3V3**, the Mega holding `A5`, a wire from each of these pins
to GND in turn, then off again:

| Pin to GND | OLED (OledThing.bas) |
|---|---|
| HEX (15) | Only the bit cells, tall |
| BAR (16) | Two big digits |
| HEX (15) and BAR (16) both | The die: it rolls while any input is low (A5 has four); type `FF` and it settles on a face. Take both off, type `A5` |
| INV (17) | The picture inverted |
| PD2 (13), hold | While it is low, changing the Mega's byte (`3C`) does not change the screen; off again shows 3C |
| PD3 (14), latch | Type `5A`: the screen shows 5A only after PD3 (14) is touched to GND once; another byte stays until the next touch. Only a reset ends latching: Ctrl+F5 again |

Then unplug the Mega's wires from Wren 24.

**Paste back:**

```
Step 6
6.3 walk (USB out): all right / (which step wrong, what it showed)
    RX at DF: dark/lit   D5 RX at 00 ____ V  D6 TX at 00 ____ V   at FF: ____ / ____ V
6.4 walk (USB in): all right / (which)   DF: OLED ____ D5 RX ____ V   BF: OLED ____ D6 TX ____ V   FF: ____ / ____ V
    at 5V: DF: OLED ____ D5 RX ____ V
6.5 HEX / BAR / die / INV / hold / latch: each right? (which not)
```

---

## Step 7. Wren 24's kernel over USB: upload, run, breakpoints, stepping, 115200 baud, DTR reset

**State:** OLED fitted; the ST-LINK on three wires (RST, GND, SWIM; its 3.3V wire off VCC
(24)); shunt on **3V3**; USB in; the Mega disconnected.

### 7.1 Install the USB debugging kernel, over SWIM

1. **Board → Wren 24, USB debugging, 6 inputs (STM8S103F3)**.
2. **Tools → Firmware… → Connect** (through the ST-LINK; the board runs from USB). Then
   **Install kernel**, **Click again to install**. The log should include:

```
EEPROM: 640 bytes, so the program settings get 512 bytes at $4080.
The program table keeps the store's first 12 blocks for Wren 24's serial code.
```

and end with:

```
Board: Wren 24, 640 bytes of EEPROM
Firmware: Wren's kernel, up to date
```

3. **Copy** the log. **Disconnect**, close the window. Unplug the ST-LINK from the computer and
   take its three wires off: from here on Wren 24 needs only its USB cable.

**Stop** if Install kernel fails: the log.

### 7.2 Upload and run over USB

1. **Debug → Target → Wren 24 on USB**.
2. **File → Open…** `programs\Wren24\Blink.bas`.
3. **Ctrl+F5.** RX and TX flicker during the upload. Messages:

```
Starting the program on Wren 24…
```

then the upload's blocks and a line beginning `Uploaded`, then `Through COMn.` and:

```
Wren 24 is running the program.
```

4. The OLED shows **COUNT** and a number going up twice a second; the USER LED blinks, lit half
   a second, dark half a second. Bottom right: **7F** while the LED is lit, **FF** while it is
   dark (D5 RX and D6 TX read 1 under this kernel; the lit LED is D7 (8) driven low).
5. **Ctrl+F5** again, with nothing changed. The count starts again from 0, and Messages says,
   character for character:

```
Wren 24 already holds this program: nothing uploaded, no flash written.
```

6. Change `ON EVERY 500` to `ON EVERY 250`, **Ctrl+F5**: an upload (some blocks already in
   the store), and it blinks twice as fast. Change it back, **Ctrl+F5**.
7. A bigger upload: **File → Open…** `programs\OledThing\OledThing.bas`, **Ctrl+F5**: 963
   bytes, 16 blocks. The OLED shows **FF** over eight filled cells. Then open Blink.bas again
   and **Ctrl+F5**.

**Stop** if an upload fails: Messages (Copy All), and the diagnostic log (Tools → Diagnostic
log on, the run again, then Tools → Copy diagnostic log).

### 7.3 Breakpoints and stepping

Blink.bas is open and running.

| Do | Expect |
|---|---|
| Click on the line `count = count + 1`, **F9** | A breakpoint mark |
| **F5** | Within half a second it stops on that line. Variables shows count |
| **F10** three times | The arrow steps to `lit = ...`, `LEDS lit`, `seen = INPUTS`; the USER LED changes as it steps past `LEDS lit` |
| **F10** | On `Draw` |
| **F11** | Into `SUB Draw`, on `CLS` |
| **Shift+F11** | Out of `Draw`; the OLED shows the new count. It may stop at the next handler that runs (below) |
| **F5** | Stops at the breakpoint again; count one more |
| **F9** on the same line (off), **F5** | Runs on; the count in Variables keeps up |
| **Ctrl+Alt+Pause** (Break All) | Stops at the next statement |
| Click a line in `SUB Draw`, **Ctrl+F10** (Run To Cursor) | Stops there |
| **Shift+F5** | Messages: `Debugging stopped: Wren 24 runs the program on its own.`; it keeps counting |

Wren 24's one difference from a Thing: stepping past the end of a handler stops at the next
handler that runs.

### 7.4 The bit time at 115200 baud (open item 7)

The kernel runs UART1 from the 16 MHz HSI, which ST trims to 1 % at 25 °C. The kernel's
divider gives 115108 baud, a bit 8.69 µs. A frame with length 0 carries a byte of 00, which is
one low pulse of nine bits (the start bit and eight 0s): **78.2 µs** from the board, 78.1 µs
from the computer. Its width is the figure to read.

Every frame Wren and the kernel exchange has 00 bytes, and nothing on these lines is low for
longer than one 00 byte, so the scope's pulse-width trigger catches one: **trigger type Pulse
(or Pulse Width), negative (low) pulse, wider than 60 µs**, level 1.6 V, mode **Normal**,
timebase **20 µs/div**. Read the pulse with the scope's −Width measurement, or with cursors on
its two edges. (Without a pulse trigger: edge trigger, falling, Single, 200 µs/div, then zoom
on the widest low pulse.)

Probes (×10, ground clips on GND (12) or GND (22)):

| Channel | Probe on | Volts/div |
|---|---|---|
| CH1 | D6 TX (7): the board's transmit | 1 V |
| CH2 | D5 RX (6): the computer's transmit, after R3 | 1 V |
| CH3 | NRST (21) | 1 V |

**The board's bit time.** The pulse trigger on CH1. Press **Ctrl+F5**: the kernel's answers
(and its R frame, `R` 00 `R`, after the reset) carry 00 bytes.

| Read | Expect | Stop if |
|---|---|---|
| The low pulse's width (one 00 byte) | 78.2 µs; 77.4-79.0 µs is within the HSI's 1 % | Outside 76.2-80.1 µs (2.5 %): report it with the room's temperature. 57600 baud is the fallback |
| The narrowest high or low step on the screen | 8.7 µs (one bit) | |

**The computer's bit time.** The pulse trigger on CH2 instead, **Ctrl+F5** (Wren's hello is
`H` 00 `H`). The width: 78.1 µs. Report it beside the board's.

### 7.5 DTR auto-reset (open item 8)

**One reset per run.** Trigger CH3, falling edge, 1.6 V, **Single**; timebase **100 ms/div**,
the trigger point near the left. **Ctrl+F5.**

| Read | Expect |
|---|---|
| NRST low pulses in the screen after the trigger | **One** (Wren's 5 ms DTR pulse). Two would mean Windows also toggles DTR as the port opens: harmless, but report it |

Then timebase **5 ms/div**, **Single**, **Ctrl+F5** again:

| Read | Expect | Stop if |
|---|---|---|
| NRST's low level | Under 0.9 V (diode D2's drop on CH343P's DTR# low) | Over 1.0 V: the chip may not reset |
| How long it is low | 5-30 ms (Wren holds DTR 5 ms; USB adds some) | |
| The rising edge | A slow curve (C2 and the chip's pull-up), crossing 2.3 V within 15 ms | |

**Another program holding the port.**

1. Shift+F5 if debugging; Blink.bas runs on its own.
2. In the Arduino IDE, **Tools → Port →** Wren 24's COM port, then **Tools → Serial Monitor**.
3. Watch the OLED and CH3 (or the meter on NRST (21)):

| Expect | Report |
|---|---|
| If the Serial Monitor turns DTR on: NRST stays low, the count stops and the USER LED goes dark while it is open; closing the Serial Monitor (or choosing another port) starts the program again from 0 | Which happened |
| In Wren, Ctrl+F5 while the Serial Monitor holds the port: Messages has a line beginning `Wren 24: Wren 24's kernel did not answer on` and naming the port (Wren cannot open it) | The message |

4. Close the Serial Monitor; Ctrl+F5 in Wren works again.

**Paste back:**

```
Step 7
7.1 log: (paste)
7.2 Messages: (Copy All)   count and LED blink: yes/no   bottom right: lit ____ dark ____
    second Ctrl+F5: (message)   250 ms: yes/no   OledThing.bas upload: ok/(message)
7.3 each row as expected? (which not, and what happened)
7.4 board's 00 pulse ____ µs   computer's 00 pulse ____ µs   room temperature ____ °C
7.5 pulses per Ctrl+F5 ____   NRST low ____ V for ____ ms   rise to 2.3 V in ____ ms
    Serial Monitor: held in reset / no effect   Wren's message: (paste)
```

---

## Step 8. The user LED on D7

**State:** as after step 7: Wren 24's kernel, Blink.bas running, shunt on **3V3**, USB in.

1. **F9** on the line `seen = INPUTS` and **F5**. It stops each half second; the USER LED is
   lit at one stop and dark at the next (the Variables' `lit` says which). At each stop, the
   meter on **D7 (8)**:

| lit | USER LED | D7 (8) | seen (Variables) |
|---|---|---|---|
| 1 | Lit | Under 0.15 V | 127 (7F) |
| 0 | Dark | Within 0.1 V of VCC | 255 (FF) |

2. Stop at a `lit` = 0 stop. The LED's current: meter on DC mA, red on D7 (8), black on GND.
   The LED lights while the meter is there (the meter pulls D7 low). Expect **0.2-0.4 mA**
   (the LED's 0.22 mA, plus the pull-up's). Take the meter off.
3. **F9** (breakpoint off), **Shift+F5**.
4. From outside: wire the Mega again (as 6.1; shunt still on 3V3, USB in). With Blink.bas
   running, type `7F`: the LED stays lit throughout, dark halves included. Type `FF`: it blinks
   again. Disconnect the Mega.
5. At 5 V: unplug USB, shunt on **5V**, plug USB in. The LED is visibly brighter; with the
   meter as in 2 (after F9 on `seen = INPUTS`, F5, at a `lit` = 0 stop): **0.35-0.7 mA**.
   Breakpoint off, Shift+F5. Unplug USB, park the shunt.

J3 stays uncut: cutting it takes the LED off D7 for good.

**Paste back:**

```
Step 8
lit 1: D7 ____ V seen ____   lit 0: D7 ____ V seen ____
LED current 3V3 ____ mA   5V ____ mA   from the Mega: lit/not
```

---

## Step 9. From a breadboard VCC, shunt off: 3.3 V and 5 V

**State:** Wren 24's kernel and Blink.bas, OLED fitted, **shunt parked (off)**, USB
unplugged, nothing else wired. Wren 24 on the breadboard.

Never put the shunt on while the bench supply feeds the board (open item 6).

### 9.1 3.3 V, USB unplugged

1. Bench supply **3.30 V, current limit 30 mA**, output off. + to VCC (24), − to GND
   (22), through the breadboard.
2. Output on.

| Measure | Expect | Stop if |
|---|---|---|
| Supply current | 5-20 mA (the chip at 16 MHz, the OLED, the LEDs), rising and falling a little with the USER LED | Over 25 mA, or current limit |
| Blink.bas | Counting, USER blinking | |
| RX (LED D4) | **Dark** (open item 17) | Lit steadily: report |
| 5V USB (20) | Under 0.3 V: VCC does not reach USB's side | Over 0.3 V |

### 9.2 3.3 V, USB in

1. Plug in USB (the shunt stays parked).

| Measure | Expect | Stop if |
|---|---|---|
| Supply voltage and current | As in 9.1, within 1 mA: USB feeds nothing into the rail | The current falls toward 0 or the voltage rises: USB is feeding the rail |
| 5V USB (20) | 4.75-5.25 V | |
| Device Manager | The COM port, as in step 3 | |

2. **Ctrl+F5** (an upload if you edit, or "already holds"), then **F9** on `count = count + 1`,
   **F5**: it stops. Breakpoint off, **Shift+F5**.
3. Unplug USB: the program runs on, from the rail.

### 9.3 5 V

1. Output off. Supply **5.00 V**, current limit 30 mA. Output on.
2. Repeat 9.1's table (current 5-25 mA), then 9.2 with USB in, then the bit-time read of 7.4
   (CH1 on D6 TX (7), its volts/div at 2 V and the trigger at 2.5 V): 77.4-79.0 µs.
3. Unplug USB. Output off.

**Paste back:**

```
Step 9
9.1 3.3 V: ____ mA  counting: yes/no  RX: dark/lit  5V USB ____ V
9.2 USB in: ____ V ____ mA  5V USB ____ V  Ctrl+F5, breakpoint: ok/(what)
9.3 5 V: ____ mA  RX: dark/lit  5V USB ____ V   USB in: ____ mA  breakpoint: ok   00 pulse ____ µs
```

---

## After bring-up

Each open item the script settles goes back into `Wren24.md` as its finding: 4 (step 6.4),
7 (7.4, 9.3), 8 (7.5), 9 (5.4, 5.5), 15 (5.4, 7.1), 17 (5.1, 6.3, 9.1). Open item 5 (5V USB (20))
stays a decision: the script shows only that VCC does not reach it. Open item 14 (no USB ESD
protection) has nothing to measure.
