; Wren 24's serial port: Wren talks to the kernel over UART1 and the CH343P, to upload,
; run and debug programs without a programmer (docs/Wren24.md, Kernel serial loader).
; It sits in the program store's first 12 blocks, $9680-$997F (above the font tables), which the FAT marks $FD.
;
; A frame is a command byte, a length (0-16), that many payload bytes, and a checksum: the
; sum of everything before it, modulo 256. The receive interrupt collects a frame and acts
; on it there, so Wren is answered while a handler runs or the program is stopped. Every
; answer is a frame of the same shape; "!" with one byte reports an error. Wren sends one
; frame and waits for its answer before the next.
;
;   H              -> H: kernel version, board, dbg, vm_fault, then the 16-byte info block
;   r addr count   -> r: count bytes from addr (RAM, registers, EEPROM or flash)
;   w addr data    -> w: writes 1-14 bytes. RAM and registers directly; EEPROM and flash
;                     are programmed (4 bytes on a 4-byte boundary as one word), and a
;                     write into the kernel's protected blocks is refused ("!" 4)
;   b addr...      -> b: up to 8 breakpoints, each a program address (none clears them)
;   s              -> s: stops before the next instruction
;   t              -> t: runs one instruction, then stops
;   g              -> g: runs on
;   x              -> x: then restarts the chip (as power-on, but RAM is kept)
;   (kernel) B     <- the program's address, sent when a stop, step or breakpoint stops it
;   (kernel) R     <- sent as the kernel starts: frames are answered from then on, and for
;                     100 ms before the program starts
;
; Errors: 1 checksum, 2 unknown command, 3 bad length, 4 write refused.

dbg         equ $80         ; 1  b0 breakpoints set, b1 stop asked, b2 step asked, b3 stopped
fstate      equ $81         ; 1  receiving: 0 command, 1 length, 2 payload, 3 checksum
fcmd        equ $82         ; 1  the frame's command
flen        equ $83         ; 1  its length
fidx        equ $84         ; 1  payload bytes so far
fsum        equ $85         ; 1  checksum so far
nbkpt       equ $86         ; 1  breakpoints
tsum        equ $87         ; 1  the checksum of the frame being sent
fbuf        equ $88         ; 16 the payload
bkpts       equ $98         ; 16 breakpoint program addresses, 8 words

FRAME_MAX   equ 16
WWDG_CR     equ $50D1       ; the window watchdog: T6 clear with WDGA set resets the chip

; 115200 baud at 16 MHz (UART_DIV 139), receive interrupt at level 2: above the tick,
; below the port interrupts, so a LATCH is never kept waiting by a flash write.
uart_init:
        mov UART1_BRR2,#$0B
        mov UART1_BRR1,#$08
        mov UART1_CR2,#$2C          ; RIEN, TEN, REN
        ld a,ITC_SPR1+4
        and a,#$CF                  ; IRQ 18 (ITC_SPR5 bits 5:4) = 00: level 2
        ld ITC_SPR1+4,a
; Tells Wren the kernel is starting ("R"), then answers frames for about 100 ms before the
; program is loaded and started, so a debugger can ask for a stop or breakpoints first
; (a reset clears them with the rest of RAM).
        ld a,#'R'
        call tx_begin
        clr a
        call tx_byte
        ld a,tsum
        call tx_raw
        rim
        ld a,#100
boot_wait:
        ldw x,#4000                 ; 4000 x 4 cycles (DECW, JRNE and the jump's fetch): 1 ms
boot_spin:
        decw x
        jrne boot_spin
        dec a
        jrne boot_wait
        sim
        ret

; ---- Stopping, from vm_next while dbg is not 0 ----

; Stops before this instruction if a stop or step was asked, or vpc is a breakpoint.
dbg_check:
        ld a,dbg
        and a,#$06
        jrne dbg_stop
        ld a,nbkpt
        jreq dbg_ret
        call vm_where               ; vpc
        ldw x,#bkpts
        ldw y,vpc
