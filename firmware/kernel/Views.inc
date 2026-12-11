; Wren graphics: BITS and BAR. On the OLED board and Wren 24 they sit in the font blocks,
; after the fonts.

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
