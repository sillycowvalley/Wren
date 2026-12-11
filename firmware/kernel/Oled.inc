; Wren OLED driver: the I2C peripheral (master, polling) and the SSD1315.
; The panel shows RAM columns 32-95 and pages 0-3.

OLED_WRITE  equ $78         ; address $3C, write
OLED_CMDS   equ $00         ; control byte: commands follow
OLED_DATA   equ $40         ; control byte: data follows

; Fast mode from the 16 MHz peripheral clock: 16 MHz / (3 x I2C_CCR), which Wren sets as it
; assembles the kernel: 13 for 410 kHz (the 400 kHz the chip and the OLED are specified for),
; or 7 or 5 (760 kHz, 1.07 MHz) to try a faster link on a board.
i2c_init:
        mov I2C_FREQR,#16
        mov I2C_CCRL,#I2C_CCR
        mov I2C_CCRH,#$80           ; fast mode
        mov I2C_TRISER,#6
        mov I2C_OARH,#$40           ; ADDCONF must be set
        bset I2C_CR1,#0
        ret

; Waits for any of the SR1 flags in A. Gives up, marking the transfer failed, on a bus
; error, lost arbitration or a byte the OLED did not acknowledge, or after about 3 ms: a
; transfer that fails then runs out without waiting, so the kernel never hangs on the
; bus. Keeps A, X and Y.
i2c_wait:
        tnz i2c_failed
        jrne i2c_wait_done
        pushw y
        ldw y,#$1000
i2c_wait_loop:
        bcp a,I2C_SR1
        jrne i2c_wait_ok
        push a
        ld a,I2C_SR2
        and a,#$07                  ; BERR, ARLO, AF
        pop a
        jrne i2c_wait_fail
        decw y
        jrne i2c_wait_loop
i2c_wait_fail:
        mov i2c_failed,#1
i2c_wait_ok:
        popw y
i2c_wait_done:
        ret

; START and the OLED's write address.
i2c_start:
        bset I2C_CR2,#0
        push a
        ld a,#$01                   ; SB
        call i2c_wait
        ld a,#OLED_WRITE
        ld I2C_DR,a
        ld a,#$02                   ; ADDR
        call i2c_wait
        ld a,I2C_SR3                ; reading SR1 then SR3 clears ADDR
        pop a
        ret

; Sends A.
i2c_send:
        push a
        ld a,#$80                   ; TXE
        call i2c_wait
        pop a
        ld I2C_DR,a
        ret

i2c_stop:
        push a
        ld a,#$04                   ; BTF
        call i2c_wait
        pop a
        bset I2C_CR2,#1
        ret

; Starts a command transfer and sends command A.
oled_cmd_start:
        push a
        clr i2c_failed
        call i2c_start
        ld a,#OLED_CMDS
        call i2c_send
        pop a
        jra i2c_send

; Sends the single command A.
oled_cmd:
        call oled_cmd_start
        jra i2c_stop

oled_init:
        call i2c_start
        ld a,#OLED_CMDS
        call i2c_send
        ldw x,#oled_init_table
oled_init_loop:
        ld a,(x)
        cp a,#$FF
        jreq oled_init_end
        call i2c_send
        incw x
        jra oled_init_loop
oled_init_end:
        jra i2c_stop

; oled_init_table is in Kernel.asm, in spare vector space.

; Sends the frame buffer to the panel. If the transfer fails (the OLED stopped answering,
; or noise on the bus), the I2C peripheral is reset, the OLED set up again and the frame
; sent once more; should that fail too, the next SHOW tries again.
oled_show:
        call show_frame
        tnz i2c_failed
        jreq show_done
        bset I2C_CR2,#7             ; SWRST
        bres I2C_CR2,#7
        call i2c_init
        clr i2c_failed
        call oled_init
        call show_frame
show_done:
        ret

; The frame buffer to the panel's window: columns 32-95, pages 0-3.
show_frame:
        clr i2c_failed
        call i2c_start
        ld a,#OLED_CMDS
        call i2c_send
        ld a,#$21
        call i2c_send
        ld a,#32
        call i2c_send
        ld a,#95
        call i2c_send
        ld a,#$22
        call i2c_send
        clr a
        call i2c_send
        ld a,#3
        call i2c_send
        call i2c_stop
        call i2c_start
        ld a,#OLED_DATA
        call i2c_send
        ldw x,#FB
show_loop:
        ld a,(x)
        call i2c_send
        incw x
        cpw x,#FB+256
        jrne show_loop
        jp i2c_stop
