using System.IO.Compression;
using System.Text;

namespace Wren.Script;

/// <summary>A program by its file name and its text.</summary>
public sealed record ProgramFile(string Name, string Text);

/// <summary>
/// A zip of Wren BASIC programs: how Wren on the web backs up the programs it keeps in the
/// browser, and takes them back. Only .bas files count; folders inside the zip are ignored.
/// </summary>
public static class ProgramArchive
{
    /// <summary>The programs as a zip, each at the top level under its own name.</summary>
    public static byte[] Write(IEnumerable<ProgramFile> programs)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var program in programs)
            {
                var entry = zip.CreateEntry(program.Name, CompressionLevel.Optimal);
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                writer.Write(program.Text);
            }
        }
        return memory.ToArray();
    }

    /// <summary>The .bas files in a zip, by their names without folders. Throws InvalidDataException if it is not a zip.</summary>
    public static IReadOnlyList<ProgramFile> Read(byte[] zipBytes)
    {
        var programs = new List<ProgramFile>();
        using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
        {
            string name = entry.Name;
            if (!IsProgramName(name)) continue;
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            programs.Add(new ProgramFile(name, reader.ReadToEnd()));
        }
        return programs;
    }

    /// <summary>True for a usable program file name: ends in .bas, no folders, no characters Windows refuses.</summary>
    public static bool IsProgramName(string name) =>
        name.EndsWith(".bas", StringComparison.OrdinalIgnoreCase) && name.Length > 4 && name.Length <= 64
        && name.IndexOfAny(Bad) < 0 && name.Trim() == name;

    /// <summary>A name made usable: .bas added if missing, refused characters taken out; null if nothing is left.</summary>
    public static string? Tidy(string name)
    {
        string tidy = new string(name.Trim().Where(c => Array.IndexOf(Bad, c) < 0).ToArray()).Trim();
        if (!tidy.EndsWith(".bas", StringComparison.OrdinalIgnoreCase)) tidy += ".bas";
        if (tidy.Length > 64) tidy = tidy[..60].TrimEnd() + ".bas";
        return IsProgramName(tidy) ? tidy : null;
    }

    private static readonly char[] Bad = "\\/:*?\"<>|".Concat(Enumerable.Range(0, 32).Select(i => (char)i)).ToArray();
}
