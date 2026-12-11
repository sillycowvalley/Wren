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
