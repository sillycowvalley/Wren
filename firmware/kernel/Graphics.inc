; Wren graphics: the 64x32 frame buffer, shapes, text and number views.
;
; FB holds 4 pages of 64 columns, as the SSD1315 does: byte FB + page*64 + x,
; bit y&7. Coordinates are signed 16-bit and everything is clipped to the panel.
; gcol: 0 clear, 1 set, 2 invert.

PANEL_W     equ 64
PANEL_H     equ 32

; Clears the frame buffer.
gfx_cls:
        ldw x,#FB
cls_loop:
        clr (x)
        incw x
        cpw x,#FB+256
        jrne cls_loop
        ret

; Plots gx, gy (already on the panel) in gcol.
plot8:
        ld a,gy
        srl a
        srl a
        srl a                       ; page
        clrw x
        ld xl,a
        ld a,#64
        mul x,a
        ld a,xl
        or a,gx
        ld xl,a                     ; page*64 + x
        ld a,gy
        and a,#7
        clrw y
        ld yl,a
        ld a,(bit_masks,y)
        ld gmask,a
        ld a,gcol
        jreq plot_clear
        cp a,#1
        jreq plot_set
        ld a,(FB,x)
        xor a,gmask
        ld (FB,x),a
        ret
plot_set:
        ld a,(FB,x)
        or a,gmask
        ld (FB,x),a
        ret
plot_clear:
        ld a,gmask
        cpl a
        and a,(FB,x)
        ld (FB,x),a
        ret

; Plots X, Y (signed) in gcol, if on the panel.
plot16:
        cpw x,#PANEL_W
        jruge plot16_off            ; also catches negative
        cpw y,#PANEL_H
        jruge plot16_off
        ld a,xl
        ld gx,a
        ld a,yl
        ld gy,a
        call plot8
plot16_off:
        ret

; Clips rx, ry, rw, rh to the panel: cx0..cx1-1, cy0..cy1-1. Carry set when nothing is left.
clip_rect:
        ldw x,rx
        tnzw x
        jrpl clip_x0
        clrw x
clip_x0:
        cpw x,#PANEL_W
        jrsge clip_empty
        ld a,xl
        ld cx0,a
        ldw x,rx
        addw x,rw
        cpw x,#PANEL_W
        jrsle clip_x1
        ldw x,#PANEL_W
clip_x1:
        cpw x,#1
        jrslt clip_empty
        ld a,xl
        ld cx1,a
        cp a,cx0
        jrule clip_empty
        ldw x,ry
        tnzw x
        jrpl clip_y0
        clrw x
clip_y0:
        cpw x,#PANEL_H
        jrsge clip_empty
        ld a,xl
        ld cy0,a
        ldw x,ry
        addw x,rh
        cpw x,#PANEL_H
        jrsle clip_y1
        ldw x,#PANEL_H
clip_y1:
        cpw x,#1
        jrslt clip_empty
        ld a,xl
        ld cy1,a
        cp a,cy0
        jrule clip_empty
        rcf
        ret
clip_empty:
        scf
        ret

; Fills rx, ry, rw, rh in gcol, a page at a time: in each page the rows it covers are one
; mask, applied to each column's byte. Uses gx, gy, gmask, X and Y.
fill16:
        call clip_rect
        jrc fill16_done
        ld a,cy0
fill_band:
        ld gy,a                     ; the band's first row
        or a,#7
        inc a                       ; the next page's first row
        cp a,cy1
        jrule fill_end
        ld a,cy1
fill_end:
        ld gx,a                     ; the band's end
        sub a,gy                    ; its rows, 1-8
        clr gmask
fill_ones:
        scf
        rlc gmask
        dec a
        jrne fill_ones
        ld a,gy
        and a,#7
fill_shift:
        jreq fill_masked
        sll gmask
        dec a
        jra fill_shift
fill_masked:
        ld a,gy
        and a,#$F8                  ; page * 8
        clrw x
        ld xl,a
        sllw x
        sllw x
        sllw x                      ; page * 64
        ld a,xl
        or a,cx0
        ld xl,a                     ; X: the first column's byte in FB
        ld a,cx1
        sub a,cx0
        clrw y
        ld yl,a                     ; columns
        ld a,gcol
        jreq fill_clear
        dec a
        jreq fill_set
fill_invert:
        ld a,(FB,x)
        xor a,gmask
        ld (FB,x),a
        incw x
        decw y
        jrne fill_invert
        jra fill_next
