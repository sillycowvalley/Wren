using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;

namespace Wren;

/// <summary>Wren in the browser: the main view fills the page, with the other windows as panels over it.</summary>
public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        RequestedThemeVariant = SavedSettings.Current.DarkMode ? ThemeVariant.Dark : ThemeVariant.Light;
        if (ApplicationLifetime is ISingleViewApplicationLifetime single)
        {
            var platform = (BrowserPlatform)Host.Platform;
            var view = new MainView();
            BrowserPage.View = view;
            var shell = new BrowserShell(view);
            platform.Overlays.Attach(shell);
            platform.KeepSettingsSaved();
            single.MainView = shell;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
