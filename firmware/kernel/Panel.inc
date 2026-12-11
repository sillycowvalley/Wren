; Wren VM: CONTRAST and INVERSE, two of the OLED's own commands.

sv_contrast:
        popw x
        ld a,xl
        push a
        ld a,#$81
        call oled_cmd_start
        pop a
        call i2c_send
        call i2c_stop
        jp vm_next

sv_inverse:
        popw x
        ld a,#$A6
        tnzw x
        jreq inverse_send
        ld a,#$A7
inverse_send:
        call oled_cmd
        jp vm_next
