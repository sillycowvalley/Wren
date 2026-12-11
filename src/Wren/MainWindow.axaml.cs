using Avalonia.Controls;

namespace Wren;

/// <summary>
/// Wren's main window on Windows: it holds the main view (src/Wren.Ui), puts itself back where
/// it was, and asks about unsaved edits before it closes.
/// </summary>
public partial class MainWindow : Window
{
    private readonly WindowLayout layout;
    private bool closeConfirmed;

    public MainWindow() : this(null) { }

    public MainWindow(string? startPath)
    {
        InitializeComponent();
        layout = new WindowLayout(this, SavedSettings.Current.MainWindow);
        View = new MainView(startPath);
        Content = View;
        Current = this;
        Title = DesktopPlatform.Title;
        View.ExitRequested += () =>
        {
            closeConfirmed = true;
            Close();
        };
        Closing += async (_, e) =>
        {
            if (!closeConfirmed)
            {
                e.Cancel = true;
                if (await View.MayCloseAsync())
                {
                    closeConfirmed = true;
                    Close();
                }
                return;
            }
            SavedSettings.Current.MainWindow = layout.Placement;
        };
        Closed += (_, _) =>
        {
            // Closing waits for the Thing as before; the work runs on a worker thread so it cannot wait on the UI thread itself.
            Task.Run(View.ShutdownAsync).GetAwaiter().GetResult();
            SavedSettings.Save();
        };
    }

    public MainView View { get; }

    /// <summary>The main window, once built.</summary>
    internal static MainWindow? Current { get; private set; }
}
