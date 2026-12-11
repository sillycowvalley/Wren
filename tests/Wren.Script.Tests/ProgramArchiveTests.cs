using System.IO.Compression;

namespace Wren.Script.Tests;

public class ProgramArchiveTests
{
    [Fact]
    public void RoundTripsPrograms()
    {
        var programs = new[]
        {
            new ProgramFile("Blink.bas", "ON EVERY 500\n  HEX 1\nEND ON\n"),
            new ProgramFile("Café.bas", "' a name and text beyond ASCII: ü ß\n"),
        };
        var back = ProgramArchive.Read(ProgramArchive.Write(programs));
        Assert.Equal(programs, back);
    }

    [Fact]
    public void ReadsOnlyBasFilesAndDropsFolders()
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (string name in new[] { "Programs/Snake.bas", "readme.txt", "Pong.BAS", "Folder/" })
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(name.EndsWith('/') ? "" : "text of " + name);
            }
        }
        var back = ProgramArchive.Read(memory.ToArray());
        Assert.Equal(new[] { "Snake.bas", "Pong.BAS" }, back.Select(p => p.Name));
        Assert.Equal("text of Programs/Snake.bas", back[0].Text);
    }

    [Fact]
    public void RefusesSomethingThatIsNotAZip() =>
        Assert.Throws<InvalidDataException>(() => ProgramArchive.Read(new byte[] { 1, 2, 3, 4 }));

    [Theory]
    [InlineData("Snake.bas", "Snake.bas")]
    [InlineData("  My program ", "My program.bas")]
    [InlineData("a/b:c?.bas", "abc.bas")]
    [InlineData("???", null)]
    [InlineData("", null)]
    public void TidiesNames(string name, string? expected) => Assert.Equal(expected, ProgramArchive.Tidy(name));

    [Fact]
    public void FreeNameNumbersATakenName()
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Snake.bas", "Snake (2).bas" };
        Assert.Equal("Pong.bas", ProgramArchive.FreeName("Pong.bas", taken.Contains));
        Assert.Equal("snake (3).bas", ProgramArchive.FreeName("snake.bas", taken.Contains));
    }

    [Fact]
    public void FreeNameShortensALongNameToStayUsable()
    {
        string name = new string('a', 60) + ".bas";
        var taken = new HashSet<string> { name };
        string free = ProgramArchive.FreeName(name, taken.Contains);
        Assert.Equal(new string('a', 56) + " (2).bas", free);
        Assert.True(ProgramArchive.IsProgramName(free));
        taken.Add(free);
        for (int i = 3; i <= 10; i++) taken.Add(ProgramArchive.FreeName(name, taken.Contains));
        Assert.All(taken, n => Assert.True(ProgramArchive.IsProgramName(n), n));
        Assert.Contains(new string('a', 55) + " (10).bas", taken);
    }

    [Fact]
    public void ABackupOfFreeNamedProgramsComesBackWhole()
    {
        string name = new string('b', 60) + ".bas";
        var taken = new HashSet<string> { name };
        taken.Add(ProgramArchive.FreeName(name, taken.Contains));
        var programs = taken.Select(n => new ProgramFile(n, "text of " + n)).ToList();
        var back = ProgramArchive.Read(ProgramArchive.Write(programs), out var skipped);
        Assert.Equal(programs, back);
        Assert.Empty(skipped);
    }

    [Fact]
    public void ReadTidiesNamesItCanAndReportsTheRest()
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (string name in new[] { new string('c', 70) + ".bas", "Folder/ .bas", "Fine.bas" })
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write("text");
            }
        }
        var back = ProgramArchive.Read(memory.ToArray(), out var skipped);
        Assert.Equal(new[] { new string('c', 60) + ".bas", "Fine.bas" }, back.Select(p => p.Name));
        Assert.Equal(new[] { "Folder/ .bas" }, skipped);
    }

    [Fact]
    public void KernelAssemblesFromSourcesFoundByName()
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "firmware");
        var byName = Directory.GetFiles(folder, "*.*", SearchOption.AllDirectories)
            .ToDictionary(Path.GetFileName, File.ReadAllText, StringComparer.OrdinalIgnoreCase);
        foreach (var board in new[] { Board.OledThing, Board.LedThing })
        {
            var fromNames = Kernel.Assemble(name => byName.GetValueOrDefault(name), board);
            var fromFolder = Kernel.Assemble(folder, board);
            Assert.Equal(fromFolder.Image.Bytes, fromNames.Image.Bytes);
        }
    }
}
