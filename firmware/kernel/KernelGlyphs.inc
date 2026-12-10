; The kernel's own glyphs: "Wren" in NORMAL, for its start screen, run-length coded as a
; program's glyph section is (docs/Bytecode.md). Written by KernelGlyphsTests from
; art/Glyphs/Normal.txt: when one of these glyphs changes, that test fails and writes this
; file as it should be.
kernel_glyphs:
        dc.b $02,$04,$57,$09,$0F,$99,$29,$28,$39,$3B,$2B,$21,$F9,$65,$18,$55
        dc.b $67,$43,$15,$32,$22,$12,$32,$22,$12,$32,$22,$12,$32,$22,$12,$33
        dc.b $12,$12,$45,$12,$54,$11,$10,$6E,$0A,$39,$39,$42,$92,$A2,$A2,$A2
        dc.b $A3,$A8,$57,$72,$0B,$39,$39,$42,$92,$A2,$A2,$A2,$A3,$A2,$B1,$60
        dc.b $00