fill_set:
        ld a,(FB,x)
        or a,gmask
        ld (FB,x),a
        incw x
        decw y
        jrne fill_set
        jra fill_next
fill_clear:
        cpl gmask
fill_clear_loop:
        ld a,(FB,x)
        and a,gmask
        ld (FB,x),a
        incw x
        decw y
        jrne fill_clear_loop
fill_next:
        ld a,gx
        cp a,cy1
        jrult fill_band
fill16_done:
        ret

; Draws the outline of rx, ry, rw, rh in gcol. Keeps rx, ry, rw, rh.
box16:
        ldw x,rw
        cpw x,#1
        jrslt box_done
        ldw x,rh
        cpw x,#1
        jrslt box_done
        pushw x                     ; h
        ldw x,ry
        pushw x                     ; y
        ldw x,#1
        ldw rh,x
        call fill16                 ; top
        ldw x,(1,sp)
        addw x,(3,sp)
        decw x
        ldw ry,x
        call fill16                 ; bottom
        popw x
        ldw ry,x
        popw x
        ldw rh,x
        ldw x,rw
        pushw x                     ; w
        ldw x,rx
        pushw x                     ; x
        ldw x,#1
        ldw rw,x
        call fill16                 ; left
        ldw x,(1,sp)
        addw x,(3,sp)
        decw x
        ldw rx,x
        call fill16                 ; right
        popw x
        ldw rx,x
        popw x
        ldw rw,x
box_done:
        ret

; Line from (a0, a1) to (a2, a3) in gcol (Bresenham).
line16:
        ldw x,args
        ldw lx0,x
        ldw x,args+2
        ldw ly0,x
        ; ldx = |x2 - x1|, lsx = direction
        mov lsx,#1
        ldw x,args+4
        subw x,args
        jrpl line_dx
        negw x
        mov lsx,#$FF
line_dx:
        ldw ldx,x
        ; ldy = -|y2 - y1|, lsy = direction
        mov lsy,#1
        ldw x,args+6
        subw x,args+2
        jrpl line_dy
        negw x
        mov lsy,#$FF
line_dy:
        negw x
        ldw ldy,x
        ; err = dx + dy
        ldw x,ldx
        addw x,ldy
        ldw lerr,x
line_loop:
        ldw x,lx0
        ldw y,ly0
        call plot16
        ldw x,lx0
        cpw x,args+4
        jrne line_step
        ldw x,ly0
        cpw x,args+6
        jreq line_done
line_step:
        ldw x,lerr
        sllw x
        ldw le2,x
        ; if e2 >= dy: err += dy, x += sx
        cpw x,ldy
        jrslt line_no_x
        ldw x,lerr
        addw x,ldy
        ldw lerr,x
        ldw x,lx0
        tnz lsx
        jrmi line_x_back
        incw x
        jra line_x_set
line_x_back:
        decw x
line_x_set:
        ldw lx0,x
line_no_x:
        ; if e2 <= dx: err += dx, y += sy
        ldw x,le2
        cpw x,ldx
        jrsgt line_loop
        ldw x,lerr
        addw x,ldx
        ldw lerr,x
        ldw x,ly0
        tnz lsy
        jrmi line_y_back
        incw x
        jra line_y_set
line_y_back:
        decw x
line_y_set:
        ldw ly0,x
        jra line_loop
line_done:
        ret

; ---- Text ----

; Font A: 0 TINY, 1 SMALL, 2 NORMAL, 3 LARGE (4-7 are LARGE too). NORMAL and LARGE draw
; the program's own glyphs where it carries them (glyph_draw), else SMALL scaled: 2x for
; NORMAL, 3x across and 4x down for LARGE.
set_font:
        and a,#7
        cp a,#3
        jrule font_known
        ld a,#3
font_known:
        ld tfont,a
        jrne font_5x7
        ldw x,#FontSmall
        ldw ttable,x
        mov tcols,#3
        mov trows,#6
        mov tpitch,#4
        mov tsx,#1
        mov tsy,#1
        ret
font_5x7:
        ldw x,#FontNormal
        ldw ttable,x
        mov tcols,#5
        mov trows,#8
        mov tpitch,#6
        cp a,#2
        jreq font_x2
        jrugt font_x3
        mov tsx,#1
        mov tsy,#1
        ret
font_x2:
        mov tsx,#2
        mov tsy,#2
        ret
font_x3:
        mov tsx,#3
        mov tsy,#4
        ret

; Draws character A at tx, ty in the current font, clearing its cell, and moves tx on.
text_char:
        cp a,#32
        jrult char_unknown
        cp a,#127
        jrult char_known
