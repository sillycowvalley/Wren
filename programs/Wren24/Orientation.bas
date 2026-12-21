' Wren 24 bring-up, step 5 (docs/Wren24_BringUp.md): which way up the OLED shows.
' Board: Wren 24, 8 inputs, or Wren 24, USB debugging.
' A frame round the whole 64 x 32 screen, an arrow into the top-left corner with TOP
' beside it, and the inputs in hex at the bottom right. Shown the right way up, TOP reads
' left to right along the top edge and the arrow points up and to the left.

ON START
  CLS
  BOX 0, 0, 64, 32
  LINE 2, 2, 10, 10
  LINE 2, 2, 7, 2
  LINE 2, 2, 2, 7
  TEXT 14, 3, "TOP"
  SHOW
END ON

ON CHANGE
  FILL 40, 20, 22, 10, 0
  HEX 46, 22, VALUE, 2
  SHOW
END ON
