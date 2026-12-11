; Wren VM: runs a handler's bytecode. See docs/Bytecode.md.
;
; The values are on the CPU's own stack: SP points below the top value, so the top value
; is at (1,SP) and the one under it at (3,SP). The call stack grows down from CSTACK_TOP,
; 4 bytes a frame: return address, frame pointer. Each instruction's routine is reached
; by JP from vm_next and goes back there by JP when it is done; with no return address
; on the stack, it pops and pushes values directly. A subroutine it calls has its own
; return address on top while it runs, so only pop_args reaches past one.
;
; Nothing checks each push and pop: the compiler keeps every routine's expressions to
; MAX_EXPR values and never leaves the stack short, and ENTER checks that a routine's
; locals and MAX_EXPR values still leave the interrupts and the services their room.

FAULT_FULL      equ 1
FAULT_EMPTY     equ 2
FAULT_CALLS     equ 3
FAULT_INDEX     equ 4
FAULT_DIVIDE    equ 5
FAULT_OPCODE    equ 6
FAULT_JUMP      equ 7

MAX_EXPR        equ 16          ; values an expression may stack in a routine (the compiler holds to it)
KERNEL_ROOM     equ 64          ; bytes below the values for the services and the interrupts

OP_FIRST        equ $30         ; opcodes from here on are in op_table
OP_COUNT        equ $49         ; $30-$78 ($76, LEDS, is the LED board's and Wren 24's only)

; Runs the handler at program address X until it returns.
vm_run:
        clrw y
        ldw vlen,y                  ; no fetch window yet
        call vm_goto
        ldw x,sp
        ldw vm_sp,x                 ; where the handler's values start; vm_run's return address above
        ldw x,#CSTACK_TOP
        ldw csp,x

; Each instruction starts here. Wren's debugger stops on this address.
vm_next:
        IF BOARD = BOARD_WREN24
        tnz dbg                     ; a stop, a step or breakpoints asked over the serial port
        jreq vm_go
        call dbg_check              ; Serial.inc
vm_go:
        ENDIF
        ldw x,vip                   ; the opcode, as vm_fetch reads it
        cpw x,vend
        jruge next_window
        ld a,(x)
        incw x
        ldw vip,x
vm_op:
        cp a,#OP_FIRST
        jrult vm_small
        cp a,#OP_FIRST+OP_COUNT
        jruge vm_bad_opcode
        sll a                       ; below $80, so 2 * opcode fits
        clrw x
        ld xl,a
        ldw x,(op_table-2*OP_FIRST,x)
        jp (x)
next_window:
        call vm_fetch
        jra vm_op
; $00-$2F: PUSHS n, LOADG n, STOREG n (n in the low 4 bits).
vm_small:
        cp a,#$10
        jruge small_var
        clrw x                      ; PUSHS n
        ld xl,a
        pushw x
        jra vm_next
small_var:
        sll a
        clrw x
        ld xl,a                     ; X = 2 * opcode
        cp a,#$40
        jruge small_store
        ldw x,(VARS-$20,x)          ; LOADG: global n at VARS + 2n
        pushw x
        jra vm_next
small_store:
        popw y                      ; STOREG: offset 2n
        ldw (VARS-$40,x),y
        jra vm_next
vm_bad_opcode:
        ld a,#FAULT_OPCODE
        jp vm_error

; ---- Fetching ----

