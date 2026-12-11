namespace Wren.Script.Tests;

/// <summary>The release switch: a release offers Digicool's two boards only.</summary>
public class OfferedBoardsTests
{
    [Fact]
    public void TheReleaseOffersExactlyTheTwoDigicoolBoards()
    {
        Assert.Equal(new[] { BoardChoice.Thing, BoardChoice.LedThing }, OfferedBoards.Boards(unfinished: false));
        Assert.Equal(new[] { RunTarget.Emulator, RunTarget.Thing }, OfferedBoards.Targets(unfinished: false));
    }

    [Fact]
    public void TheSwitchIsSetForARelease() =>
        Assert.False(OfferedBoards.ShowUnfinishedBoards,
            "OfferedBoards.ShowUnfinishedBoards is true: set it back to false before a release.");

    [Fact]
    public void UnderTheSwitchTheAppOffersTheTwoBoards()
    {
        Assert.Equal(new[] { BoardChoice.Thing, BoardChoice.LedThing }, Enum.GetValues<BoardChoice>().Where(OfferedBoards.IsOffered));
        Assert.Equal(new[] { RunTarget.Emulator, RunTarget.Thing }, Enum.GetValues<RunTarget>().Where(OfferedBoards.IsOffered));
        Assert.Equal(new[] { Board.OledThing, Board.LedThing }, Enum.GetValues<Board>().Where(OfferedBoards.IsOffered));
        Assert.Equal(new[] { Board.OledThing, Board.LedThing }, OfferedBoards.KernelBoards());
    }

    [Fact]
    public void DevelopmentOffersEveryBoard()
    {
        Assert.Equal(Enum.GetValues<BoardChoice>(), OfferedBoards.Boards(unfinished: true));
        Assert.Equal(Enum.GetValues<RunTarget>(), OfferedBoards.Targets(unfinished: true));
    }

    [Theory]
    [InlineData(BoardChoice.DevelopmentBoard)]
    [InlineData(BoardChoice.Wren24)]
    [InlineData(BoardChoice.Wren24Inputs)]
    public void SettingsNamingAHiddenBoardFallBackToTheOledBoard(BoardChoice saved)
    {
        var settings = AppSettings.FromJson(new AppSettings { Board = saved, Target = RunTarget.Wren24Usb }.ToJson());
        Assert.Equal(BoardChoice.Thing, OfferedBoards.OrDefault(settings.Board));
        Assert.Equal(RunTarget.Emulator, OfferedBoards.OrDefault(settings.Target));
    }

    [Fact]
    public void OfferedChoicesAreKept()
    {
        Assert.Equal(BoardChoice.LedThing, OfferedBoards.OrDefault(BoardChoice.LedThing));
        Assert.Equal(RunTarget.Thing, OfferedBoards.OrDefault(RunTarget.Thing));
    }
}
