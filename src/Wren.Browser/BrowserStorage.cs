using System.Runtime.InteropServices.JavaScript;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Wren.Script;

namespace Wren;

/// <summary>The browser's local storage for this site: text by key, kept between visits.</summary>
public sealed partial class LocalStorage : IKeyValueStore
{
    public static readonly LocalStorage Instance = new();

    [JSImport("globalThis.localStorage.getItem")] private static partial string? GetItem(string key);
    [JSImport("globalThis.localStorage.setItem")] private static partial void SetItem(string key, string value);
    [JSImport("globalThis.localStorage.removeItem")] private static partial void RemoveItem(string key);
    [JSImport("globalThis.localStorage.key")] private static partial string? KeyAt(int index);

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

    string? IKeyValueStore.Get(string key) => Get(key);

    string? IKeyValueStore.Set(string key, string value) => Set(key, value);

    void IKeyValueStore.Remove(string key)
    {
        try
        {
            RemoveItem(key);
        }
        catch (JSException)
        {
        }
    }

    IReadOnlyList<string> IKeyValueStore.Keys()
    {
        var keys = new List<string>();
        try
        {
            int count = JSHost.GlobalThis.GetPropertyAsJSObject("localStorage")?.GetPropertyAsInt32("length") ?? 0;
            for (int i = 0; i < count; i++)
                if (KeyAt(i) is { } key) keys.Add(key);
        }
        catch (JSException)
        {
            // The browser refuses storage: no keys.
        }
        return keys;
    }
}

/// <summary>
/// The programs kept in this browser's cache, by name, each under its own key (SavedPrograms):
/// there is no account, so clearing the browser's site data clears them, and File → Download
/// all programs makes a zip to keep.
/// </summary>
public sealed class BrowserFiles : IProgramFiles
{
    private readonly SavedPrograms store = new(LocalStorage.Instance);

    /// <summary>The programs by name, in name order, as last read (Refresh reads them again).</summary>
    public IReadOnlyDictionary<string, string> Programs => store.Programs;

    /// <summary>Reads the programs again, taking in what another tab kept or deleted.</summary>
    public void Refresh() => store.Refresh();

    /// <summary>The program open last time, else (on a first visit) a copy of the OLED Thing's own program; null if the browser's cache keeps nothing.</summary>
    public string? First
    {
        get
        {
            if (SavedSettings.Current.LastFile is { } last && Programs.ContainsKey(last)) return last;
            if (Programs.Count > 0) return Programs.Keys.First();
            string own = BuiltIn.OwnProgram(Board.OledThing);
            // A browser that refuses its cache keeps nothing: then there is no program to open.
            return store.Put(own, BuiltIn.Example(Board.OledThing, own)) == null ? own : null;
        }
    }

    /// <summary>Keeps the program in this browser's cache; the reason it could not, or null (Programs is unchanged then).</summary>
    public string? Put(string name, string text) => store.Put(name, text);

    /// <summary>Deletes the program from this browser's cache; the reason it could not, or null.</summary>
    public string? Delete(string name) => store.Delete(name);

    public Task<string?> PickToOpenAsync(TopLevel from, string? current) => ProgramPicker.OpenAsync(this, current);

    public Task<string?> PickToSaveAsync(TopLevel from, string? current) => ProgramPicker.SaveAsAsync(this, current);

    public string Read(string id)
    {
        store.Refresh();
        return Programs.TryGetValue(id, out var text) ? text : throw new IOException($"{id} is not among the programs in this browser's cache.");
    }

    public void Write(string id, string text)
    {
        if (store.Put(id, text) is { } problem)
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

    /// <summary>A usable name not yet taken (ProgramArchive.FreeName).</summary>
    public string FreeName(string name) => store.FreeName(name);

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
