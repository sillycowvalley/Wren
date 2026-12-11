using System.Reflection;
using Wren.Script;

namespace Wren;

/// <summary>
/// What Wren on the web carries inside itself: the kernel's sources, assembled in the browser
/// for each board, and the example programs from the repository's programs folder.
/// </summary>
public static class BuiltIn
{
    private static readonly Assembly Me = typeof(BuiltIn).Assembly;

    private static string? Resource(string name)
    {
        using var stream = Me.GetManifestResourceStream(name);
        return stream == null ? null : new StreamReader(stream).ReadToEnd();
    }

    /// <summary>The kernel for a board, assembled from the sources inside Wren.</summary>
    public static Kernel Kernel(Board board, OledLink link = OledLink.Standard) => Wren.Script.Kernel.Assemble(name => Resource("firmware/" + name), board, link);

    /// <summary>The folder of programs for a board in the repository (Wren 24 has none).</summary>
    private static string Folder(Board board) => board switch { Board.LedThing => "LedThing", Board.Wren24 => "Wren24", _ => "OledThing" };

    /// <summary>The example programs for a board, by name; none for a board without a folder of programs.</summary>
    public static IReadOnlyList<string> Examples(Board board)
    {
        string prefix = $"programs/{Folder(board)}/";
        return Me.GetManifestResourceNames().Where(n => n.StartsWith(prefix)).Select(n => n[prefix.Length..])
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>An example's text.</summary>
    public static string Example(Board board, string name) => Resource($"programs/{Folder(board)}/{name}") ?? "";

    /// <summary>The board's own program: what the Thing does out of the box.</summary>
    public static string OwnProgram(Board board) => board == Board.LedThing ? "LedThing.bas" : "OledThing.bas";
}