char_unknown:
        ld a,#'?'
char_known:
        ld tglyph,a                 ; the character, while glyph_draw looks for it
        ld a,tfont
        cp a,#2
        ld a,tglyph
        jrult char_scaled
        call glyph_draw
        jrc char_carried
        ret                         ; drawn from the program's glyph
char_carried:
        ld a,tglyph
char_scaled:
        tnz tfont
        jrne char_table
        cp a,#96
        jrult char_table
        sub a,#32                   ; TINY has no lowercase: a-z as A-Z
char_table:
        sub a,#32
        clrw x
        ld xl,a
        ld a,tcols
        mul x,a
        addw x,ttable
        ldw tglyph,x
        clr tcol
char_col:
        ; the column's bits, or 0 past the glyph
        clr tbits
        ld a,tcol
        cp a,tcols
        jruge char_bits
        clrw x
        ld xl,a
        addw x,tglyph
        ld a,(x)
        ld tbits,a
char_bits:
        ; rx = tx + col*sx, rw = sx
        clrw x
        ld a,tcol
        ld xl,a
        ld a,tsx
        mul x,a
        addw x,tx
        ldw rx,x
        clrw x
        ld a,tsx
        ld xl,a
        ldw rw,x
        ldw x,ty                    ; the column's cell cleared
        ldw ry,x
        clrw x
        ld a,trows
        ld xl,a
        ld a,tsy
        mul x,a
        ldw rh,x
        clr gcol
        call fill16
        clr trow
char_run:                           ; then each run of lit pixels filled
        tnz tbits
        jreq char_next
        srl tbits
        jrc char_lit
        inc trow
        jra char_run
char_lit:
        ld a,#1
char_len:
        srl tbits
        jrnc char_fill
        inc a
        jra char_len
char_fill:
        push a                      ; the run's length
        clrw x
        ld a,trow
        ld xl,a
        ld a,tsy
        mul x,a
        addw x,ty
        ldw ry,x                    ; ry = ty + row * sy
        ld a,(1,sp)
        clrw x
        ld xl,a
        ld a,tsy
        mul x,a
        ldw rh,x                    ; rh = length * sy
        mov gcol,#1
        call fill16
        pop a
        inc a                       ; the run and the unlit row after it
        add a,trow
        ld trow,a
        jra char_run
char_next:
        inc tcol
        ld a,tcol
        cp a,tpitch
        jrne char_col
        ; tx += pitch * sx
        clrw x
        ld a,tpitch
        ld xl,a
        ld a,tsx
        mul x,a
        addw x,tx
        ldw tx,x
char_done:
        ret

; ---- Glyphs carried by the program ----
; Program offset 3-4: the glyph section's address, 0 for none (docs/Bytecode.md). The
; section: for each size, its font (2 NORMAL, 3 LARGE) and count, then for each glyph its
; character, its length (bit 7: it reaches below the baseline) and its run-length data; a
; font of 0 ends it. The data covers the glyph's ink at the top left of its cell: 10 x 12
; in 12 x 16 for NORMAL and 15 x 24 in 18 x 32 for LARGE, or the cell's whole height when
; bit 7 is set. Columns left to right, each top to bottom, as lengths of dark and lit runs
; in turn, a nibble each, high nibble first; 15 adds 15 and goes on. The cell is cleared
; first. With no program loaded, the kernel's own glyphs (KernelGlyphs.inc) are used.
; Text never draws lines, so these share the line-drawing bytes.
g_ptr       equ $69
g_half      equ $6B
g_byte      equ $6C
g_col       equ $6D
g_row       equ $6E
g_n         equ $6F
g_c         equ $70
g_w         equ $71
g_h         equ $72
g_font      equ $73
g_left      equ $74
g_char      equ $75
g_src       equ $76         ; 0: the glyphs are the program's; else the kernel's own

; Draws character A from the program's glyphs; carry set if it carries none.
glyph_draw:
        ld g_char,a
        ldw x,tmp2
        pushw x                     ; read_program uses tmp2
        clr g_src
        ldw x,prog_len
        cpw x,#5
        jruge gd_program
        cpl g_src                   ; no program: the kernel's own screens
        ldw x,#kernel_glyphs
        jra gd_size
gd_program:
        ldw x,#3
        call gread
        push a
        call gread
        ld xl,a
        pop a
        ld xh,a
        tnzw x
        jreq gd_none
gd_size:
        call gread
        tnz a
        jreq gd_none
        ld g_font,a
        call gread
        ld g_left,a
