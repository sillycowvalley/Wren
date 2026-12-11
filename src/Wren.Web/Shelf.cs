using System.Text.Json;
using Microsoft.JSInterop;
using Wren.Script;

namespace Wren.Web;

/// <summary>
/// The programs kept in this browser (its local storage, for this site only), and the
/// settings that go with them. There is no account: clearing the browser's site data clears
/// them, so File → Download all programs makes a zip to keep.
/// </summary>
public sealed class Shelf
{
    private const string ProgramsKey = "wren.programs", SettingsKey = "wren.settings";
    private readonly IJSRuntime js;

    public Shelf(IJSRuntime js) => this.js = js;

    /// <summary>The programs by name, in name order.</summary>
    public SortedDictionary<string, string> Programs { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    public WebSettings Settings { get; private set; } = new();

    public async Task LoadAsync()
    {
        try
        {
            string? json = await js.InvokeAsync<string?>("localStorage.getItem", ProgramsKey);
            if (json != null)
                Programs = new(JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new(), StringComparer.OrdinalIgnoreCase);
            json = await js.InvokeAsync<string?>("localStorage.getItem", SettingsKey);
            if (json != null) Settings = JsonSerializer.Deserialize<WebSettings>(json) ?? new();
        }
        catch (Exception ex) when (ex is JSException or JsonException)
        {
            // Storage refused (a private window can) or unreadable: start empty.
        }
    }

    /// <summary>Saves the programs and settings; the reason it failed, or null.</summary>
    public async Task<string?> SaveAsync()
    {
        try
        {
            await js.InvokeVoidAsync("localStorage.setItem", ProgramsKey, JsonSerializer.Serialize(Programs));
            await js.InvokeVoidAsync("localStorage.setItem", SettingsKey, JsonSerializer.Serialize(Settings));
            return null;
        }
        catch (JSException ex)
        {
            return "The browser would not keep the programs (" + ex.Message.Split('\n')[0] + "). Download them with File → Download all programs.";
        }
    }

    /// <summary>A name not yet on the shelf: the name itself, or with (2), (3) ... before .bas.</summary>
    public string FreeName(string name)
    {
        if (!Programs.ContainsKey(name)) return name;
        string stem = name[..^4];
        for (int i = 2; ; i++)
        {
            string candidate = $"{stem} ({i}).bas";
            if (!Programs.ContainsKey(candidate)) return candidate;
        }
    }

    /// <summary>All the programs as a zip.</summary>
    public byte[] Zip() => ProgramArchive.Write(Programs.Select(p => new ProgramFile(p.Key, p.Value)));
}

/// <summary>What Wren on the web remembers between visits, besides the programs.</summary>
public sealed class WebSettings
{
    public string? Current { get; set; }
    public Board Board { get; set; } = Board.OledThing;
}
