using Wren.Emu;

namespace Wren.Script.Tests;

/// <summary>
/// The development board's OLED module is mounted the other way up from the OLED board's
/// (docs/DevelopmentBoard.md): FLIP TRUE shows on it what the OLED board shows without FLIP.
/// </summary>
public class DevelopmentBoardTests
{
    private const string Picture = "ON START\n  CLS\n  FILL 0, 0, 16, 8\n  SHOW\nEND ON\n";

    private static string Panel(bool developmentBoard, string source)
    {
        var s = new ThingSession(Run.Kernel, developmentBoard ? DeviceInfo.Stm8s103f3 : DeviceInfo.Stm8s003f3,
            developmentBoard: developmentBoard);
        Assert.True(s.Upload(source).Success);
        s.RunFree(0.05);
        return s.Oled!.Oled.PanelText();
    }

    [Fact]
    public void FlipTrueShowsTheOledBoardsPictureUpright()
    {
        string thing = Panel(false, Picture);
        Assert.Equal('#', thing.Split('\n')[0][0]);                     // the block at the top left
        Assert.Equal(thing, Panel(true, Picture.Replace("  CLS", "  FLIP TRUE\n  CLS")));
    }

    [Fact]
    public void WithoutFlipItShowsUpsideDown()
    {
        string dev = Panel(true, Picture).TrimEnd('\n');
        var rows = dev.Split('\n');
        Assert.Equal('#', rows[^1][^1]);                                 // the block at the bottom right
        Assert.Equal('.', rows[0][0]);
    }
}