dbg_scan:
        cpw y,(x)
        jreq dbg_stop
        incw x
        incw x
        dec a
        jrne dbg_scan
dbg_ret:
        ret

; Tells Wren where it stopped, then waits for g or t (the receive interrupt clears b3).
dbg_stop:
        call vm_where               ; vpc, for Wren
        ld a,dbg
        and a,#$F9
        or a,#$08
        ld dbg,a
        sim
        ld a,#'B'
        call tx_begin
        ld a,#2
        call tx_byte
        ld a,vpc
        call tx_byte
        ld a,vpc+1
        call tx_byte
        ld a,tsum
        call tx_raw
        rim
dbg_wait:
        btjt dbg,#3,dbg_wait
        ret

; ---- LEDS ----

; LEDS value: 1 lights the user LED, making D7 (PD4) an output, low; 0 makes D7 an input
; again, with its pull-up.
sv_leds:
        popw x
        ld a,xl
        srl a
        jrnc leds_off
        bres PD_ODR,#4
        bset PD_DDR,#4
        jp vm_next
leds_off:
        bres PD_DDR,#4
        jp vm_next

; ---- Sending ----

; Starts a frame with command A.
tx_begin:
        clr tsum
; Sends A and adds it to the checksum.
tx_byte:
        push a
        add a,tsum
        ld tsum,a
        pop a
; Sends A.
tx_raw:
        btjf UART1_SR,#7,tx_raw     ; TXE
        ld UART1_DR,a
        ret

; Sends A bytes from X.
tx_mem:
        ld fidx,a
        tnz a
        jreq tx_mem_done
tx_mem_loop:
        ld a,(x)
        call tx_byte
        incw x
        dec fidx
        jrne tx_mem_loop
tx_mem_done:
        ret

; ---- Receiving: the UART1 receive interrupt ----

uart_rx:
        ld a,UART1_SR               ; then DR: clears RXNE and an overrun
        ld a,UART1_DR
        ld xl,a
        ld a,fstate
        jreq rx_cmd
        dec a
        jreq rx_len
        dec a
        jreq rx_data
        clr fstate                  ; the checksum
        ld a,xl
        cp a,fsum
        jreq rx_exec
        ld a,#1
        jp tx_error
rx_cmd:
        ld a,xl
        ld fcmd,a
        ld fsum,a
        mov fstate,#1
        iret
rx_len:
        ld a,xl
        cp a,#FRAME_MAX+1
        jruge rx_too_long
        ld flen,a
        add a,fsum
        ld fsum,a
        clr fidx
        mov fstate,#2
        tnz flen
        jrne rx_done
        mov fstate,#3
rx_done:
        iret
rx_too_long:
        clr fstate
        jp tx_bad_length
rx_data:
        ld a,xl
        add a,fsum
        ld fsum,a
        ld a,fidx
        clrw y
        ld yl,a
        ld a,xl
        ld (fbuf,y),a
        inc fidx
        ld a,fidx
        cp a,flen
        jrne rx_done
        mov fstate,#3
        iret

rx_exec:
        ld a,fcmd
        cp a,#'H'
        jreq cmd_hello
        cp a,#'r'
        jreq cmd_read
        cp a,#'w'
        jrne rx_not_w
        jp cmd_write
rx_not_w:
        cp a,#'b'
        jrne rx_not_b
        jp cmd_break
rx_not_b:
        cp a,#'s'
        jreq cmd_stop
        cp a,#'g'
        jreq cmd_go
        cp a,#'t'
        jreq cmd_step
        cp a,#'x'
        jreq cmd_reset
        ld a,#2
        jp tx_error

cmd_hello:
        ld a,#'H'
        call tx_begin
        ld a,#20
        call tx_byte
        ld a,#KERNEL_VERSION
        call tx_byte
        ld a,#BOARD
        call tx_byte
        ld a,dbg
        call tx_byte
        ld a,vm_fault
        call tx_byte
        ldw x,#INFO
        ld a,#16
        call tx_mem
        jp tx_end

