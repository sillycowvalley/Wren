using Wren.Emu;
using Xunit;

namespace Wren.Emu.Tests;

/// <summary>Instructions take the cycles ST's PM0044 gives them.</summary>
public class TimingTests
{
    [Theory]
    [InlineData(new byte[] { 0x9D }, 1)]                    // NOP
    [InlineData(new byte[] { 0xA6, 0x12 }, 1)]              // LD A,#$12
    [InlineData(new byte[] { 0xC6, 0x00, 0x10 }, 1)]        // LD A,$0010
    [InlineData(new byte[] { 0xAE, 0x12, 0x34 }, 2)]        // LDW X,#$1234
    [InlineData(new byte[] { 0xFE }, 2)]                    // LDW X,(X)
    [InlineData(new byte[] { 0x5C }, 1)]                    // INCW X
    [InlineData(new byte[] { 0x54 }, 2)]                    // SRLW X
    [InlineData(new byte[] { 0x1C, 0x00, 0x02 }, 2)]        // ADDW X,#2
    [InlineData(new byte[] { 0x89 }, 2)]                    // PUSHW X
    [InlineData(new byte[] { 0x88 }, 1)]                    // PUSH A
    [InlineData(new byte[] { 0x42 }, 4)]                    // MUL X,A
    [InlineData(new byte[] { 0xCD, 0x81, 0x00 }, 4)]        // CALL $8100
    [InlineData(new byte[] { 0xAD, 0x10 }, 4)]              // CALLR
    [InlineData(new byte[] { 0x20, 0x10 }, 2)]              // JRA
    [InlineData(new byte[] { 0x27, 0x10 }, 1)]              // JREQ, not taken (Z clear)
    [InlineData(new byte[] { 0x26, 0x10 }, 2)]              // JRNE, taken
    [InlineData(new byte[] { 0xCC, 0x81, 0x00 }, 1)]        // JP $8100
    [InlineData(new byte[] { 0x92, 0xC6, 0x10 }, 4)]        // LD A,[$10.w]
    [InlineData(new byte[] { 0x72, 0x10, 0x00, 0x10 }, 1)]  // BSET $0010,#0
    [InlineData(new byte[] { 0x72, 0x00, 0x00, 0x10, 0x10 }, 2)] // BTJT $0010,#0, not taken
    [InlineData(new byte[] { 0x72, 0x01, 0x00, 0x10, 0x10 }, 3)] // BTJF $0010,#0, taken
    public void AnInstructionTakesItsCycles(byte[] code, int cycles)
    {
        var bus = new TestBus();
        code.CopyTo(bus.Memory, 0x8100);
        var cpu = new Cpu(bus, 0x03FF) { PC = 0x8100, CC = 0x28 };
        int used = cpu.Step();
        Assert.Equal(cycles, used - cpu.LastStall);     // PM0044's count, with any wait for the bytes apart
    }

    [Fact]
    public void ReturnTakesFour()
    {
        var bus = new TestBus();
        new byte[] { 0xCD, 0x81, 0x10 }.CopyTo(bus.Memory, 0x8100);  // CALL $8110
        bus.Memory[0x8110] = 0x81;                                // RET
        var cpu = new Cpu(bus, 0x03FF) { PC = 0x8100 };
        Assert.Equal(4, cpu.Step() - cpu.LastStall);
        Assert.Equal(4, cpu.Step() - cpu.LastStall);
        Assert.Equal(0x8103, cpu.PC);
    }

    [Fact]
    public void AnInstructionAfterAJumpWaitsForItsBytes()
    {
        var bus = new TestBus();
        new byte[] { 0x20, 0x0E }.CopyTo(bus.Memory, 0x8100);           // JRA $8110
        new byte[] { 0x9D, 0x9D, 0x9D, 0x9D }.CopyTo(bus.Memory, 0x8110); // NOPs, a word
        new byte[] { 0xAE, 0x12, 0x34 }.CopyTo(bus.Memory, 0x8113);     // LDW X,#$1234 across two words, at $8113
        var cpu = new Cpu(bus, 0x03FF) { PC = 0x8100 };
        cpu.Step();                                                    // the jump
        Assert.Equal(1 + 1, cpu.Step());                               // NOP: one cycle waiting for its word
        Assert.Equal(1, cpu.Step());                                   // the next NOPs are fetched
        Assert.Equal(1, cpu.Step());

        new byte[] { 0xCC, 0x81, 0x13 }.CopyTo(bus.Memory, 0x8117);     // JP $8113
        cpu.PC = 0x8117;
        cpu.Step();                                                    // the jump
        Assert.Equal(2 + 2, cpu.Step());                               // LDW X,# spans two words: waits for both
    }
}
