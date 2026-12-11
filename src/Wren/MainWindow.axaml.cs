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

    /// <summary>The main view has shut down (ShutdownAsync): the window may close.</summary>
    private bool shutDown;

    /// <summary>ShutdownAsync is running.</summary>
    private bool shuttingDown;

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
        // The window stays open, the UI thread free, until the view has shut down (it lets any
        // Thing go, and that work reports back on the UI thread); then it closes for real.
        Closing += async (_, e) =>
        {
            if (shutDown)
            {
                SavedSettings.Current.MainWindow = layout.Placement;
                return;
            }
            e.Cancel = true;
            if (shuttingDown) return;
            if (!closeConfirmed && !await View.MayCloseAsync()) return;
            closeConfirmed = true;
            shuttingDown = true;
            try
            {
                await View.ShutdownAsync();
            }
            finally
            {
                shutDown = true;
                Close();
            }
        };
        Closed += (_, _) => SavedSettings.Save();
    }

    public MainView View { get; }

    /// <summary>The main window, once built.</summary>
    internal static MainWindow? Current { get; private set; }
}
