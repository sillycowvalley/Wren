using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Browser;
using Avalonia.Media.Fonts;

[assembly: SupportedOSPlatform("browser")]

namespace Wren;

internal static class Program
{
    private static async Task Main(string[] args)
    {
        Host.Platform = new BrowserPlatform(await WebUsbPipe.SupportedAsync());
        SplashView.Version = SplashView.VersionOf(typeof(Program).Assembly);
        Wren.Script.DiagnosticLog.AppVersion = SplashView.BuildOf(typeof(Program).Assembly);
        await AppBuilder.Configure<App>()
            .WithInterFont()
            .ConfigureFonts(fonts => fonts.AddFontCollection(new EmbeddedFontCollection(new Uri("fonts:Wren"), new Uri("avares://Wren.Browser/Assets/Fonts"))))
            .StartBrowserAppAsync("out");
    }
}
