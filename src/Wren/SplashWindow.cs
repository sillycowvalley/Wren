using Avalonia.Controls;

namespace Wren;

/// <summary>The start-up screen on Windows, shown while the main window is being built.</summary>
public sealed class SplashWindow : Window
{
    public SplashWindow()
    {
        Title = "Wren";
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://Wren/Assets/wren.ico")));
        Width = 480;
        Height = 300;
        CanResize = false;
        SystemDecorations = SystemDecorations.None;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = new SplashView();
    }
}
