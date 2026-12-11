using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Wren.Script;

namespace Wren;

/// <summary>The browser's local storage for this site: text by key, kept between visits.</summary>
public static partial class LocalStorage
{
    [JSImport("globalThis.localStorage.getItem")] private static partial string? GetItem(string key);
    [JSImport("globalThis.localStorage.setItem")] private static partial void SetItem(string key, string value);

    /// <summary>The text kept under the key, or null (none, or the browser refuses storage).</summary>
    public static string? Get(string key)
    {
        try
        {
            return GetItem(key);
        }
        catch (JSException)
        {
            return null;
        }
    }

    /// <summary>Keeps the text under the key; the reason it could not, or null.</summary>
    public static string? Set(string key, string value)
    {
        try
        {
            SetItem(key, value);
            return null;
        }
        catch (JSException ex)
        {
            return ex.Message.Split('\n')[0];
        }
    }
}

/// <summary>
/// The programs kept in this browser's cache, by name: there is no account, so clearing the browser's
/// site data clears them, and File → Download all programs makes a zip to keep.
/// </summary>
public sealed class BrowserFiles : IProgramFiles
{
    private const string Key = "wren.programs";

    public BrowserFiles()
    {
        try
        {
            if (LocalStorage.Get(Key) is { } json)
                Programs = new(JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new(), StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            // Unreadable: start empty.
        }
    }

    /// <summary>The programs by name, in name order.</summary>
    public SortedDictionary<string, string> Programs { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The program open last time, else (on a first visit) a copy of the OLED Thing's own program.</summary>
    public string? First
    {
        get
        {
            if (SavedSettings.Current.LastFile is { } last && Programs.ContainsKey(last)) return last;
            if (Programs.Count > 0) return Programs.Keys.First();
            string own = BuiltIn.OwnProgram(Board.OledThing);
            Programs[own] = BuiltIn.Example(Board.OledThing, own);
            Save();
            return own;
        }
    }

    /// <summary>Keeps the programs in this browser's cache; the reason it could not, or null.</summary>
    public string? Save() => LocalStorage.Set(Key, JsonSerializer.Serialize(Programs));

    public Task<string?> PickToOpenAsync(TopLevel from, string? current) => ProgramPicker.OpenAsync(this, current);

    public Task<string?> PickToSaveAsync(TopLevel from, string? current) => ProgramPicker.SaveAsAsync(this, current);

    public string Read(string id) =>
        Programs.TryGetValue(id, out var text) ? text : throw new IOException($"{id} is not among the programs in this browser's cache.");

    public void Write(string id, string text)
    {
        Programs[id] = text;
        if (Save() is { } problem)
            throw new IOException($"this browser's cache would not keep it ({problem}). Download your programs with File → Download all programs.");
    }

    public void Watch(string? id, Action changed) { }

    public async Task<(string Name, string Text)?> PickTestbenchAsync(TopLevel from, string? current)
    {
        var files = await from.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open a testbench",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Testbench") { Patterns = new[] { "*.bench" } },
                new FilePickerFileType("All files") { Patterns = new[] { "*" } },
            },
        });
        return files.Count > 0 ? (files[0].Name, await ReadText(files[0])) : null;
    }

    /// <summary>A name not yet taken: the name itself, or with (2), (3) ... before .bas.</summary>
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

    public static async Task<string> ReadText(IStorageFile file)
    {
        await using var stream = await file.OpenReadAsync();
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync();
    }

    public static async Task<byte[]> ReadBytes(IStorageFile file)
    {
        await using var stream = await file.OpenReadAsync();
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        return memory.ToArray();
    }
}
