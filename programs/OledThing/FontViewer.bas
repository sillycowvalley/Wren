' A font viewer: steps through the kernel's characters, 32 to 126, one at a time, so each
' glyph can be checked. At the top, the character in LARGE (the NORMAL font drawn twice the
' size, so each pixel is a 2 x 2 block), with its code in decimal on the left and in hex on
' the right. Below, a row of its neighbours in SMALL and a row in NORMAL, the character
' itself boxed in white in each. SMALL has no lowercase: from 96 up the kernel draws the
' character 32 below, and so does this row.
'
' Pull PD3 low to step forward and PD2 low to step back; each wraps round. Pull HEX (PA1)
' low to step forward on its own, once a second. Setting b0-b7 to a code from 32 to 126
' jumps straight to it.
'
' There is no way to name a character by its code in TEXT, so each row is the font as
' strings, drawn from far enough to the left that the character lands in its place; the
' kernel clips what falls off the screen. A string's "" is one ".

CONST FIRST = 32                ' the first and last characters in the font
CONST LAST = 126
CONST MIDDLE = 30               ' the x of the character's column in the rows below
CONST AUTOMS = 1000             ' ms on each character when stepping on its own

DIM code                        ' the character shown
DIM auto                        ' TRUE while HEX (PA1) is low
DIM waited                      ' ms on this character so far, when stepping on its own

ON START
  code = FIRST
  Draw
END ON

ON PRESS PD3
  Move 1
END ON

ON PRESS PD2
  Move -1
END ON

ON CHANGE
  IF VALUE >= FIRST AND VALUE <= LAST THEN
    code = VALUE
    Draw
  END IF
END ON

ON PINS
  IF auto <> (PIN(PA1) = 0) THEN
    auto = PIN(PA1) = 0
    waited = 0
    Draw
  END IF
END ON

ON EVERY 100 MS
  IF auto THEN
    waited = waited + 100
    IF waited >= AUTOMS THEN Move 1
  END IF
END ON

' Moves on by d characters, wrapping round at either end.
SUB Move(d)
  code = code + d
  IF code > LAST THEN code = FIRST
  IF code < FIRST THEN code = LAST
  waited = 0
  Draw
END SUB

SUB Draw
  CLS
  ' The character in LARGE, in a 12 x 16 cell at x = 27: the rest of the string spills
  ' across the top 16 rows, so those are cleared on either side of it.
  Row 27, 0, 12, LARGE
  FILL 0, 0, 27, 16, 0
  FILL 39, 0, 25, 16, 0
  IF code < 100 THEN
    DEC 12, 2, code, NORMAL
  ELSE
    DEC 6, 2, code, NORMAL
  END IF
  TEXT 41, 2, "$", NORMAL
  HEX 47, 2, code, 2, NORMAL
  IF auto THEN TEXT 0, 10, "AUTO", SMALL
  ' The neighbours: SMALL (4 x 6 cells) and NORMAL (6 x 8 cells), the character inverted.
  Row MIDDLE + 1, 17, 4, SMALL
  INVERT MIDDLE, 16, 5, 7
  Row MIDDLE, 24, 6, NORMAL
  INVERT MIDDLE - 1, 23, 7, 9
  SHOW
END SUB

' The font, characters 32 to 126, drawn so that the character shown has its cell at x, y.
' Each character is pitch pixels across in this font. The font is in six strings of 16
' (the last of 15), and only those within 8 characters of the one shown are drawn: no row
' shows more, and drawing all six, clipped, would take three times as long.
SUB Row(x, y, pitch, f)
  DIM left
  left = x - pitch * (code - FIRST)          ' where character 32 goes
  IF code <= 55 THEN TEXT left, y, " !""#$%&'()*+,-./", f
  IF code >= 40 AND code <= 71 THEN TEXT left + 16 * pitch, y, "0123456789:;<=>?", f
  IF code >= 56 AND code <= 87 THEN TEXT left + 32 * pitch, y, "@ABCDEFGHIJKLMNO", f
  IF code >= 72 AND code <= 103 THEN TEXT left + 48 * pitch, y, "PQRSTUVWXYZ[\]^_", f
  IF code >= 88 AND code <= 119 THEN TEXT left + 64 * pitch, y, "`abcdefghijklmno", f
  IF code >= 104 THEN TEXT left + 80 * pitch, y, "pqrstuvwxyz{|}~", f
END SUB
