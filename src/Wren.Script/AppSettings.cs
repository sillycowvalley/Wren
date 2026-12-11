using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wren.Script;

/// <summary>Which board the app simulates.</summary>
public enum BoardChoice
{
    Thing,
    DevelopmentBoard,
    LedThing,

    /// <summary>Wren 24 with Wren 24's kernel: USB debugging, D5 and D6 the serial lines (6 inputs).</summary>
    Wren24,

    /// <summary>Wren 24 with the OLED Thing's kernel: all eight inputs, programmed over SWIM.</summary>
    Wren24Inputs,
}

/// <summary>Where Start runs the program (Debug → Target).</summary>
public enum RunTarget
{
    Emulator,
    Thing,

    /// <summary>Wren 24 on its USB serial port, through its kernel: no programmer.</summary>
    Wren24Usb,
}

/// <summary>Where a window was and how big, in its normal (not maximised) state.</summary>
public sealed class WindowPlacement
{
    /// <summary>Left edge in screen pixels; null when not known.</summary>
    public int? X { get; set; }

    /// <summary>Top edge in screen pixels; null when not known.</summary>
    public int? Y { get; set; }

    /// <summary>Client width in device-independent units.</summary>
    public double Width { get; set; }

    /// <summary>Client height in device-independent units.</summary>
    public double Height { get; set; }

    public bool Maximized { get; set; }
}

/// <summary>A rectangle in screen pixels, such as a monitor's working area.</summary>
public readonly record struct ScreenRect(int X, int Y, int Width, int Height);

/// <summary>
/// The app's layout and small choices, kept from one run to the next in one JSON file.
/// A missing or unreadable file gives the defaults.
/// </summary>
public sealed class AppSettings
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public WindowPlacement? MainWindow { get; set; }

    public WindowPlacement? ProgrammerWindow { get; set; }

    public WindowPlacement? WearWindow { get; set; }

    /// <summary>Width of the main window's right-hand column (Now, Variables, Messages); null for the default.</summary>
    public double? SidePanelWidth { get; set; }

    public BoardChoice Board { get; set; } = BoardChoice.Thing;

    /// <summary>The OLED link's speed the kernels are built for: the emulator's and Install kernel's.</summary>
    public OledLink OledLink { get; set; } = OledLink.Standard;

    /// <summary>Where Start runs the program: the emulator, or a real Thing through the programmer.</summary>
    public RunTarget Target { get; set; } = RunTarget.Emulator;

    /// <summary>The programmer last connected to, as the Firmware window names it.</summary>
    public string? LastProgrammer { get; set; }

    /// <summary>The serial port Wren 24 answered on last.</summary>
    public string? LastWren24Port { get; set; }

    /// <summary>View → Dark Mode: the dark version of the Windows 7 look, which Wren starts in.</summary>
    public bool DarkMode { get; set; } = true;

    /// <summary>View → Large Emulator: the emulated board at its large size (the OLED 7 screen pixels to a pixel); otherwise compact (5).</summary>
    public bool LargeBoard { get; set; }

    /// <summary>Tools → Diagnostic log: each run writes its session to a file in DiagnosticLog.DefaultFolder.</summary>
    public bool DiagnosticLog { get; set; }

    /// <summary>The program file last opened.</summary>
    public string? LastFile { get; set; }

    /// <summary>Each program file's breakpoint lines, by the file's path: a file opened again gets its own back.</summary>
    public Dictionary<string, List<int>> Breakpoints { get; set; } = new();

    /// <summary>The breakpoint lines saved for a program file; none for an untitled program.</summary>
    public IReadOnlyList<int> BreakpointsFor(string? file) =>
        file != null && Breakpoints.TryGetValue(file, out var lines) ? lines : Array.Empty<int>();

    /// <summary>Saves a program file's breakpoint lines (none forgets the file). An untitled program keeps none.</summary>
    public void RememberBreakpoints(string? file, IEnumerable<int> lines)
    {
        if (file == null) return;
        var sorted = lines.Distinct().OrderBy(l => l).ToList();
        if (sorted.Count == 0) Breakpoints.Remove(file);
        else Breakpoints[file] = sorted;
    }

    /// <summary>The folder Write image… last wrote an image from (the Firmware window starts there).</summary>
    public string? LastFirmwareFolder { get; set; }

    /// <summary>%AppData%\Wren\Settings.json (beside Wren if there is no app-data folder).</summary>
    public static string DefaultPath
    {
        get
        {
            string folder = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrEmpty(folder)) folder = AppContext.BaseDirectory;
            return Path.Combine(folder, "Wren", "Settings.json");
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    /// <summary>The settings in json, or the defaults if it is not valid.</summary>
    public static AppSettings FromJson(string json)
    {
        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(json, Options) ?? new AppSettings();
            if (!Enum.IsDefined(settings.Board)) settings.Board = BoardChoice.Thing;
            if (!Enum.IsDefined(settings.OledLink)) settings.OledLink = OledLink.Standard;
            if (!Enum.IsDefined(settings.Target)) settings.Target = RunTarget.Emulator;
            return settings;
        }
        catch (JsonException)
        {
            return new AppSettings();
        }
    }

    /// <summary>The settings in the file, or the defaults if it is missing or bad.</summary>
    public static AppSettings Load(string path)
    {
        try
        {
            return File.Exists(path) ? FromJson(File.ReadAllText(path)) : new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    /// <summary>Writes the file (through a temporary file, so a failed write leaves the old one). Never throws.</summary>
    public bool Save(string path)
    {
        try
        {
            string? folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, ToJson());
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// True when enough of a window's title bar, at (x, y) and width pixels wide, lies on one of
    /// the working areas for it to be seen and dragged.
    /// </summary>
    public static bool IsOnScreen(int x, int y, int width, IEnumerable<ScreenRect> workingAreas)
    {
        const int TitleHeight = 30, MinimumWide = 60, MinimumHigh = 20;
        foreach (var area in workingAreas)
        {
            int left = Math.Max(x, area.X);
            int right = Math.Min(x + width, area.X + area.Width);
            int top = Math.Max(y, area.Y);
            int bottom = Math.Min(y + TitleHeight, area.Y + area.Height);
            if (right - left >= MinimumWide && bottom - top >= MinimumHigh) return true;
        }
        return false;
    }
}
