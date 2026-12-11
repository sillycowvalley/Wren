using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Browser;

[assembly: SupportedOSPlatform("browser")]

namespace Wren;

internal static class Program
{
    private static async Task Main(string[] args)
    {
        Host.Platform = new BrowserPlatform(await WebUsbPipe.SupportedAsync());
        SplashView.Version = SplashView.VersionOf(typeof(Program).Assembly);
        await AppBuilder.Configure<App>().WithInterFont().StartBrowserAppAsync("out");
    }
}
