// InputSource: an Arduino Mega 2560 driving Wren 24's eight inputs D0-D7, for its bring-up
// (docs/Wren24_BringUp.md, steps 6 and 8).
//
// The lines are driven open-drain: a 0 bit pulls its line low; a 1 bit lets it go, and the
// Wren kernel's pull-up takes it to Wren 24's own VCC. So the Mega never drives a line high,
// and Wren 24 may run at 3.3 V or 5 V. The Mega's 5V pin is not used.
//
// Wiring (Wren 24 on the breadboard; power the Mega from its USB before wiring, and keep it
// powered while it is wired, so its pins never sit unpowered against Wren 24's pull-ups):
//   A0-A7 (port F, one row of the header) -> Wren 24's D0-D7, DIP pins 1-8: A0 to pin 1
//                                            (D0) ... A7 to pin 8 (D7)
//   GND                                   -> Wren 24's GND, DIP pin 12
//
// Serial Monitor, 115200 baud, line ending "Newline". Type:
//   two hex digits (A5, 00, FF) and Enter   holds that byte on D0-D7
//   w and Enter                             walks: each line low in turn (FE, FD, FB ... 7F),
//                                           then all released (FF), all low (00), 2 s each,
//                                           round and round
//   s and Enter                             stops the walk, holding the byte it was on
// It starts with every line released (FF) and prints each byte it puts out.

const unsigned long StepMs = 2000;
const uint8_t Walk[] = { 0xFE, 0xFD, 0xFB, 0xF7, 0xEF, 0xDF, 0xBF, 0x7F, 0xFF, 0x00 };

uint8_t shown = 0xFF;
bool walking = false;
uint8_t walkAt = 0;
unsigned long lastStep = 0;
char line[8];
uint8_t length = 0;

// A 0 bit is an output, low; a 1 bit an input with no pull-up.
void Put(uint8_t v) {
  PORTF = 0x00;
  DDRF = (uint8_t)~v;
  shown = v;
  Serial.print("D7-D0 = ");
  if (v < 0x10) Serial.print('0');
  Serial.print(v, HEX);
  Serial.print("  (");
  for (int8_t bit = 7; bit >= 0; bit--) Serial.print((v >> bit) & 1 ? '1' : '0');
  Serial.println(")");
}

int8_t HexDigit(char c) {
  if (c >= '0' && c <= '9') return c - '0';
  if (c >= 'A' && c <= 'F') return c - 'A' + 10;
  if (c >= 'a' && c <= 'f') return c - 'a' + 10;
  return -1;
}

void Command() {
  if (length == 1 && (line[0] == 'w' || line[0] == 'W')) {
    walking = true;
    walkAt = 0;
    lastStep = millis();
    Serial.println("Walking, 2 s a step:");
    Put(Walk[walkAt]);
  } else if (length == 1 && (line[0] == 's' || line[0] == 'S')) {
    walking = false;
    Serial.println("Stopped.");
  } else if (length == 2 && HexDigit(line[0]) >= 0 && HexDigit(line[1]) >= 0) {
    walking = false;
    Put((uint8_t)((HexDigit(line[0]) << 4) | HexDigit(line[1])));
  } else if (length > 0) {
    Serial.println("Type two hex digits (such as A5), w to walk, or s to stop.");
  }
  length = 0;
}

void setup() {
  PORTF = 0x00;
  DDRF = 0x00;                          // every line let go
  Serial.begin(115200);
  Serial.println("InputSource: D0-D7 on A0-A7, open-drain. Two hex digits, w or s.");
  Put(0xFF);
}

void loop() {
  while (Serial.available() > 0) {
    char c = Serial.read();
    if (c == '\n' || c == '\r') Command();
    else if (length < sizeof(line)) line[length++] = c;
  }
  if (walking && millis() - lastStep >= StepMs) {
    lastStep += StepMs;
    walkAt = (walkAt + 1) % sizeof(Walk);
    Put(Walk[walkAt]);
  }
}
