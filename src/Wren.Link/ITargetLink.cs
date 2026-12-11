namespace Wren.Link;

/// <summary>
/// A programmer that speaks SWIM to the target: an ST-LINK V2 (<see cref="StLink"/>) or a
/// Raspberry Pi Pico running Wren's sketch (<see cref="PicoLink"/>). <see cref="SwimTarget"/>
/// does the rest through these few operations. They are asynchronous so a browser, whose USB
/// calls are, can drive them on its single thread.
/// </summary>
public interface ITargetLink : IDisposable
{
    /// <summary>Waits between steps; tests set it to return at once.</summary>
    Func<int, Task> Delay { get; set; }

    /// <summary>Whether this programmer can switch SWIM to high speed when the target offers it.</summary>
    bool OffersHighSpeed { get; }

    /// <summary>Gets the programmer ready for SWIM.</summary>
    Task EnterSwimModeAsync();

    /// <summary>Lets go of the target's lines.</summary>
    Task LeaveSwimModeAsync();

    /// <summary>Holds NRST low.</summary>
    Task AssertResetAsync();

    /// <summary>Releases NRST.</summary>
    Task DeassertResetAsync();

    /// <summary>The SWIM entry sequence and the target's synchronisation reply.</summary>
    Task EnterSequenceAsync();

    /// <summary>Resets SWIM communication (before a change of speed).</summary>
    Task ResetSwimAsync();

    /// <summary>SWIM's SRST command: resets the target if SWIM_CSR allows it.</summary>
    Task GenerateResetAsync();

    Task SetHighSpeedAsync(bool high);

    /// <summary>Writes bytes to the target's memory (a block at most).</summary>
    Task WriteMemoryAsync(int address, ReadOnlyMemory<byte> data);

    Task<byte[]> ReadMemoryAsync(int address, int length);
}
