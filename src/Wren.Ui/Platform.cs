using Avalonia.Controls;
using Wren.Link;
using Wren.Script;

namespace Wren;

/// <summary>
/// What differs between Wren on Windows (src/Wren) and Wren in the browser (src/Wren.Browser):
/// where programs and settings are kept, how windows open, and how a Thing is reached. The
/// screens in this library (MainView, FirmwareView, WearView, the dialogs) are the same in both
/// and reach the rest only through this.
/// </summary>
public interface IWrenPlatform
{
    /// <summary>The settings, read once at start.</summary>
    AppSettings Settings { get; }

    void SaveSettings();

    /// <summary>The kernel for a board. Throws InvalidOperationException or IOException when it cannot be had.</summary>
    Kernel AssembleKernel(Board board, OledLink link = OledLink.Standard);

    /// <summary>Where programs are opened from and saved to.</summary>
    IProgramFiles Files { get; }

    /// <summary>How the other windows and the dialogs open.</summary>
    IWindows Windows { get; }

    /// <summary>
    /// A debugger on the Thing on the programmer, for the main window's Thing target: the
    /// programmer that worked last if it is there, else the first that answers. Through names
    /// the programmer, for the settings and for Messages.
    /// </summary>
    Task<(IThingDebugger Debugger, string Through)> OpenThingAsync(Kernel kernel, string? last);

    /// <summary>A debugger on Wren 24 over its USB serial port (Windows only).</summary>
    Task<(IThingDebugger Debugger, string Through)> OpenWren24Async(Kernel kernel, string? last);

    /// <summary>The programmers the Firmware window lists; why, when none is found and that has a reason.</summary>
    IReadOnlyList<ProgrammerInfo> FindProgrammers(out string? why);

    /// <summary>What to do when no programmer is found, for the Firmware window's log.</summary>
    string NoProgrammerHelp { get; }

    Task<ThingLink> OpenProgrammerAsync(ProgrammerInfo programmer);

    /// <summary>The serial ports present now, which the Firmware window watches; null where there are none to watch.</summary>
    HashSet<string>? SerialPortNames();

    /// <summary>Opens one of the repository's documents (such as docs/Infographics/...png); the reason it could not, or null.</summary>
    Task<string?> OpenDocumentAsync(TopLevel from, string relativePath);

    /// <summary>
    /// Asks for a firmware image (.s19 or .hex) to write: on Windows from disk, starting in the
    /// folder of Digicool's firmware fetched from GitHub. Null when none was chosen.
    /// </summary>
    Task<(string Name, string Text)?> PickFirmwareImageAsync(TopLevel from);

    /// <summary>The folder Digicool's firmware is fetched into, for the Firmware window.</summary>
    string DigicoolFolder { get; }

    /// <summary>Windows has a folder of diagnostic logs to open; the browser does not.</summary>
    bool HasLogFolder { get; }

    void OpenLogFolder();

    /// <summary>File → Exit is offered (Windows); a browser tab is closed by the browser.</summary>
    bool CanExit { get; }

    /// <summary>Sets the window's (or the browser tab's) title.</summary>
    void SetTitle(string title);

    /// <summary>Adds what only this platform's File menu has (the browser's Examples, Download and Upload).</summary>
    void ExtendFileMenu(MenuItem file, MainView view);
}

/// <summary>
/// Programs by an id: on Windows a file's full path, in the browser a program's name. Either
/// way Path.GetFileName of it is the name shown.
/// </summary>
public interface IProgramFiles
{
    /// <summary>The program to open at start: the one open last, else the board's own program.</summary>
    string? First { get; }

    /// <summary>Asks which program to open. Null when none was chosen.</summary>
    Task<string?> PickToOpenAsync(TopLevel from, string? current);

    /// <summary>Asks for a name to save as. Null when none was chosen.</summary>
    Task<string?> PickToSaveAsync(TopLevel from, string? current);

    /// <summary>The program's text. Throws IOException when it cannot be read.</summary>
    string Read(string id);

    /// <summary>Saves the program's text. Throws IOException or UnauthorizedAccessException when it cannot.</summary>
    void Write(string id, string text);

    /// <summary>Calls changed when the program changes outside Wren (Windows: another editor saved it).</summary>
    void Watch(string? id, Action changed);

    /// <summary>Asks for a testbench file. Null when none was chosen.</summary>
    Task<(string Name, string Text)?> PickTestbenchAsync(TopLevel from, string? current);
}

/// <summary>
/// The Firmware and Wear windows and the dialogs: real windows on Windows, panels over the
/// page in the browser, with the same content.
/// </summary>
public interface IWindows
{
    /// <summary>Shows content in a modal dialog with the title, until the content asks to close.</summary>
    Task ShowDialogAsync(HostedView content);

    /// <summary>Shows content in a window that stays open beside the main one.</summary>
    void Show(HostedView content);
}

/// <summary>
/// A screen that a window or a panel hosts: its title, the size it opens at, and a request to
/// close. Closed is raised once the host has closed it.
/// </summary>
public abstract class HostedView : UserControl
{
    public string Title { get; protected set; } = "Wren";

    /// <summary>The size it opens at; a height of NaN fits the content.</summary>
    public Avalonia.Size OpenSize { get; protected set; } = new(640, 480);

    /// <summary>The smallest size it may be made.</summary>
    public Avalonia.Size MinimumSize { get; protected set; } = new(320, 200);

    public bool Resizable { get; protected set; } = true;

    /// <summary>It has its own border and no caption bar (the splash screen and About).</summary>
    public bool Borderless { get; protected set; }

    /// <summary>It keeps its window's placement in the settings (Placement), so it opens where it was.</summary>
    public virtual bool KeepsPlacement => false;

    /// <summary>Its saved placement (WindowPlacement in the settings), when it keeps one.</summary>
    public virtual WindowPlacement? Placement { get => null; set { } }

    /// <summary>The content asks its host to close it.</summary>
    public event Action? CloseRequested;

    /// <summary>The host closed it.</summary>
    public event Action? Closed;

    /// <summary>The host asks to bring it to the front.</summary>
    public event Action? ActivateRequested;

    protected void RequestClose() => CloseRequested?.Invoke();

    public void Close() => CloseRequested?.Invoke();

    public void Activate() => ActivateRequested?.Invoke();

    /// <summary>Called by the host once it has closed.</summary>
    public void OnHostClosed()
    {
        Closing();
        Closed?.Invoke();
    }

    /// <summary>Last work before closing (letting a Thing go, keeping the layout).</summary>
    protected virtual void Closing() { }
}

/// <summary>The platform for this run, set by the app before the first screen opens.</summary>
public static class Host
{
    private static IWrenPlatform? platform;

    public static IWrenPlatform Platform
    {
        get => platform ?? throw new InvalidOperationException("The app has not set its platform");
        set => platform = value;
    }
}

/// <summary>The settings for this run: read once at start, saved through the platform.</summary>
public static class SavedSettings
{
    public static AppSettings Current => Host.Platform.Settings;

    public static void Save() => Host.Platform.SaveSettings();
}
