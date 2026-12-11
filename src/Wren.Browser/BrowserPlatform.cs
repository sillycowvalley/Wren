using System.Runtime.InteropServices.JavaScript;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Wren.Link;
using Wren.Script;

namespace Wren;

/// <summary>The browser's one programmer: an ST-LINK on USB, which the browser asks for when connecting.</summary>
public sealed record WebUsbProgrammerInfo : ProgrammerInfo
{
    public override string ToString() => "ST-LINK on USB (the browser asks which)";
}

/// <summary>
/// Wren in the browser: programs and settings kept in the browser's local storage, the kernel
/// and the examples carried inside Wren, a Thing reached through an ST-LINK over WebUSB, and
/// the other windows drawn as panels over the page.
/// </summary>
public sealed class BrowserPlatform : IWrenPlatform
{
    private const string SettingsKey = "wren.appsettings";
    private readonly BrowserFiles files = new();
    private readonly OverlayWindows windows = new();

    public BrowserPlatform(bool usb)
    {
        UsbSupported = usb;
        try
        {
            if (LocalStorage.Get(SettingsKey) is { } json) Settings = AppSettings.FromJson(json);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
        {
            // Unreadable: start from the defaults.
        }
    }

    /// <summary>This browser has WebUSB (Chrome, Edge).</summary>
    public bool UsbSupported { get; }

    public AppSettings Settings { get; } = new();

    public void SaveSettings()
    {
        string json = Settings.ToJson();
        if (json == savedJson) return;
        if (LocalStorage.Set(SettingsKey, json) == null) savedJson = json;
    }

    private string? savedJson;

    /// <summary>
    /// A browser tab is never closed the way a window is (Windows saves the settings then), so
    /// the settings are saved within a second of any change.
    /// </summary>
    public void KeepSettingsSaved() =>
        new Avalonia.Threading.DispatcherTimer(TimeSpan.FromSeconds(1), Avalonia.Threading.DispatcherPriority.Background, (_, _) => SaveSettings()).Start();

    public Kernel AssembleKernel(Board board, OledLink link = OledLink.Standard) => BuiltIn.Kernel(board, link);

    public IProgramFiles Files => files;

    public IWindows Windows => windows;

    public OverlayWindows Overlays => windows;

    /// <summary>Opens the ST-LINK over WebUSB, without asking if the browser was allowed one before.</summary>
    private static async Task<ThingLink> OpenLinkAsync(bool ask)
    {
        var link = await ThingLink.OpenUsbAsync(await WebUsbPipe.OpenAsync(ask));
        // A browser's shortest timer wait is several milliseconds, and the ST-LINK is polled
        // thousands of times with 1 ms waits: those only yield, as a USB round trip takes about that.
        link.Link.Delay = async ms =>
        {
            if (ms <= 1) await Task.Yield();
            else await Task.Delay(ms);
        };
        return link;
    }

    public async Task<(IThingDebugger Debugger, string Through)> OpenThingAsync(Kernel kernel, string? last)
    {
        var debugger = await ThingDebugger.AttachAsync(await OpenLinkAsync(ask: false), kernel);
        return (debugger, "the ST-LINK on USB");
    }

    public Task<(IThingDebugger Debugger, string Through)> OpenWren24Async(Kernel kernel, string? last) =>
        throw new LinkException("Wren 24 on USB needs the Windows app.");

    public IReadOnlyList<ProgrammerInfo> FindProgrammers(out string? why)
    {
        why = UsbSupported ? null : "This browser cannot reach USB: open Wren in Chrome or Edge to use an ST-LINK.";
        return UsbSupported ? new ProgrammerInfo[] { new WebUsbProgrammerInfo() } : Array.Empty<ProgrammerInfo>();
    }

    public string NoProgrammerHelp => "No programmer: in the browser Wren reaches an ST-LINK V2 on USB, in Chrome or Edge.";

    public Task<ThingLink> OpenProgrammerAsync(ProgrammerInfo programmer) => OpenLinkAsync(ask: true);

    public HashSet<string>? SerialPortNames() => null;

    /// <summary>Opens the sheet (published beside the page) on its own, in a new tab.</summary>
    public async Task<string?> OpenDocumentAsync(TopLevel from, string relativePath)
    {
        string page = JSHost.GlobalThis.GetPropertyAsJSObject("location")?.GetPropertyAsString("href") ?? "";
        var uri = Uri.TryCreate(page, UriKind.Absolute, out var here) ? new Uri(here, relativePath)
            : new Uri("https://sillycowvalley.github.io/Wren/" + relativePath);
        return await from.Launcher.LaunchUriAsync(uri) ? null : $"The browser would not open {uri}.";
    }

    public async Task<(string Name, string Text)?> PickFirmwareImageAsync(TopLevel from)
    {
        string[] fetched = Directory.Exists(DigicoolFolder)
            ? Directory.GetFiles(DigicoolFolder, "*.s19").Select(Path.GetFileName).OfType<string>().OrderBy(n => n).ToArray()
            : Array.Empty<string>();
        var choice = await FirmwareChooser.AskAsync(fetched);
        if (choice == null) return null;
        if (choice != FirmwareChooser.FromComputer)
            return (choice, await File.ReadAllTextAsync(Path.Combine(DigicoolFolder, choice)));
        var picked = await from.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a firmware image to write to the Thing",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Firmware images") { Patterns = new[] { "*.s19", "*.hex", "*.ihx" } },
                new FilePickerFileType("All files") { Patterns = new[] { "*" } },
            },
        });
        return picked.Count > 0 ? (picked[0].Name, await BrowserFiles.ReadText(picked[0])) : null;
    }

    /// <summary>Digicool's firmware, fetched from GitHub each visit (the browser keeps it for this visit only).</summary>
    public string DigicoolFolder => "/wren/digicool";

    public bool HasLogFolder => false;

    public void OpenLogFolder() { }

    public bool CanExit => false;

    public void SetTitle(string title) => BrowserPage.SetTitle(title);

    public void ExtendFileMenu(MenuItem file, MainView view) => BrowserFileMenu.Extend(file, view, files);
}
