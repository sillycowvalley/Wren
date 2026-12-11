using Avalonia.Controls;

namespace Wren;

/// <summary>
/// A window on Windows for one of Wren's other screens (the Firmware and Wear windows, the
/// dialogs): it takes the screen's title and size, puts itself back where it was if the
/// screen keeps a placement, and closes when the screen asks.
/// </summary>
public sealed class HostWindow : Window
{
    private readonly HostedView view;
    private readonly WindowLayout? layout;

    public HostWindow(HostedView view)
    {
        this.view = view;
        Title = view.Title;
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://Wren/Assets/wren.ico")));
        Content = view;
        CanResize = view.Resizable;
        MinWidth = view.MinimumSize.Width;
        MinHeight = view.MinimumSize.Height;
        Width = view.OpenSize.Width;
        if (double.IsNaN(view.OpenSize.Height)) SizeToContent = SizeToContent.Height;
        else Height = view.OpenSize.Height;
        if (!view.Resizable) ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        if (view.KeepsPlacement) layout = new WindowLayout(this, view.Placement);
        view.CloseRequested += Close;
        view.ActivateRequested += Activate;
        Closing += (_, _) =>
        {
            if (layout != null) view.Placement = layout.Placement;
        };
        Closed += (_, _) =>
        {
            view.CloseRequested -= Close;
            view.OnHostClosed();
            SavedSettings.Save();
        };
    }
}

/// <summary>Wren's other windows on Windows: real windows, owned by the main window.</summary>
public sealed class DesktopWindows : IWindows
{
    private static Window? Owner =>
        (Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Windows
            .LastOrDefault(w => w.IsActive) ?? MainWindowOf();

    private static Window? MainWindowOf() =>
        (Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow;

    public async Task ShowDialogAsync(HostedView content)
    {
        var window = new HostWindow(content);
        if (content.Borderless) window.SystemDecorations = SystemDecorations.None;
        if (Owner is { } owner) await window.ShowDialog(owner);
        else
        {
            var closed = new TaskCompletionSource();
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            await closed.Task;
        }
    }

    public void Show(HostedView content)
    {
        var window = new HostWindow(content);
        if (MainWindowOf() is { } owner) window.Show(owner);
        else window.Show();
    }
}
