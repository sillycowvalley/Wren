using System.Text.Json;

namespace Wren.Script;

/// <summary>Text kept by key (the browser's local storage), for SavedPrograms.</summary>
public interface IKeyValueStore
{
    /// <summary>The text kept under the key, or null.</summary>
    string? Get(string key);

    /// <summary>Keeps the text under the key; the reason it could not, or null.</summary>
    string? Set(string key, string value);

    void Remove(string key);

    /// <summary>Every key kept now.</summary>
    IReadOnlyList<string> Keys();
}

/// <summary>
/// Programs by name, each kept under its own key ("wren.program:" and its name), so two browser
/// tabs saving different programs keep both. A program changes in Programs only once the store
/// has kept the change. Programs kept the older way, all under one key ("wren.programs"), are
/// moved to their own keys; until every one of them is moved, the old key stays and those not
/// moved are still listed.
/// </summary>
public sealed class SavedPrograms
{
    public const string Prefix = "wren.program:";
    public const string OldKey = "wren.programs";

    private readonly IKeyValueStore store;
    private readonly SortedDictionary<string, string> programs = new(StringComparer.OrdinalIgnoreCase);

    public SavedPrograms(IKeyValueStore store)
    {
        this.store = store;
        MoveOldPrograms();
        Refresh();
    }

    /// <summary>The programs by name (case ignored), in name order, as the store held them at the last Refresh or change.</summary>
    public IReadOnlyDictionary<string, string> Programs => programs;

    /// <summary>Reads the programs again, taking in what another tab kept or deleted.</summary>
    public void Refresh()
    {
        programs.Clear();
        foreach (string key in store.Keys())
            if (key.StartsWith(Prefix, StringComparison.Ordinal) && store.Get(key) is { } text)
                programs[key[Prefix.Length..]] = text;
        foreach (var (name, text) in OldPrograms() ?? new())
            programs.TryAdd(name, text);
    }

    /// <summary>Keeps the program under its name (the casing of a program of that name already here); the reason it could not, or null.</summary>
    public string? Put(string name, string text)
    {
        string key = programs.Keys.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase)) ?? name;
        if (store.Set(Prefix + key, text) is { } problem) return problem;
        programs[key] = text;
        return null;
    }

    /// <summary>Deletes the program (from the old single key too, if it is still there); the reason it could not, or null.</summary>
    public string? Delete(string name)
    {
        string? key = programs.Keys.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
        if (key == null) return null;
        var old = OldPrograms();
        if (old != null && old.Remove(key) && store.Set(OldKey, JsonSerializer.Serialize(old)) is { } problem) return problem;
        store.Remove(Prefix + key);
        programs.Remove(key);
        return null;
    }

    /// <summary>A usable name not yet taken (ProgramArchive.FreeName).</summary>
    public string FreeName(string name) => ProgramArchive.FreeName(name, programs.ContainsKey);

    /// <summary>The programs under the old single key; null if it is unreadable (it is then left as it is).</summary>
    private Dictionary<string, string>? OldPrograms()
    {
        try
        {
            if (store.Get(OldKey) is { } json)
                return new(JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new(), StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return null;
        }
        return new(StringComparer.OrdinalIgnoreCase);
    }

    private void MoveOldPrograms()
    {
        if (store.Get(OldKey) == null || OldPrograms() is not { } old) return;
        bool all = true;
        foreach (var (name, text) in old)
        {
            string? own = store.Get(Prefix + name);
            if (own == text) continue;   // kept under its own key already
            // An older Wren in another tab saved it again after it moved: keep that text too, as a copy.
            string target = own == null ? name : ProgramArchive.FreeName(name, n => store.Keys().Any(k => string.Equals(k, Prefix + n, StringComparison.OrdinalIgnoreCase)));
            if (store.Set(Prefix + target, text) != null) all = false;
        }
        if (all) store.Remove(OldKey);
    }
}