cmd_read:
        ld a,flen
        cp a,#3
        jrne tx_bad_length
        ld a,#'r'
        call tx_begin
        ld a,fbuf+2
        call tx_byte
        ldw x,fbuf
        ld a,fbuf+2
        call tx_mem
        jp tx_end

cmd_stop:
        bset dbg,#1
        jra tx_ok

cmd_go:
        ld a,dbg
        and a,#$F1                  ; no stop, no step, not stopped
        ld dbg,a
        jra tx_ok

cmd_step:
        bset dbg,#2
        bres dbg,#3
        jra tx_ok

cmd_reset:
        ld a,#'x'
        call tx_begin
        clr a
        call tx_byte
        ld a,tsum
        call tx_raw
reset_wait:
        btjf UART1_SR,#6,reset_wait ; TC: the answer has left
        mov WWDG_CR,#$80            ; WDGA with T6 clear: a reset
        jra reset_wait

cmd_break:
        ld a,flen
        srl a
        jrc tx_bad_length
        ld nbkpt,a
        clrw x
break_copy:
        ld a,xl
        cp a,flen
        jreq break_done
        ld a,(fbuf,x)
        ld (bkpts,x),a
        incw x
        jra break_copy
break_done:
        bres dbg,#0
        tnz nbkpt
        jreq tx_ok
        bset dbg,#0
        jra tx_ok

; Answers the frame's command with no payload.
tx_ok:
        ld a,fcmd
        call tx_begin
        clr a
        call tx_byte
; Ends the frame: its checksum.
tx_end:
        ld a,tsum
        call tx_raw
        iret

tx_bad_length:
        ld a,#3
; Answers "!" with error A.
tx_error:
        push a
        ld a,#'!'
        call tx_begin
        ld a,#1
        call tx_byte
        pop a
        call tx_byte
        jra tx_end

; w addr data: Y the address, X the data, fidx the count.
cmd_write:
        ld a,flen
        sub a,#2
        jrule tx_bad_length         ; 0 data bytes, or fewer than an address
        ld fidx,a
        ldw y,fbuf
        ldw x,#fbuf+2
        cpw y,#$4000
        jrult write_direct          ; RAM
        cpw y,#$8000
        jruge write_nvm             ; flash
        cpw y,#$4800
        jruge write_direct          ; option bytes and registers
write_nvm:
        mov FLASH_PUKR,#$56         ; unlock flash ...
        mov FLASH_PUKR,#$AE
        mov FLASH_DUKR,#$AE         ; ... and EEPROM
        mov FLASH_DUKR,#$56
        cp a,#4
        jrne write_loop             ; byte by byte
        ld a,yl
        and a,#3
        jrne write_loop
        mov FLASH_CR2,#$40          ; WPRG: the four bytes as one word
        mov FLASH_NCR2,#$BF
        mov fcmd,#'W'
write_loop:
        ld a,(x)
        ld (y),a
        incw x
        incw y
        dec fidx
        ld a,fcmd
        cp a,#'W'
        jrne write_wait             ; a byte: wait for it
        tnz fidx
        jrne write_loop             ; a word: wait after its fourth byte
write_wait:
        ld a,FLASH_IAPSR
        bcp a,#$05                  ; EOP or WR_PG_DIS
        jreq write_wait
        srl a
        jrc write_refused           ; WR_PG_DIS: a protected block
        tnz fidx
        jrne write_loop
        call write_lock
        mov fcmd,#'w'
        jp tx_ok
write_refused:
        call write_lock
        mov fcmd,#'w'
        ld a,#4
        jp tx_error
write_lock:
        bres FLASH_IAPSR,#1         ; PUL
        bres FLASH_IAPSR,#3         ; DUL
        ret
write_direct:
        ld a,(x)
        ld (y),a
        incw x
        incw y
        dec fidx
        jrne write_direct
        jp tx_ok
