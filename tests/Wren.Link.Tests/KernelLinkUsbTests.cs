using Wren.Script;
using Xunit;

namespace Wren.Link.Tests;

/// <summary>What the Firmware window reads from a Wren 24 over its USB port, and how Wren finds the port.</summary>
public class KernelLinkUsbTests
{
    private static Kernel Kernel => FakeWren24.Kernel;

    private static CompiledProgram Program()
    {
        var program = Compiler.Compile("DIM n\nON EVERY 5\n n = n + 1\nEND ON\n", Board.Wren24);
        Assert.True(program.Success);
        return program;
    }

    /// <summary>The board's kernel with one byte changed, as another build's code differs.</summary>
    private static void ChangeTheKernel(FakeWren24 fake)
    {
        int address = Kernel.Symbol("msg_noprog") + 5;            // a letter of "No program", which never runs here
        fake.Board.Mcu.Load(new Dictionary<int, byte> { [address] = (byte)(fake.Board.Mcu.Read(address) ^ 0x20) });
    }

    [Fact]
    public void StatusOfTheSameBuild()
    {
        var program = Program();
        var status = new KernelLink(new FakeWren24(program)).ReadStatus(Kernel);
        Assert.Equal(0, status.KernelBlocksDiffering);
        Assert.Equal(program.Image.Length, status.ProgramLength);
        Assert.Equal(640, status.Hello.Info!.EepromSize);
    }

    [Fact]
    public void AnotherBuildOfTheSameVersionIsSeen()
    {
        var fake = new FakeWren24(Program());
        ChangeTheKernel(fake);
        Assert.Equal(1, new KernelLink(fake).ReadStatus(Kernel).KernelBlocksDiffering);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StartingAProgramWarnsOnlyOfAnotherBuild(bool changed)
    {
        var fake = new FakeWren24();
        if (changed) ChangeTheKernel(fake);
        var debugger = KernelDebugger.Attach(new KernelLink(fake), Kernel);
        var said = new List<string>();
        debugger.Progress += said.Add;
        debugger.Start(Program(), debug: false);
        Assert.Equal(changed, said.Any(s => s.Contains("another build", StringComparison.Ordinal)));
        Assert.Contains(said, s => s.StartsWith("Uploaded", StringComparison.Ordinal));
    }

    [Fact]
    public void WearIsReadWhileTheProgramRuns()
    {
        var program = Program();
        var fake = new FakeWren24(program);
        int cycles = fake.Board.Mcu.FlashBlockCycles.Sum();
        var wear = new KernelLink(fake).ReadWear();
        Assert.Equal(38, wear.WriteCounts.Count);
        Assert.Equal(1, wear.Uploads);
        Assert.Equal(program.Image, wear.Program);
        Assert.All(wear.ProgramBlocks, b => Assert.Equal(1, wear.WriteCounts[b]));
        Assert.Equal(Board.Wren24, wear.Board);
        Assert.Equal(cycles, fake.Board.Mcu.FlashBlockCycles.Sum());     // nothing written
        int n = Kernel.Symbol("VARS") + 1;
        byte before = fake.Board.Mcu.Read(n);
        fake.Pass(0.1);
        Assert.NotEqual(before, fake.Board.Mcu.Read(n));
        Assert.Equal(0, fake.Resets);
    }

    /// <summary>A port with no Wren 24 behind it: it refuses writes (a Bluetooth port) or answers nothing.</summary>
    private sealed class DeadPort : IKernelPort
    {
        private readonly bool refuses;
        private long now;

        public DeadPort(string name, bool refuses)
        {
            Name = name;
            this.refuses = refuses;
        }

        public string Name { get; }
        public bool Vanished => false;
        public bool Closed { get; private set; }
        public long Milliseconds => now;

        public void Write(byte[] data)
        {
            if (refuses) throw new LinkException($"{Name} did not take what Wren sent");
        }

        public int Read(byte[] buffer, int timeoutMs)
        {
            now += Math.Max(1, timeoutMs);
            return 0;
        }

        public void PulseReset() { }
        public void Dispose() => Closed = true;
    }

    private static KernelPortInfo[] Ports(params string[] names) => names.Select(n => new KernelPortInfo(n, false)).ToArray();

    [Fact]
    public void FindGoesPastPortsThatDoNotAnswer()
    {
        var bluetooth = new DeadPort("COM3", refuses: true);
        var silent = new DeadPort("COM8", refuses: false);
        var debugger = KernelDebugger.Find(Kernel, Ports("COM3", "COM8", "COM24"),
            port => port == "COM3" ? bluetooth : port == "COM8" ? silent : new FakeWren24(), out var found);
        Assert.NotNull(debugger);
        Assert.Equal("COM24", found.Port);
        Assert.True(bluetooth.Closed);
        Assert.True(silent.Closed);
    }

    [Fact]
    public void FindNamesEveryPortThatDidNotAnswer()
    {
        var ex = Assert.Throws<LinkException>(() => KernelDebugger.Find(Kernel, Ports("COM13", "COM3"),
            port => new DeadPort(port, refuses: port == "COM3"), out _));
        Assert.Contains("did not answer on COM13, COM3", ex.Message);
    }

    [Fact]
    public void TheBoardIsNamedWren24() =>
        Assert.Contains("for Wren 24,", KernelInfo.Of(Kernel.Image)!.ToString());
}
