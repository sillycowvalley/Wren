using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Wren.Link;
using Wren.Script;

namespace Wren;

/// <summary>
/// Wren on Windows: programs are files on disk, settings are %AppData%\Wren\Settings.json, a
/// Thing is reached through an ST-LINK on WinUSB or a Pico on a serial port, and the other
/// screens open in real windows.
/// </summary>
public sealed class DesktopPlatform : IWrenPlatform
{
    public AppSettings Settings { get; } = AppSettings.Load(AppSettings.DefaultPath);

    public void SaveSettings() => Settings.Save(AppSettings.DefaultPath);

    public Kernel AssembleKernel(Board board, OledLink link = OledLink.Standard)
    {
        string firmware = Kernel.FindFirmwareFolder(AppContext.BaseDirectory)
            ?? throw new InvalidOperationException("The firmware folder was not found next to Wren.");
        return Kernel.Assemble(firmware, board, link);
    }

    public IProgramFiles Files { get; } = new DesktopFiles();

    public IWindows Windows { get; } = new DesktopWindows();

    public async Task<(IThingDebugger Debugger, string Through)> OpenThingAsync(Kernel kernel, string? last)
    {
        var (d, found) = await ThingDebugger.FindAsync(kernel, last);
        return (d, found.ToString()!);
    }

    public Task<(IThingDebugger Debugger, string Through)> OpenWren24Async(Kernel kernel, string? last)
    {
        var d = KernelDebugger.Find(kernel, last, out var found);
        return Task.FromResult<(IThingDebugger, string)>((d, found.Port));
    }

    public IReadOnlyList<ProgrammerInfo> FindProgrammers(out string? why) => ThingLink.Find(out why);

    public string NoProgrammerHelp =>
        "No programmer found. An ST-LINK shows in Device Manager under \"Universal Serial Bus devices\"; a Pico under \"Ports (COM & LPT)\".";

    public Task<ThingLink> OpenProgrammerAsync(ProgrammerInfo programmer) => ThingLink.OpenAsync(programmer);

    public HashSet<string>? SerialPortNames() => SerialPorts.Names();

    /// <summary>Opens the document from the repository (looking upward from Wren) or beside Wren, in Windows' viewer for it.</summary>
    public Task<string?> OpenDocumentAsync(TopLevel from, string relativePath)
    {
        string? found = FindBeside(relativePath);
        if (found == null) return Task.FromResult<string?>($"{Path.GetFileName(relativePath)} was not found beside Wren.");
        Process.Start(new ProcessStartInfo(found) { UseShellExecute = true });
        return Task.FromResult<string?>(null);
    }

    public async Task<(string Name, string Text)?> PickFirmwareImageAsync(TopLevel from)
    {
        // The folder an image was last chosen from, else Digicool's firmware fetched from GitHub.
        string? last = Settings.LastFirmwareFolder;
        string folder = last != null && Directory.Exists(last) ? last : DigicoolFolder;
        var start = Directory.Exists(folder) ? await from.StorageProvider.TryGetFolderFromPathAsync(folder) : null;
        var files = await from.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a firmware image to write to the Thing",
            SuggestedStartLocation = start,
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Firmware images") { Patterns = new[] { "*.s19", "*.hex", "*.ihx" } },
                new FilePickerFileType("All files") { Patterns = new[] { "*" } },
            },
        });
        string? chosen = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (chosen == null) return null;
        Settings.LastFirmwareFolder = Path.GetDirectoryName(Path.GetFullPath(chosen));
        SaveSettings();
        return (Path.GetFileName(chosen), await File.ReadAllTextAsync(chosen));
    }

    public string DigicoolFolder => DigicoolFirmware.DefaultFolder;

    public bool HasLogFolder => true;

    public void OpenLogFolder()
    {
        Directory.CreateDirectory(DiagnosticLog.DefaultFolder);
        Process.Start(new ProcessStartInfo(DiagnosticLog.DefaultFolder) { UseShellExecute = true });
    }

    public bool CanExit => true;

    /// <summary>The main window's title; set while the main view is being built, it is taken up when the window is.</summary>
    public void SetTitle(string title)
    {
        Title = title;
        if (MainWindow.Current is { } main) main.Title = title;
    }

    internal static string Title { get; private set; } = "Wren";

    public void ExtendFileMenu(MenuItem file, MainView view) { }

    /// <summary>A file in the repository (looking upward from Wren) or beside Wren.</summary>
    internal static string? FindBeside(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        return null;
    }
}

