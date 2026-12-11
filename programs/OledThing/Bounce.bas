' A ball bounces round the screen.
DIM x, y, dx, dy

ON START
  x = 10
  y = 5
  dx = 1
  dy = 1
END ON

ON EVERY 20 MS
  CLS
  BOX 0, 0, 64, 32
  FILL x, y, 3, 3
  SHOW
  x = x + dx
  y = y + dy
  IF x <= 1 OR x >= 60 THEN dx = -dx
  IF y <= 1 OR y >= 28 THEN dy = -dy
END ON
