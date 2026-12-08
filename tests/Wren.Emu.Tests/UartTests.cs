using Wren.Asm;
using Wren.Emu;
using Xunit;

namespace Wren.Emu.Tests;

public class UartTests
{
    // 115200 baud at 16 MHz: UART_DIV = 139 ($8B), so BRR2 = $0B and BRR1 = $08.
    private const string Init =
        "start: clr CLK_CKDIVR\n" +
        "    mov UART1_BRR2,#$0B\n" +
        "    mov UART1_BRR1,#$08\n";

    private static Wren24 Board(string body)
    {
        string source =
            "    include \"stm8s003.inc\"\n" +
            "    org $8000\n" +
            "    int start\n" +
            "    int start\n" +
            "    org $8008+4*IRQ_UART1_RX\n" +
            "    int uart_rx\n" +
            "    org $8080\n" +
            body;
        var assembler = new Assembler
        {
            IncludeResolver = name => File.ReadAllText(Path.Combine(Firmware.Folder, "include", name)),
        };
        var result = assembler.Assemble(source);
        Assert.True(result.Success, string.Join("\n", result.Errors));
        var board = new Wren24();
        board.Mcu.Load(result.Image.Bytes);
        board.PowerOn();
        return board;
    }

    [Fact]
    public void ByteTimeFollowsTheDivider()
    {
        var board = Board(Init + "    mov UART1_CR2,#$0C\nidle: jra idle\nuart_rx: iret\n");
        board.Mcu.Run(0.0001);
        Assert.Equal(139, board.Mcu.Uart1.Divider);
        Assert.Equal(1390, board.Mcu.Uart1.ByteTime); // 86.9 us at 16 MHz: 115200 baud, 10 bits
    }

    [Fact]
    public void PolledTransmitSendsEachByteAndSetsTc()
    {
        var board = Board(Init +
            "    mov UART1_CR2,#$08\n" +    // TEN
            "    ldw x,#text\n" +
            "next: ld a,(x)\n" +
            "    jreq done\n" +
            "wait: btjf UART1_SR,#7,wait\n" + // TXE
            "    ld UART1_DR,a\n" +
            "    incw x\n" +
            "    jra next\n" +
            "done: btjf UART1_SR,#6,done\n" + // TC
            "    mov $10,#1\n" +
            "idle: jra idle\n" +
            "uart_rx: iret\n" +
            "text: dc.b \"Wren\",0\n");
        board.Mcu.Run(0.001);
        Assert.Equal("Wren"u8.ToArray(), board.ToComputer.ToArray());
        Assert.Equal(1, board.Mcu.Read(0x10));
    }

    [Fact]
    public void TransmitTakesTheLineTime()
    {
        var board = Board(Init +
            "    mov UART1_CR2,#$08\n" +
            "    mov UART1_DR,#$55\n" +
            "idle: jra idle\n" +
            "uart_rx: iret\n");
        board.Mcu.Run(0.00005);              // half a byte time
        Assert.Empty(board.ToComputer);
        board.Mcu.Run(0.0001);
        Assert.Equal(new byte[] { 0x55 }, board.ToComputer.ToArray());
    }

    [Fact]
    public void ReceiveInterruptEchoesEachBytePlusOne()
    {
        var board = Board(Init +
            "    mov UART1_CR2,#$2C\n" +    // RIEN, TEN, REN
            "    rim\n" +
            "idle: jra idle\n" +
            "uart_rx: ld a,UART1_DR\n" +
            "    inc a\n" +
            "    ld UART1_DR,a\n" +
            "    iret\n");
        board.Mcu.Run(0.0001);
        board.FromComputer(1, 2, 3);
        board.Mcu.Run(0.001);
        Assert.Equal(new byte[] { 2, 3, 4 }, board.ToComputer.ToArray());
    }

    [Fact]
    public void AnUnreadByteIsLostAndSetsOverrun()
    {
        var board = Board(Init +
            "    mov UART1_CR2,#$0C\n" +    // TEN, REN, no interrupt: nobody reads DR
            "idle: jra idle\n" +
            "uart_rx: iret\n");
        board.Mcu.Run(0.0001);
        board.FromComputer(7, 8);
        board.Mcu.Run(0.001);
        Assert.Equal(0x28, board.Mcu.Read(0x5230) & 0x28);   // RXNE and OR
        Assert.Equal(7, board.Mcu.Read(0x5231));              // the first byte; the second was lost
        Assert.Equal(0, board.Mcu.Read(0x5230) & 0x28);       // SR then DR cleared both
    }

    [Fact]
    public void TheReceiverOffLosesBytes()
    {
        var board = Board(Init + "    mov UART1_CR2,#$08\nidle: jra idle\nuart_rx: iret\n");
        board.Mcu.Run(0.0001);
        board.FromComputer(9);
        board.Mcu.Run(0.001);
        Assert.Equal(0, board.Mcu.Read(0x5230) & 0x20);
        Assert.Equal(0, board.Mcu.Uart1.Pending);
    }

    [Fact]
    public void TheUserLedFollowsD7()
    {
        var board = Board(
            "start: bset PD_DDR,#4\n" +   // PD4 output, low: the LED lights
            "    bset PD_CR1,#4\n" +
            "idle: jra idle\n" +
            "uart_rx: iret\n");
        Assert.False(board.UserLed);       // D7 open: the LED holds it high, no current
        board.SetInput(7, PinDrive.Low);   // something on the breadboard pulls D7 low
        Assert.True(board.UserLed);
        board.SetInput(7, PinDrive.Floating);
        Assert.False(board.UserLed);
        board.Mcu.Run(0.0001);
        Assert.True(board.UserLed);
        board.LedLinked = false;           // J3 cut
        Assert.False(board.UserLed);
    }

    [Fact]
    public void TheWindowWatchdogResetsTheChip()
    {
        var board = Board(
            "start: inc $0300\n" +       // counts starts: RAM is kept over a reset
            "    ld a,$0300\n" +
            "    cp a,#3\n" +
            "    jreq idle\n" +
            "    mov $50D1,#$80\n" +       // WDGA, T6 clear
            "    jra start\n" +
            "idle: jra idle\n" +
            "uart_rx: iret\n");
        board.Mcu.Run(0.001);
        Assert.Equal(3, board.Mcu.Read(0x0300));
    }
}
