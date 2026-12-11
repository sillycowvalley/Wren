; Wren VM: NEXT, the bottom of a FOR loop as one instruction (docs/Bytecode.md). On the
; OLED board and Wren 24 it sits in the font blocks, after the fonts.
;
; NEXT v, step, limit16, addr16 and NEXTL v, step, slot, addr16: v is a global's index,
; or with bit 7 set a local's; the variable steps by the signed byte step, then the loop
; goes back to addr while it is within the limit (at most limit for a step up, at least
; for a step down), a constant word or, for NEXTL, the local in slot.

op_next:
        ld a,#6
        jra next_read
op_nextl:
        ld a,#5
next_read:
        ld args+11,a                ; the operands' length, which also tells the two apart
        clrw x
        ld xl,a
        addw x,vip
        cpw x,vend
        jrule next_copy
        call vm_fetch_args          ; not all in the window: a byte at a time
        jra next_have
next_copy:
        ldw y,vip
        ldw vip,x                   ; past the operands
        ldw x,y
        ldw x,(x)
        ldw args,x                  ; args: v, step, then the limit or its slot, the address
        ldw x,y
        ldw x,(2,x)
        ldw args+2,x
        ldw x,y
        ldw x,(4,x)
        ldw args+4,x
next_have:
        ld a,args+11
        cp a,#6
        jreq next_step
        ldw x,args+3                ; NEXTL: the address
        ldw args+4,x
        ld a,args+2                 ; and the limit from its local
        sll a
        clrw x
        ld xl,a
        ldw tmp,x
        ldw x,fp
        subw x,tmp
        ldw x,(x)
        ldw args+2,x
next_step:
        ld a,args                   ; v
        sll a                       ; 2 * index; carry: a local
        clrw x
        ld xl,a
        jrnc next_global
        ldw tmp,x
        ldw x,fp
        subw x,tmp
        jra next_var
next_global:
        addw x,#VARS
next_var:
        ldw tmp2,x                  ; the variable's address
        clr tmp
        ld a,args+1
        jrpl next_up
        cpl tmp
next_up:
        ld tmp+1,a                  ; tmp: the step, signed
        ldw x,(x)
        addw x,tmp
        ldw y,tmp2
        ldw (y),x                   ; the variable stepped
        tnz args+1
        jrmi next_down
        cpw x,args+2
        jrsgt next_out
        jra next_back
next_down:
        cpw x,args+2
        jrslt next_out
next_back:
        ldw x,args+4
        call vm_goto
next_out:
        jp vm_next
