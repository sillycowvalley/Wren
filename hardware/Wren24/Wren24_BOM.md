# Wren 24: parts

The parts key for Wren 24. The board's silk carries the pin names, the header names and
the designators that fit; the values of the JLC-placed parts are here, not on the silk
(`docs/Wren24.md`, Silk). The designators are the capture's (`Wren24.ttlproj`).

Every LCSC number is TTLSim's export of the capture, checked against its JLC part page on
2026-12-07. "JLC stock" is that day's figure: check it again on the day of an order.

## Placed by JLC (top side)

| Designator | Value or role | Package | LCSC | Class | JLC stock |
|---|---|---|---|---|---|
| U1 | STM8S103F3P6TR, the microcontroller | TSSOP-20 | C92081 | Extended | 863 |
| U2 | CH343P, USB to serial | QFN-16 3x3 | C2846043 | Extended | 15,003 |
| U3 | XC6206P332MR, 3.3 V regulator | SOT-23 | C5446 | Basic | 663,469 |
| J1 | USB-C receptacle, TYPE-C-31-M-12 | SMD | C165948 | Extended | 326,851 |
| D1 | B5819W Schottky (VBUS to J2's 5V) | SOD-123 | C8598 | Basic | 1,659,659 |
| D2 | 1N4148W (DTR to NRST) | SOD-123 | C81598 | Basic | 3,111,823 |
| D3 | Green LED, PWR | 0805 | C2297 | Basic | 3,483,384 |
| D4, D5 | Yellow LEDs, RX and TX | 0805 | C2296 | Basic | 617,339 |
| D6 | Red LED, USER (on D7) | 0805 | C84256 | Basic | 2,576,431 |
| R1, R2 | 5.1 kΩ, CC1 and CC2 to GND | 0805 | C27834 | Basic | 2,677,357 |
| R3, R4 | 1 kΩ, U2's TXD and RXD to RX and TX | 0805 | C17513 | Basic | 33,386,698 |
| R5 | 4.7 kΩ, PWR LED | 0805 | C17673 | Basic | 4,946,828 |
| R6, R7 | 2.2 kΩ, RX and TX LEDs | 0805 | C17520 | Basic | 2,350,669 |
| R8 | 6.8 kΩ, USER LED | 0805 | C17772 | Basic | 332,157 |
| C1 | 1 µF, U1's VCAP | 0805 | C28323 | Basic | 2,847,965 |
| C2 | 100 nF, NRST | 0805 | C49678 | Basic | 13,404,606 |
| C3 | 100 nF, U1's VDD | 0805 | C49678 | Basic | (above) |
| C4 | 100 nF, U2's VDD5 | 0805 | C49678 | Basic | (above) |
| C5 | 100 nF, U2's V3 | 0805 | C49678 | Basic | (above) |
| C6 | 100 nF, U2's VIO | 0805 | C49678 | Basic | (above) |
| C7 | 1 µF, U3's input | 0805 | C28323 | Basic | (above) |
| C8 | 1 µF, U3's output | 0805 | C28323 | Basic | (above) |
| C9 | 10 µF, bulk on VCC | 0805 | C15850 | Basic | 7,345,624 |

27 parts on 17 BOM lines, 3 of them Extended (U1, U2, J1). The STM8's fallback is C55961
(STM8S103F3P6, cut tape, 778 at JLC); its Value `STM8S103F3P6` in the capture picks it.

## Fitted by Michael (through-hole)

| Designator | Part | Silk |
|---|---|---|
| H1 | 1x12 male header, 2.54 mm, turned (round) pins: DIP pins 1-12 | `H1  PINS 1-12`, pin names |
| H2 | 1x12 male header, turned pins: DIP pins 24-13 | `H2  PINS 24-13`, pin names |
| H3 or H4 | 1x4 female socket, 2.54 mm, for the OLED module, in the one row its module matches | `H3  A` (pin 1 GND), `H4  B` (pin 1 VCC) |
| J2 | 1x3 male header and a shunt: the USB supply | `J2  USB SUPPLY`, ends `5V` and `3V3` |

## On the board, no part

| Designator | What it is | Silk |
|---|---|---|
| J3 | Cut-trace jumper: cut it to take the USER LED off D7 | `J3  LED CUT` |
