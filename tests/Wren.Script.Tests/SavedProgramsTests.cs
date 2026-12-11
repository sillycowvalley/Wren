using System.Text.Json;

namespace Wren.Script.Tests;

/// <summary>Wren on the web's programs, each under its own key in the browser's local storage.</summary>
public class SavedProgramsTests
{
    /// <summary>Local storage in memory, shared by "tabs"; refuses a value past the quota as a browser does.</summary>
    private sealed class MemoryStore : IKeyValueStore
    {
        public readonly Dictionary<string, string> Kept = new();
        public int Quota = int.MaxValue;

        public string? Get(string key) => Kept.GetValueOrDefault(key);

        public string? Set(string key, string value)
        {
            int used = Kept.Where(p => p.Key != key).Sum(p => p.Key.Length + p.Value.Length) + key.Length + value.Length;
            if (used > Quota) return "QuotaExceededError";
            Kept[key] = value;
            return null;
        }

        public void Remove(string key) => Kept.Remove(key);

        public IReadOnlyList<string> Keys() => Kept.Keys.ToList();
    }

    [Fact]
    public void EachProgramIsKeptUnderItsOwnKey()
    {
        var store = new MemoryStore();
        var saved = new SavedPrograms(store);
        Assert.Null(saved.Put("Blink.bas", "HEX 1"));
        Assert.Equal("HEX 1", store.Kept["wren.program:Blink.bas"]);
        Assert.Equal("HEX 1", new SavedPrograms(store).Programs["blink.BAS"]);
    }

    [Fact]
    public void TwoTabsSavingDifferentProgramsKeepBoth()
    {
        var store = new MemoryStore();
        var one = new SavedPrograms(store);
        var two = new SavedPrograms(store);
        one.Put("A.bas", "a");
        two.Put("B.bas", "b");
        one.Put("A.bas", "a2");
        var later = new SavedPrograms(store);
        Assert.Equal(new[] { "A.bas", "B.bas" }, later.Programs.Keys);
        Assert.Equal("a2", later.Programs["A.bas"]);
        one.Refresh();
        Assert.Equal("b", one.Programs["B.bas"]);
    }

    [Fact]
    public void ASaveTheStoreRefusesLeavesTheProgramsAsTheyWere()
    {
        var store = new MemoryStore();
        var saved = new SavedPrograms(store);
        saved.Put("Small.bas", "x");
        store.Quota = 100;
        Assert.NotNull(saved.Put("Big.bas", new string('x', 200)));
        Assert.Equal(new[] { "Small.bas" }, saved.Programs.Keys);
        Assert.NotNull(saved.Put("Small.bas", new string('y', 200)));
        Assert.Equal("x", saved.Programs["Small.bas"]);
        Assert.Null(saved.Put("Small.bas", "z"));   // what fits is still kept
    }

    [Fact]
    public void ProgramsKeptUnderTheOldSingleKeyMoveToTheirOwnKeys()
    {
        var store = new MemoryStore();
        store.Kept["wren.programs"] = JsonSerializer.Serialize(new Dictionary<string, string> { ["A.bas"] = "a", ["B.bas"] = "b" });
        var saved = new SavedPrograms(store);
        Assert.Equal(new[] { "A.bas", "B.bas" }, saved.Programs.Keys);
        Assert.False(store.Kept.ContainsKey("wren.programs"));
        Assert.Equal("b", store.Kept["wren.program:B.bas"]);
    }

    [Fact]
    public void AnOlderTabsSaveAfterTheMoveIsKeptAsACopy()
    {
        var store = new MemoryStore();
        store.Kept["wren.program:A.bas"] = "a moved";
        store.Kept["wren.program:B.bas"] = "b";
        store.Kept["wren.programs"] = JsonSerializer.Serialize(new Dictionary<string, string> { ["A.bas"] = "a edited", ["B.bas"] = "b" });
        var saved = new SavedPrograms(store);
        Assert.Equal("a moved", saved.Programs["A.bas"]);
        Assert.Equal("a edited", saved.Programs["A (2).bas"]);
        Assert.Equal(3, saved.Programs.Count);
        Assert.False(store.Kept.ContainsKey("wren.programs"));
    }

    [Fact]
    public void OldProgramsThatCannotMoveYetStayListedAndKept()
    {
        var store = new MemoryStore();
        string old = JsonSerializer.Serialize(new Dictionary<string, string> { ["A.bas"] = new string('a', 60) });
        store.Kept["wren.programs"] = old;
        store.Quota = old.Length + 20;   // no room for a second copy
        var saved = new SavedPrograms(store);
        Assert.Equal(old, store.Kept["wren.programs"]);
        Assert.Equal(new string('a', 60), saved.Programs["A.bas"]);
        Assert.Null(saved.Delete("A.bas"));
        Assert.Empty(saved.Programs);
        Assert.Empty(new SavedPrograms(store).Programs);
    }

    [Fact]
    public void AnUnreadableOldKeyIsLeftAlone()
    {
        var store = new MemoryStore();
        store.Kept["wren.programs"] = "{not json";
        Assert.Empty(new SavedPrograms(store).Programs);
        Assert.Equal("{not json", store.Kept["wren.programs"]);
    }

    [Fact]
    public void DeletingRemovesTheProgramForEveryTab()
    {
        var store = new MemoryStore();
        var one = new SavedPrograms(store);
        one.Put("A.bas", "a");
        one.Put("B.bas", "b");
        Assert.Null(new SavedPrograms(store).Delete("a.bas"));
        one.Refresh();
        Assert.Equal(new[] { "B.bas" }, one.Programs.Keys);
        Assert.False(store.Kept.ContainsKey("wren.program:A.bas"));
    }

    [Fact]
    public void SavingUnderAnotherCasingKeepsTheNameAsItWas()
    {
        var store = new MemoryStore();
        var saved = new SavedPrograms(store);
        saved.Put("Snake.bas", "1");
        saved.Put("SNAKE.bas", "2");
        Assert.Equal(new[] { "wren.program:Snake.bas" }, store.Kept.Keys);
        Assert.Equal("2", saved.Programs["snake.bas"]);
    }
}
