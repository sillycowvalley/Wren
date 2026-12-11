namespace Wren.Script;

/// <summary>
/// Which boards the app offers: in the Board menu, Debug → Target, the Firmware window and the
/// settings it starts from. A release offers Digicool's two boards, the OLED Thing and the
/// LED Thing. The other boards (Wren 24 in both its modes and the development board) stay in
/// the code, the emulator, the kernel and the tests, but the app does not show them.
/// </summary>
public static class OfferedBoards
{
    /// <summary>
    /// The release switch. False (a release): the app offers only the OLED Thing and the LED
    /// Thing. True (development): it offers every board. A static readonly field rather than a
    /// const, so the code for the hidden boards still compiles without unreachable-code warnings.
    /// </summary>
    public static readonly bool ShowUnfinishedBoards = false;

    private static readonly BoardChoice[] Released = { BoardChoice.Thing, BoardChoice.LedThing };

    private static readonly RunTarget[] ReleasedTargets = { RunTarget.Emulator, RunTarget.Thing };

    /// <summary>The boards offered: the two released ones, or with unfinished every board.</summary>
    public static IReadOnlyList<BoardChoice> Boards(bool unfinished) => unfinished ? Enum.GetValues<BoardChoice>() : Released;

    /// <summary>The Debug → Target choices offered: Wren 24 on USB only with unfinished boards.</summary>
    public static IReadOnlyList<RunTarget> Targets(bool unfinished) => unfinished ? Enum.GetValues<RunTarget>() : ReleasedTargets;

    /// <summary>True when the app offers the board under the release switch.</summary>
    public static bool IsOffered(BoardChoice board) => Boards(ShowUnfinishedBoards).Contains(board);

    /// <summary>True when the app offers the target under the release switch.</summary>
    public static bool IsOffered(RunTarget target) => Targets(ShowUnfinishedBoards).Contains(target);

    /// <summary>True when the app offers the kernel's board (Board.Wren24 is hidden in a release).</summary>
    public static bool IsOffered(Board board) => board is Board.OledThing or Board.LedThing || ShowUnfinishedBoards;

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