; A = the byte at vip; vip moves on. vip is the flash address of the next program byte,
; read through the fetch window: program bytes stored in a row in flash, program addresses
; vbase to vbase + vlen at flash addresses vphys to vend. The opcode is read with X at it
; (the debugger's line breakpoints); the program address is vip - vphys + vbase (vm_where).
vm_fetch:
        ldw x,vip
        cpw x,vend
        jruge fetch_slow
        ld a,(x)
        incw x
        ldw vip,x
        ret
fetch_slow:
        call vm_where               ; past the window: move it on
        call vm_goto
        jra vm_fetch

; X = the program address of vip, also left in vpc.
vm_where:
        ldw x,vip
        subw x,vphys
        addw x,vbase
        ldw vpc,x
        ret

; Goes to program address X: vip is its flash address, the window moved there if it was
; outside it.
vm_goto:
        ldw vpc,x
        subw x,vbase
        cpw x,vlen
        jruge goto_window
        addw x,vphys
        ldw vip,x
        ret
; Checks vpc, moves the window to its block and grows it over the blocks stored straight
; after it in flash.
goto_window:
        ldw x,vpc
        cpw x,prog_len
        jruge vm_bad_jump
        ld a,xl
        and a,#$C0
        ld xl,a
        ldw vbase,x
        call block_address
        ldw vphys,x
        ldw x,#64
window_grow:
        ldw vlen,x                  ; X: the window's length so far, whole blocks
        addw x,vbase
        cpw x,prog_len
        jruge window_end            ; no more blocks
        call block_address
        subw x,vphys
        cpw x,vlen
        jrne window_end             ; the next block is stored elsewhere
        addw x,#64
        jra window_grow
window_end:
        ldw x,prog_len
        subw x,vbase
        cpw x,vlen
        jruge window_set
        ldw vlen,x                  ; the window ends with the program
window_set:
        ldw x,vphys
        addw x,vlen
        ldw vend,x
        ldw x,vpc
        jra vm_goto
vm_bad_jump:
        ld a,#FAULT_JUMP
        jp vm_fault_at

; Fetches args+11 bytes into args, a byte at a time (NEXT's operands, when they run past
; the window).
vm_fetch_args:
        clr args+10
fetch_args_loop:
        call vm_fetch
        push a
        clrw x
        ld a,args+10
        ld xl,a
        pop a
        ld (args,x),a
        inc args+10
        ld a,args+10
        cp a,args+11
        jrne fetch_args_loop
        ret

; X = the word at vip (high byte first); vip moves on. Uses Y.
vm_fetch16:
        ldw x,vip
        ldw y,x
        incw y
        cpw y,vend
        jruge fetch16_slow
        incw y
        ldw vip,y
        ldw x,(x)
        ret
fetch16_slow:
        call vm_fetch
        push a
        call vm_fetch
        ld xl,a
        pop a
        ld xh,a
        ret

op_table:
        dc.w op_pushb,op_pushn,op_pushw,op_value                                    ; $30
        dc.w op_loadgb,op_storegb,op_loadl,op_storel                                ; $34
        dc.w op_loadaw,op_storeaw,op_loadab,op_storeab                              ; $38
        dc.w op_add,op_sub,op_mul,op_div,op_mod,op_and,op_or,op_xor                 ; $3C
        dc.w op_not,op_neg,op_shl,op_shr,op_eq,op_ne,op_lt,op_le                    ; $44
        dc.w op_gt,op_ge,op_drop                                                    ; $4C
        dc.w op_jmp,op_jz,op_jnz,op_jmpw,op_jzw,op_jnzw,op_call,op_enter            ; $4F
        dc.w op_ret,op_retv                                                         ; $57
        dc.w sv_cls,sv_show,sv_pixel,sv_line,sv_box,sv_fill,sv_invert,sv_contrast   ; $59
        dc.w sv_inverse,sv_text,sv_hex,sv_dec,sv_bin,sv_bits,sv_bar,sv_wait         ; $61
        dc.w sv_eewrite,sv_inputs,sv_pin,sv_analog,sv_millis,sv_eeread,sv_rnd,sv_abs ; $69
        dc.w sv_min,sv_max,sv_lost,sv_flip,sv_pullups                               ; $71
        IF BOARD <> BOARD_OLED
        dc.w sv_leds                                                                ; $76
        ELSE
        dc.w vm_bad_opcode
        ENDIF
        dc.w op_next,op_nextl                                                       ; $77 (Loops.inc)

; ---- Constants and variables ----

op_pushb:
        call vm_fetch
        clrw x
        ld xl,a
        jra vm_push

op_pushn:
        call vm_fetch
        ld xl,a
        ld a,#$FF
        ld xh,a
        jra vm_push

op_pushw:
        call vm_fetch16
        jra vm_push

op_value:
        clrw x
        ld a,evt_value
        ld xl,a
; Pushes X and goes on to the next instruction.
vm_push:
        pushw x
        jp vm_next

op_loadgb:
        call vm_fetch
        sll a
        clrw x
        ld xl,a
        ldw x,(VARS,x)
        jra vm_push

op_storegb:
        call vm_fetch
        sll a
        clrw x
        ld xl,a
        popw y
        ldw (VARS,x),y
        jp vm_next

; X = address of parameter or local (operand byte): fp - 2*n.
vm_local_address:
        call vm_fetch
        sll a
        ld tmp+1,a
        clr tmp
        ldw x,fp
        subw x,tmp
        ret

op_loadl:
        call vm_local_address
        ldw x,(x)
        jra vm_push

op_storel:
        call vm_local_address
        popw y
        ldw (x),y
        jp vm_next

; X = address of an array element. A = 1 for word arrays, 0 for bytes. Reads the
; operands (base, length) and checks the index in tmp2 against the length.
vm_element:
        push a
        call vm_fetch
        ld tmp+1,a
        clr tmp                     ; base
        call vm_fetch
        clrw x
        ld xl,a                     ; length
        cpw x,tmp2
        jrule vm_bad_index          ; also catches negative indexes
        ldw x,tmp2
        pop a
        tnz a
        jreq element_byte
        sllw x
element_byte:
        addw x,tmp
        addw x,#VARS
        ret
vm_bad_index:
        ld a,#FAULT_INDEX
        jp vm_error

op_loadaw:
        popw x
        ldw tmp2,x
        ld a,#1
        call vm_element
        ldw x,(x)
        jra vm_push

op_loadab:
        popw x
        ldw tmp2,x
        clr a
        call vm_element
        ld a,(x)
        clrw x
        ld xl,a
        jra vm_push

op_storeaw:
        ldw x,(3,sp)                ; the index, under the value
        ldw tmp2,x
        ld a,#1
        call vm_element
        popw y
        ldw (x),y
        popw x
        jp vm_next

op_storeab:
        ldw x,(3,sp)
        ldw tmp2,x
        clr a
        call vm_element
        pop a
        pop a                       ; the value's low byte
        ld (x),a
        popw x
        jp vm_next

; ---- Arithmetic and logic ----

op_add:
        popw x
        addw x,(1,sp)
        jra vm_settop

op_sub:
        ldw x,(3,sp)
        subw x,(1,sp)
        jra vm_drop_settop

op_mul:
        popw x
        ldw tmp2,x
        ldw x,(1,sp)
        call mul16
        jra vm_settop

op_div:
        popw x
        ldw tmp2,x
        ldw x,(1,sp)
        call sdivmod
        jra vm_settop

op_mod:
        popw x
        ldw tmp2,x
        ldw x,(1,sp)
        call sdivmod
        ldw x,y
        jra vm_settop

; Comparisons leave -1 (true) or 0 (false).
op_not:
        ldw x,(1,sp)
        cpw x,#1                    ; carry when the value is 0
        clr a
        sbc a,#0                    ; $FF for 0, else 0
        ld xl,a
        ld xh,a
        jra vm_settop
op_eq:
        ldw x,(3,sp)
        cpw x,(1,sp)
        jreq vm_true
        jra vm_false
op_ne:
        ldw x,(3,sp)
        cpw x,(1,sp)
        jrne vm_true
        jra vm_false
op_lt:
        ldw x,(3,sp)
        cpw x,(1,sp)
        jrslt vm_true
        jra vm_false
op_le:
        ldw x,(3,sp)
        cpw x,(1,sp)
        jrsle vm_true
        jra vm_false
op_gt:
        ldw x,(3,sp)
        cpw x,(1,sp)
        jrsgt vm_true
        jra vm_false
op_ge:
        ldw x,(3,sp)
        cpw x,(1,sp)
        jrsge vm_true
vm_false:
        clrw x
        jra vm_drop_settop
vm_true:
        ldw x,#$FFFF
; Drops the top value and replaces the one under it with X.
vm_drop_settop:
        addw sp,#2
; Replaces the top value with X.
vm_settop:
        ldw (1,sp),x
        jp vm_next

op_and:
        popw x
        ld a,xh
        and a,(1,sp)
        ld xh,a
        ld a,xl
        and a,(2,sp)
        ld xl,a
        jra vm_settop

op_or:
        popw x
        ld a,xh
        or a,(1,sp)
        ld xh,a
        ld a,xl
        or a,(2,sp)
        ld xl,a
        jra vm_settop

op_xor:
        popw x
        ld a,xh
        xor a,(1,sp)
        ld xh,a
        ld a,xl
        xor a,(2,sp)
        ld xl,a
        jra vm_settop

op_neg:
        ldw x,(1,sp)
        negw x
        jra vm_settop

; SHL and SHR: the count is taken modulo 16.
op_shl:
        popw y
        ldw x,(1,sp)
        ld a,yl
        and a,#$0F
shl_loop:
        jreq vm_settop
        sllw x
        dec a
        jra shl_loop

op_shr:
        popw y
        ldw x,(1,sp)
        ld a,yl
        and a,#$0F
shr_loop:
        jreq vm_settop
        srlw x
        dec a
        jra shr_loop

op_drop:
        popw x
        jp vm_next

; X = X * tmp2, the low 16 bits. Uses Y, tmp, buf.
mul16:
        ldw tmp,x
        clrw x
        ld a,tmp+1
        ld xl,a
        ld a,tmp2+1
        mul x,a                     ; low * low
        ldw y,x
        clrw x
        ld a,tmp
        ld xl,a
        ld a,tmp2+1
        mul x,a                     ; high * low
        call mul_add_high
        clrw x
        ld a,tmp+1
        ld xl,a
        ld a,tmp2
        mul x,a                     ; low * high
        call mul_add_high
        ldw x,y
        ret
; Adds XL to YH.
mul_add_high:
        ld a,xl
        ld buf,a
        ld a,yh
        add a,buf
        ld yh,a
        ret

; Signed X / tmp2: X = quotient, Y = remainder, both truncated toward zero.
sdivmod:
        ldw y,tmp2
        tnzw y
        jrne div_ok
        ld a,#FAULT_DIVIDE
        jp vm_error
div_ok:
        clr buf                     ; quotient negative
        clr buf+1                   ; remainder negative
        tnzw x
        jrpl div_a_pos
        negw x
        cpl buf
        cpl buf+1
div_a_pos:
        tnzw y
        jrpl div_b_pos
        negw y
        cpl buf
div_b_pos:
        divw x,y
        tnz buf
        jreq div_q_done
        negw x
div_q_done:
        tnz buf+1
        jreq div_r_done
        negw y
div_r_done:
        ret

; ---- Jumps and calls ----

; Conditional jumps pop the value first; one not taken skips its operand unread.
op_jz:
        popw x
        tnzw x
        jreq op_jmp
skip_short:
        ldw x,vip
        incw x
        ldw vip,x
        jp vm_next

op_jnz:
        popw x
        tnzw x
        jreq skip_short
op_jmp:
        ldw x,vip
        cpw x,vend
        jruge jmp_fetch
        ld a,(x)
        incw x
jmp_add:
        clr tmp                     ; tmp = the signed offset
        tnz a
        jrpl jmp_pos
        cpl tmp
jmp_pos:
        ld tmp+1,a
        addw x,tmp
        cpw x,vphys
        jrult jmp_far
        cpw x,vend
        jruge jmp_far
        ldw vip,x
        jp vm_next
jmp_far:
        subw x,vphys                ; outside the window: its program address
        addw x,vbase
        call vm_goto
        jp vm_next
jmp_fetch:
        call vm_fetch
        ldw x,vip
        jra jmp_add

op_jzw:
        popw x
        tnzw x
        jreq op_jmpw
skip_long:
        ldw x,vip
        addw x,#2
        ldw vip,x
        jp vm_next

op_jnzw:
        popw x
        tnzw x
        jreq skip_long
op_jmpw:
        call vm_fetch16
        call vm_goto
        jp vm_next

op_call:
        call vm_fetch16
        ldw tmp2,x                  ; target
        ldw y,csp
        subw y,#4
        cpw y,#CSTACK_LOW
        jrult vm_calls_full
        ldw csp,y
        call vm_where
        ldw (y),x                   ; return address
        ldw x,fp
        ldw (2,y),x                 ; caller's frame
        ldw x,tmp2
        call vm_goto
        jp vm_next
vm_calls_full:
        ld a,#FAULT_CALLS
        jp vm_error

; ENTER params, locals: fp = address of parameter 0, then the locals are pushed as 0, and
; there must still be room for MAX_EXPR values and the kernel below them.
op_enter:
        call vm_fetch               ; parameters
        sll a
        clrw x
        ld xl,a
        decw x
        ldw tmp,x
        ldw x,sp                    ; the top value is at SP + 1
        addw x,tmp
        ldw fp,x                    ; SP + 2 * params - 1
        call vm_fetch               ; locals
        clrw x
        ld xl,a
        sllw x
        ldw tmp,x
        ldw x,sp
        subw x,tmp
        cpw x,#STACK_LOW+2*MAX_EXPR+KERNEL_ROOM
        jrult enter_full
        clrw x
enter_locals:
        tnz a
        jreq enter_done
        pushw x
        dec a
        jra enter_locals
enter_done:
        jp vm_next
enter_full:
        ld a,#FAULT_FULL
        jp vm_error

op_retv:
        popw x
        ldw buf+4,x
        ldw y,#retv_back
        jra vm_leave
retv_back:
        ldw x,buf+4
        jp vm_push

op_ret:
        ldw y,#vm_next
; Removes the current frame and goes on at Y with the caller's code. With no caller the
; handler is finished: the stack is unwound to return from vm_run.
vm_leave:
        ldw x,csp
        cpw x,#CSTACK_TOP
        jrne leave_frame
        ldw x,vm_sp
        ldw sp,x
        ret
leave_frame:
        ldw x,fp
        incw x
        ldw sp,x                    ; drop parameters and locals
        pushw y
        ldw x,csp
        ldw y,x
        ldw y,(2,y)
        ldw fp,y                    ; caller's frame
        ldw y,x
        addw y,#4
        ldw csp,y
        ldw x,(x)                   ; return address
        call vm_goto
        ret                         ; to Y

; ---- Services ----

; Pops A arguments into args: the first argument into a0. The arguments are under the
; return address, so it leaves by jumping back.
pop_args:
        popw y
        ldw tmp,y                   ; the return address
        sll a
        clrw y
        ld yl,a
pop_args_loop:
        tnzw y
        jreq pop_args_done
        decw y
        decw y
        popw x
        ldw (args,y),x
        jra pop_args_loop
pop_args_done:
        ldw x,tmp
        jp (x)

        IF BOARD <> BOARD_LED
; Copies args a0-a3 to the rectangle rx, ry, rw, rh.
args_to_rect:
        ldw x,args
        ldw rx,x
        ldw x,args+2
        ldw ry,x
        ldw x,args+4
        ldw rw,x
        ldw x,args+6
        ldw rh,x
        ret

sv_cls:
        call gfx_cls
        jp vm_next

sv_show:
        call oled_show
        jp vm_next

sv_pixel:
        ld a,#3
        call pop_args
        ld a,args+5
        ld gcol,a
        ldw x,args
        ldw y,args+2
        call plot16
        jp vm_next

sv_line:
        ld a,#5
        call pop_args
        ld a,args+9
        ld gcol,a
        call line16
        jp vm_next

sv_box:
        ld a,#5
        call pop_args
        ld a,args+9
        ld gcol,a
        call args_to_rect
        call box16
        jp vm_next

sv_fill:
        ld a,#5
        call pop_args
        ld a,args+9
        ld gcol,a
        call args_to_rect
        call fill16
        jp vm_next

sv_invert:
        ld a,#4
        call pop_args
        mov gcol,#2
        call args_to_rect
        call fill16
        jp vm_next

; FLIP: the Thing's module is mounted rotated, so upright is $A1 (segment remap) with $C8
; (reversed COM scan), as oled_init sets it; FLIP turns the picture 180 degrees from that.
sv_flip:
        popw x
        tnzw x
        jreq flip_off
        ld a,#$A0                   ; upside down: no remap,
        call oled_cmd
        ld a,#$C0                   ; normal COM scan
        call oled_cmd
        jp vm_next
flip_off:
        ld a,#$A1                   ; upright
        call oled_cmd
        ld a,#$C8
        call oled_cmd
        jp vm_next

; TEXT x, y, font with the string inline: length, then the characters.
sv_text:
        ld a,#3
        call pop_args
        ldw x,args
        ldw tx,x
        ldw x,args+2
        ldw ty,x
        ld a,args+5
        call set_font
        call vm_fetch
        ld buf+6,a                  ; characters left
text_loop:
        tnz buf+6
        jreq text_done
        call vm_fetch
        call text_char
        dec buf+6
        jra text_loop
text_done:
        jp vm_next

; Sets the text position from a0, a1 and the font from argument A (its offset in args).
text_start:
        clrw y
        ld yl,a
        ld a,(args+1,y)
        call set_font
        ldw x,args
        ldw tx,x
        ldw x,args+2
        ldw ty,x
        ret

sv_hex:
        ld a,#5
        call pop_args
        ld a,#8
        call text_start
        ld a,args+7                 ; digits
        call text_hex
        jp vm_next

sv_dec:
        ld a,#4
        call pop_args
        ld a,#6
        call text_start
        call text_dec
        jp vm_next

sv_bin:
        ld a,#5
        call pop_args
        ld a,#8
        call text_start
        ld a,args+7                 ; bits
        call text_bin
        jp vm_next

sv_bits:
        ld a,#5
        call pop_args
        call bits_view
        jp vm_next

sv_bar:
        ld a,#6
        call pop_args
        call bar_view
        jp vm_next
        ENDIF

sv_wait:
        popw x
        ldw tmp2,x                  ; milliseconds
        ldw y,millis
        ldw buf+4,y                 ; start
wait_loop:
        ldw x,millis
        subw x,buf+4
        cpw x,tmp2
        jruge wait_done
        nop                         ; not WFI, so the debugger can still reach the chip
        jra wait_loop
wait_done:
        jp vm_next

sv_eewrite:
        ld a,#2
        call pop_args
        ldw x,args
        cpw x,INFO_SETSIZE
        jruge eewrite_done          ; outside the settings: ignored
        addw x,INFO_SETTINGS
        mov FLASH_DUKR,#$AE
        mov FLASH_DUKR,#$56
        ld a,args+3
        call ee_write               ; only writes when the value changes
        bres FLASH_IAPSR,#3         ; lock again
eewrite_done:
        jp vm_next

; Writes A to the EEPROM byte at X (unlocked) unless it already holds it.
ee_write:
        cp a,(x)
        jreq ee_same
        ld (x),a
ee_wait:
        btjf FLASH_IAPSR,#2,ee_wait
ee_same:
        ret

        IF BOARD <> BOARD_LED
; PULLUPS mask: bit n pulls bn up (1) or leaves it floating (0). b0-b4 are PC7-PC3,
; b5-b7 PD6-PD4.
sv_pullups:
        popw x
        ld a,xl
        ld tmp,a
        ld a,#8
pull_loop:
        srl tmp
        rlcw x                      ; XL becomes the mask reversed: b0 in bit 7 ... b7 in bit 0
        dec a
        jrne pull_loop
        ld a,xl
        and a,#$F8                  ; b0-b4 to bits 7-3: PC7-PC3
        ld tmp+1,a
        ld a,PC_CR1
        and a,#$07
        or a,tmp+1
        ld PC_CR1,a
        ld a,xl
        swap a
        and a,#$70                  ; b5-b7 to bits 6-4: PD6-PD4
        ld tmp+1,a
        ld a,PD_CR1
        and a,#$8F
        or a,tmp+1
        ld PD_CR1,a
        jp vm_next
        ELSE
; LED Thing: PULLUPS mask. b0 is PD2, b1-b5 are PC7-PC3; b6 and b7 (PB4, PB5) are true
; open-drain pins with no pull-up, so their bits are ignored.
sv_pullups:
        popw x
        ld a,xl
        ld tmp,a
        ld a,PD_CR1
        and a,#$FB
        btjf tmp,#0,pull_d
        or a,#$04                   ; b0: PD2
pull_d:
        ld PD_CR1,a
        srl tmp                     ; b0 done
        clr tmp+1
        ld a,#5
pull_c:
        srl tmp                     ; b1 first ...
        rlc tmp+1                   ; ... ending in bit 4, b5 in bit 0
        dec a
        jrne pull_c
        ld a,tmp+1
        sll a
        sll a
        sll a                       ; b1 in bit 7 (PC7) ... b5 in bit 3 (PC3)
        ld tmp+1,a
        ld a,PC_CR1
        and a,#$07
        or a,tmp+1
        ld PC_CR1,a
        jp vm_next
        ENDIF

sv_inputs:
        call read_inputs
        clrw x
        ld xl,a
        jp vm_push

sv_pin:
        popw x
        ld a,xl
        cp a,#5
        jruge pin_zero
        clrw y
        ld yl,a
        call read_pins
        and a,(bit_masks,y)
        jreq pin_zero
        ldw x,#1
        jp vm_push
pin_zero:
        clrw x
        jp vm_push

        IF BOARD <> BOARD_LED
; ANALOG p: 0-1023 from PD2 (AIN3) or PD3 (AIN4); other pins give 0. The pin's pull-up
; is turned off, since it would pull the voltage up: the pin is then an analog input.
sv_analog:
        popw x
        ld a,xl
        cp a,#3                     ; PD2 is pin 3 and AIN3, PD3 is pin 4 and AIN4
        jrult analog_zero
        cp a,#5
        jruge analog_zero
        ld ADC_CSR,a                ; channel; clears EOC
        dec a                       ; PD2 -> bit 2, PD3 -> bit 3
        clrw x
        ld xl,a
        ld a,(bit_masks,x)
        cpl a
        and a,PD_CR1
        ld PD_CR1,a                 ; pull-up off
        mov ADC_CR2,#$08            ; right-aligned
        bset ADC_CR1,#0             ; wake up (or start, if already awake)
        ld a,#40
analog_settle:
        dec a                       ; let it settle: one conversion time, ~2 us
        jrne analog_settle
        bset ADC_CR1,#0             ; start
analog_wait:
        btjf ADC_CSR,#7,analog_wait
        ld a,ADC_DRL                ; low byte first when right-aligned
        ld xl,a
        ld a,ADC_DRH
        ld xh,a
        bres ADC_CR1,#0             ; power down
        jp vm_push
analog_zero:
        clrw x
        jp vm_push
        ENDIF

sv_millis:
        ldw x,millis
        jp vm_push

sv_eeread:
        popw x
        cpw x,INFO_SETSIZE
        jruge eeread_zero           ; outside the settings: 0
        addw x,INFO_SETTINGS
        ld a,(x)
        clrw x
        ld xl,a
        jp vm_push
eeread_zero:
        clrw x
        jp vm_push

; RND n: 0 to n-1 from a 16-bit Galois LFSR, stirred with the clock.
sv_rnd:
        popw x
        ldw tmp2,x                  ; n
        ldw x,rnd
        ld a,xl
        xor a,millis+1
        ld xl,a
        srlw x
        jrnc rnd_keep
        ld a,xh
        xor a,#$B4
        ld xh,a
rnd_keep:
        tnzw x
        jrne rnd_store
        incw x                      ; never let the state stick at 0
rnd_store:
        ldw rnd,x
        ldw y,tmp2
        cpw y,#1
        jrslt rnd_zero
        divw x,y
        ldw x,y
        jp vm_push
rnd_zero:
        clrw x
        jp vm_push

sv_abs:
        popw x
        tnzw x
        jrpl abs_done
        negw x
abs_done:
        jp vm_push

sv_min:
        popw x
        ldw tmp2,x
        ldw x,(1,sp)
        cpw x,tmp2
        jrsle min_done
        ldw x,tmp2
min_done:
        jp vm_settop

sv_max:
        popw x
        ldw tmp2,x
        ldw x,(1,sp)
        cpw x,tmp2
        jrsge max_done
        ldw x,tmp2
max_done:
        jp vm_settop

sv_lost:
        ldw x,lost
        jp vm_push
