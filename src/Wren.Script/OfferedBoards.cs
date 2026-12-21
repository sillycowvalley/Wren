namespace Wren.Script;

/// <summary>
/// Which boards the app offers: in the Board menu, Debug → Target, the Firmware window and the
/// settings it starts from. Every app offers Digicool's two boards, the OLED Thing and the LED
/// Thing. The Windows app also offers Wren 24 (both its modes and its USB target), which the
/// browser does not. The development board stays in the code, the emulator, the kernel and the
/// tests, but no app shows it.
/// </summary>
public static class OfferedBoards
{
    /// <summary>
    /// The development switch. False (a release): the development board is hidden. True: every
    /// board is offered. A static readonly field rather than a const, so the code for the hidden
    /// boards still compiles without unreachable-code warnings.
    /// </summary>
    public static readonly bool ShowUnfinishedBoards = false;

    /// <summary>
    /// Wren 24 is offered. The Windows app sets it as it starts (src/Wren/App.axaml.cs); the
    /// browser leaves it false, as it cannot reach a serial port.
    /// </summary>
    public static bool ShowWren24 { get; set; }

    private static readonly BoardChoice[] Released = { BoardChoice.Thing, BoardChoice.LedThing };

    private static readonly BoardChoice[] WithWren24 = { BoardChoice.Thing, BoardChoice.LedThing, BoardChoice.Wren24, BoardChoice.Wren24Inputs };

    private static readonly RunTarget[] ReleasedTargets = { RunTarget.Emulator, RunTarget.Thing };

    /// <summary>The boards offered: the two released ones, those and Wren 24, or with unfinished every board.</summary>
    public static IReadOnlyList<BoardChoice> Boards(bool unfinished, bool wren24 = false) =>
        unfinished ? Enum.GetValues<BoardChoice>() : wren24 ? WithWren24 : Released;

    /// <summary>The Debug → Target choices offered: Wren 24 on USB only with Wren 24 or unfinished boards.</summary>
    public static IReadOnlyList<RunTarget> Targets(bool unfinished, bool wren24 = false) =>
        unfinished || wren24 ? Enum.GetValues<RunTarget>() : ReleasedTargets;

    /// <summary>True when the app offers the board under the switches.</summary>
    public static bool IsOffered(BoardChoice board) => Boards(ShowUnfinishedBoards, ShowWren24).Contains(board);

    /// <summary>True when the app offers the target under the switches.</summary>
    public static bool IsOffered(RunTarget target) => Targets(ShowUnfinishedBoards, ShowWren24).Contains(target);

    /// <summary>True when the app offers the kernel's board (Board.Wren24 only where Wren 24 is offered).</summary>
    public static bool IsOffered(Board board) =>
        board is Board.OledThing or Board.LedThing || (board == Board.Wren24 && ShowWren24) || ShowUnfinishedBoards;

    /// <summary>The kernels' boards offered (the browser's File → Examples has a folder for each that has programs).</summary>
    public static IReadOnlyList<Board> KernelBoards() => Enum.GetValues<Board>().Where(b => b != Board.Unknown && IsOffered(b)).ToList();

    /// <summary>A kernel's board as the app names it.</summary>
    public static string Name(Board board) => board switch
    {
        Board.LedThing => "LED Thing",
        Board.Wren24 => "Wren 24",
        _ => "OLED Thing",
    };

    /// <summary>The board, or the OLED Thing when it is not offered (say from saved settings).</summary>
    public static BoardChoice OrDefault(BoardChoice board) => IsOffered(board) ? board : BoardChoice.Thing;

    /// <summary>The target, or the emulator when it is not offered.</summary>
    public static RunTarget OrDefault(RunTarget target) => IsOffered(target) ? target : RunTarget.Emulator;
}