gd_glyph:
        tnz g_left
        jreq gd_size
        dec g_left
        call gread
        ld g_col,a                  ; code
        call gread
        ld g_w,a                    ; length; bit 7: below the baseline
        ld a,g_font
        cp a,tfont
        jrne gd_skip
        ld a,g_col
        cp a,g_char
        jreq gd_found
gd_skip:
        ldw g_ptr,x
        clrw x
        ld a,g_w
        and a,#$7F
        ld xl,a
        addw x,g_ptr
        jra gd_glyph
gd_none:
        popw x
        ldw tmp2,x
        scf
        ret
gd_found:
        ldw g_ptr,x
        mov g_byte,g_w              ; bit 7 kept until the first nibble is read
        clr g_half
        ldw y,#$0C10                ; NORMAL: a 12 x 16 cell, its ink 10 x 12 at the top left
        ldw x,#$0A0C
        ld a,tfont
        cp a,#2
        jreq gd_cell
        ldw y,#$1220                ; LARGE: 18 x 32, ink 15 x 24
        ldw x,#$0F18
gd_cell:
        ldw g_w,x                   ; g_w, g_h: the ink
        tnz g_byte
        jrpl gd_short
        ld a,yl                     ; below the baseline: the cell's whole height
        ld g_h,a
gd_short:
        ld a,yh
        ld g_font,a                 ; the cell's width, for the pitch
        clrw x                      ; clear the cell
        ld xl,a
        ldw rw,x
        ld a,yl
        ld xl,a
        ldw rh,x
        ldw x,tx
        ldw rx,x
        ldw x,ty
        ldw ry,x
        clr gcol
        call fill16
        clr g_col
        clr g_row
        clr g_c
gd_run:
        clr g_n
gd_len:
        call gnib
        push a
        add a,g_n
        ld g_n,a
        pop a
        cp a,#15
        jreq gd_len
gd_piece:
        tnz g_n
        jreq gd_next
        ld a,g_h                    ; k = min(n, rows left in the column)
        sub a,g_row
        cp a,g_n
        jrule gd_k
        ld a,g_n
gd_k:
        push a
        clrw x
        ld xl,a
        ldw rh,x
        ld a,g_n
        sub a,(1,sp)
        ld g_n,a
        clrw x
        ld a,g_col
        ld xl,a
        addw x,tx
        ldw rx,x
        clrw x
        ld a,g_row
        ld xl,a
        addw x,ty
        ldw ry,x
        clrw x
        incw x
        ldw rw,x
        mov gcol,g_c
        tnz g_c
        jreq gd_dark                ; dark runs are already clear
        call fill16
gd_dark:
        pop a
        add a,g_row
        ld g_row,a
        cp a,g_h
        jrne gd_piece
        clr g_row
        inc g_col
        ld a,g_col
        cp a,g_w
        jrne gd_piece
        clrw x                      ; the cell is done: tx += its width
        ld a,g_font
        ld xl,a
        addw x,tx
        ldw tx,x
        popw x
        ldw tmp2,x
        rcf
        ret
gd_next:
        ld a,g_c
        xor a,#1
        ld g_c,a
        jra gd_run

; A = the program byte at X; X moves on.
gread:
        call gbyte
        incw x
        ret

; A = the glyph byte at X: the program's, or the kernel's own.
gbyte:
        tnz g_src
        jreq read_program_jump
        ld a,(x)
        ret
read_program_jump:
        jp read_program

; A = the next nibble of the glyph data.
gnib:
        ldw x,g_ptr
        tnz g_half
        jrne gnib_low
        call gbyte
        ld g_byte,a
        swap a
        and a,#$0F
        cpl g_half
        ret
gnib_low:
        clr g_half
        incw x
        ldw g_ptr,x
        ld a,g_byte
        and a,#$0F
        ret

; Draws the counted string at tmp2 (length, then characters) at tx, ty in font A.
kernel_text:
        call set_font
        ldw x,tmp2
        ld a,(x)
        ld buf+6,a
kernel_text_loop:
        tnz buf+6
        jreq kernel_text_done
        ldw x,tmp2
        incw x
        ldw tmp2,x
        ld a,(x)
        call text_char
        dec buf+6
        jra kernel_text_loop
kernel_text_done:
        ret

; Draws the value in a2 (args+4) as A hex digits (1-4).
text_hex:
        cp a,#1
        jrsge hex_min
        ld a,#1
hex_min:
        cp a,#4
        jrsle hex_max
        ld a,#4
