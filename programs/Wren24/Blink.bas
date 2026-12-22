' Wren 24 bring-up, steps 7 and 8 (docs/Wren24_BringUp.md).
' Board: Wren 24, USB debugging, 6 inputs (LEDS is Wren 24's).
' Every half second count goes up by one and the user LED changes: lit on odd counts. The
' screen shows the count, and the inputs in hex at the bottom right (seen, read just
' after the LED changed). Under Wren 24's kernel D5 and D6 read 1, so with D0-D7 left
' open the inputs read FF while the LED is out and 7F while it is lit (LEDS 1 drives D7
' low).

DIM count
DIM lit
DIM seen

ON START
  seen = INPUTS
  Draw
END ON

ON EVERY 500
  count = count + 1
  lit = count AND 1
  LEDS lit
  seen = INPUTS
  Draw
END ON

SUB Draw
  CLS
  TEXT 0, 0, "COUNT"
  DEC 0, 10, count, NORMAL
  HEX 46, 24, seen, 2
  SHOW
END SUB