/// <summary>Programs as files on disk, by their full paths; another editor's save is noticed.</summary>
public sealed class DesktopFiles : IProgramFiles
{
    private FileSystemWatcher? watcher;

    /// <summary>The program open last time, else programs/OledThing/OledThing.bas (in the repository, else beside Wren).</summary>
    public string? First
    {
        get
        {
            string? last = SavedSettings.Current.LastFile is { } saved && File.Exists(saved) ? saved : null;
            return last ?? FindProgram(Path.Combine("OledThing", "OledThing.bas"));
        }
    }

    /// <summary>A program in the repository's programs folder, else the copy beside Wren.</summary>
    private static string? FindProgram(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Wren.sln")))
            {
                string inRepo = Path.Combine(dir.FullName, "programs", name);
                if (File.Exists(inRepo)) return inRepo;
            }
            dir = dir.Parent;
        }
        string beside = Path.Combine(AppContext.BaseDirectory, "programs", name);
        return File.Exists(beside) ? beside : null;
    }

    /// <summary>
    /// Where Open and Save As start: the open program's folder, else the last program's. Given
    /// no start, Windows reuses the folder of the last file dialog, which may be the Firmware
    /// window's.
    /// </summary>
    private static async Task<IStorageFolder?> ProgramFolder(TopLevel from, string? current)
    {
        string? file = current ?? SavedSettings.Current.LastFile;
        string? folder = file != null ? Path.GetDirectoryName(Path.GetFullPath(file)) : null;
        return folder != null && Directory.Exists(folder) ? await from.StorageProvider.TryGetFolderFromPathAsync(folder) : null;
    }

    public async Task<string?> PickToOpenAsync(TopLevel from, string? current)
    {
        var files = await from.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open a Wren BASIC program",
            SuggestedStartLocation = await ProgramFolder(from, current),
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Wren BASIC") { Patterns = new[] { "*.bas" } },
                new FilePickerFileType("All files") { Patterns = new[] { "*" } },
            },
        });
        string? chosen = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        return chosen == null ? null : Path.GetFullPath(chosen);
    }

    public async Task<string?> PickToSaveAsync(TopLevel from, string? current)
    {
        var file = await from.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the Wren BASIC program",
            SuggestedStartLocation = await ProgramFolder(from, current),
            SuggestedFileName = current != null ? Path.GetFileName(current) : "Program.bas",
            DefaultExtension = "bas",
            FileTypeChoices = new[] { new FilePickerFileType("Wren BASIC") { Patterns = new[] { "*.bas" } } },
        });
        string? chosen = file?.TryGetLocalPath();
        return chosen == null ? null : Path.GetFullPath(chosen);
    }

    public string Read(string id) => File.ReadAllText(id);

    public void Write(string id, string text) => File.WriteAllText(id, text);

    public void Watch(string? id, Action changed)
    {
        watcher?.Dispose();
        watcher = null;
        if (id == null) return;
        string? directory = Path.GetDirectoryName(Path.GetFullPath(id));
        if (directory == null) return;
        watcher = new FileSystemWatcher(directory, Path.GetFileName(id))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            EnableRaisingEvents = true,
        };
        watcher.Changed += (_, _) => changed();
        watcher.Created += (_, _) => changed();
        watcher.Renamed += (_, _) => changed();
    }

    public async Task<(string Name, string Text)?> PickTestbenchAsync(TopLevel from, string? current)
    {
        var files = await from.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open a testbench",
            SuggestedStartLocation = await ProgramFolder(from, current),
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Testbench") { Patterns = new[] { "*.bench" } },
                new FilePickerFileType("All files") { Patterns = new[] { "*" } },
            },
        });
        string? chosen = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        return chosen == null ? null : (Path.GetFileName(chosen), await File.ReadAllTextAsync(chosen));
    }
}