hex_max:
        ld buf+6,a
        ldw x,args+4
        ldw tmp2,x
        ; fill buf from the right
        ld a,buf+6
        ld buf+5,a
hex_fill:
        ld a,tmp2+1
        and a,#$0F
        cp a,#10
        jrult hex_digit
        add a,#'A'-10
        jra hex_put
hex_digit:
        add a,#'0'
hex_put:
        dec buf+5
        clrw x
        push a
        ld a,buf+5
        ld xl,a
        pop a
        ld (buf,x),a
        ldw x,tmp2
        srlw x
        srlw x
        srlw x
        srlw x
        ldw tmp2,x
        tnz buf+5
        jrne hex_fill
        ; draw buf[0..digits-1]
        clr buf+5
hex_draw:
        clrw x
        ld a,buf+5
        ld xl,a
        ld a,(buf,x)
        call text_char
        inc buf+5
        ld a,buf+5
        cp a,buf+6
        jrne hex_draw
        ret

; Draws the value in a2 (args+4) in signed decimal.
text_dec:
        ldw x,args+4
        tnzw x
        jrpl dec_positive
        negw x
        pushw x
        ld a,#'-'
        call text_char
        popw x
dec_positive:
        clr buf+6                   ; digits
dec_fill:
        ldw y,#10
        divw x,y
        ld a,yl
        add a,#'0'
        push a
        inc buf+6
        tnzw x
        jrne dec_fill
dec_draw:
        pop a
        call text_char
        dec buf+6
        jrne dec_draw
        ret

; Draws the low A bits (1-16) of a2 (args+4) in binary.
text_bin:
        cp a,#1
        jrsge bin_min
        ld a,#1
bin_min:
        cp a,#16
        jrsle bin_max
        ld a,#16
bin_max:
        ld buf+6,a
        ; shift the value left so the first bit to draw is bit 15
        ldw x,args+4
        ld a,#16
        sub a,buf+6
bin_align:
        jreq bin_start
        sllw x
        dec a
        jra bin_align
bin_start:
        ldw tmp2,x
bin_loop:
        ldw x,tmp2
        sllw x                      ; next bit into carry
        ldw tmp2,x                  ; (LDW and LD keep the carry)
        ld a,#'0'
        jrnc bin_put
        inc a
bin_put:
        call text_char
        dec buf+6
        jrne bin_loop
        ret

; ---- Views ----

; BITS x, y, w, h, v (a0-a4): eight cells, b7 on the left, filled for 1, outlined for 0.
bits_view:
        ; cell width = w / 8
        ldw x,args+4
        sraw x
        sraw x
        sraw x
        ldw buf,x                   ; cell pitch
        decw x
        ldw rw,x                    ; cell width (1 pixel gap)
        cpw x,#1
        jrslt bits_done
        ldw x,args+6
        ldw rh,x
        ldw x,args+2
        ldw ry,x
        ldw x,args
        ldw rx,x
        ld a,#$80
        ld buf+6,a                  ; bit mask
bits_loop:
        mov gcol,#0                 ; clear the cell first
        call fill16
        mov gcol,#1
        ld a,args+9
        and a,buf+6
        jreq bits_empty
        call fill16
        jra bits_next
bits_empty:
        call box16
bits_next:
        ldw x,rx
        addw x,buf
        ldw rx,x
        srl buf+6
        jrne bits_loop
bits_done:
        ret

; BAR x, y, w, h, v, max (a0-a5): an outline filled in proportion to v / max.
bar_view:
        call args_to_rect
        mov gcol,#1
        call box16
        ; clear the inside
        ldw x,rx
        incw x
        ldw rx,x
        ldw x,ry
        incw x
        ldw ry,x
        ldw x,rw
        subw x,#2
        jrsle bar_done
        ldw rw,x
        ldw buf+2,x                 ; inside width
        ldw x,rh
        subw x,#2
        jrsle bar_done
        ldw rh,x
        mov gcol,#0
        call fill16
        ; filled width = inside * v / max, v clamped to 0..max
        ldw x,args+10
        cpw x,#1
        jrslt bar_done              ; max <= 0
        ldw x,args+8
        cpw x,#1
        jrslt bar_done              ; v <= 0
        cpw x,args+10
        jrsle bar_v_ok
        ldw x,args+10
bar_v_ok:
        ldw tmp2,x
        ldw x,buf+2
        call mul16
        ldw y,args+10
        divw x,y                    ; both positive
        ldw rw,x
        mov gcol,#1
        call fill16
bar_done:
        ret
