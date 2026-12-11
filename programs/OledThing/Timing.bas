' Times a BASIC loop and SHOW, in milliseconds. Run it on the Thing and in the emulator
' and compare: the emulator should show the same numbers.
DIM i, s, t0, a, b, c

ON START
  CLS
  TEXT 0, 0, "Timing...", TINY
  SHOW
  t0 = MILLIS
  FOR i = 1 TO 1000
    s = s + i
  NEXT
  a = MILLIS - t0
  t0 = MILLIS
  FOR i = 1 TO 20
    SHOW
  NEXT
  b = MILLIS - t0
  t0 = MILLIS
  FOR i = 1 TO 20
    CLS
    BOX 0, 0, 64, 32
    LINE 0, 0, 63, 31
    TEXT 2, 2, "WREN", SMALL
  NEXT
  c = MILLIS - t0
  CLS
  TEXT 0, 0, "LOOP", TINY
  DEC 32, 0, a, TINY
  TEXT 0, 8, "SHOW", TINY
  DEC 32, 8, b, TINY
  TEXT 0, 16, "DRAW", TINY
  DEC 32, 16, c, TINY
  SHOW
END ON
