; Wren VM: NEXT, the bottom of a FOR loop as one instruction (docs/Bytecode.md). On the
; OLED board and Wren 24 it sits in the font blocks, after the fonts.
;
; NEXT v, step, limit16, addr16 and NEXTL v, step, slot, addr16: v is a global's index,
; or with bit 7 set a local's; the variable steps by the signed byte step, then the loop
; goes back to addr while it is within the limit (at most limit for a step up, at least
; for a step down), a constant word or, for NEXTL, the local in slot.

op_next:
        ldw x,vip
        ldw y,x
        addw y,#4
        ldw tmp,y                   ; the address operand
        addw y,#2
        cpw y,vend
        jrugt next_slow             ; not all in the window
        ldw y,x
        ldw y,(2,y)                 ; the limit
        jra next_fast
op_nextl:
        ldw x,vip
        ldw y,x
        addw y,#3
        ldw tmp,y
        addw y,#2
        cpw y,vend
        jrugt next_slowl
        ld a,(2,x)                  ; the limit's slot
        sll a
        clrw y
        ld yl,a
        ldw buf+2,y
        ldw y,fp
        subw y,buf+2
        ldw y,(y)                   ; the limit
; X: v, then step, in flash; Y: the limit; tmp: the address operand's flash address.
next_fast:
        ldw tmp2,y
        ld a,(1,x)
        ld buf+5,a
        clr buf+4
        tnz a
        jrpl fast_up
        cpl buf+4                   ; buf+4: the step, signed
fast_up:
        ld a,(x)
        sll a                       ; 2 * index; carry: a local
        clrw x
        ld xl,a
        jrnc fast_global
        ldw buf+2,x
        ldw x,fp
        subw x,buf+2
        jra fast_have
fast_global:
        addw x,#VARS
fast_have:
        ldw y,x
        ldw x,(x)
        addw x,buf+4
        ldw (y),x                   ; the variable stepped
        btjt buf+4,#7,fast_down
        cpw x,tmp2
        jrsgt fast_out
        jra fast_back
fast_down:
        cpw x,tmp2
        jrslt fast_out
fast_back:
        ldw x,tmp
        ldw x,(x)
        call vm_goto
        jp vm_next
fast_out:
        ldw x,tmp
        addw x,#2
        ldw vip,x
        jp vm_next

; The operands run past the window: read them one by one.
next_slow:
        ld a,#1
        jra next_go
next_slowl:
        clr a
next_go:
        ld buf+6,a                  ; 1: the limit is a constant word
        call vm_fetch               ; v
        sll a                       ; 2 * index; carry: a local
        clrw x
        ld xl,a
        jrnc next_global
        ldw tmp,x
        ldw x,fp
        subw x,tmp
        jra next_have
next_global:
        addw x,#VARS
next_have:
        ldw tmp2,x                  ; the variable's address
        call vm_fetch               ; step
        clr buf+4
        tnz a
        jrpl next_up
        cpl buf+4
next_up:
        ld buf+5,a                  ; buf+4: the step, signed
        ldw x,tmp2
        ldw x,(x)
        addw x,buf+4
        ldw y,tmp2
        ldw (y),x                   ; the variable stepped
        pushw x
        tnz buf+6
        jreq next_slot
        call vm_fetch16             ; the limit
        jra next_limit
next_slot:
        call vm_local_address
        ldw x,(x)
next_limit:
        ldw tmp2,x
        popw x
        btjt buf+4,#7,next_down
        cpw x,tmp2
        jrsgt next_out
        jp op_jmpw
next_down:
        cpw x,tmp2
        jrslt next_out
        jp op_jmpw
next_out:
        jp skip_long
