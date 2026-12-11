using Wren.Asm;

namespace Wren.Script;

/// <summary>The kernel firmware, assembled from firmware/kernel, with the symbols the debugger uses.</summary>
public sealed class Kernel
{
    private Kernel(AssemblyResult assembly, Board board)
    {
        Assembly = assembly;
        Board = board;
    }

    public AssemblyResult Assembly { get; }

    /// <summary>The board this kernel drives: the OLED Thing (and the development board) or the LED Thing.</summary>
    public Board Board { get; }
    public MemoryImage Image => Assembly.Image;

    public int Symbol(string name) => (int)Assembly.Symbols[name];

    /// <summary>
    /// Assembles firmware/kernel/Kernel.asm under firmwareFolder for a board. Throws with the
    /// assembler's errors if it fails, or if the kernel runs into the program store.
    /// </summary>
    public static Kernel Assemble(string firmwareFolder, Board board = Board.OledThing)
    {
        string kernelFolder = Path.Combine(firmwareFolder, "kernel");
        string includeFolder = Path.Combine(firmwareFolder, "include");
        return Assemble(name =>
        {
            foreach (string folder in new[] { kernelFolder, includeFolder })
            {
                string path = Path.Combine(folder, name);
                if (File.Exists(path)) return File.ReadAllText(path);
            }
            return null;
        }, board);
    }

    /// <summary>
    /// Assembles Kernel.asm for a board from sources found by name: Kernel.asm and its include
    /// files (from firmware/kernel and firmware/include), or null for a name it lacks. Wren on
    /// the web, which has no firmware folder, carries the sources inside itself.
    /// </summary>
    public static Kernel Assemble(Func<string, string?> source, Board board = Board.OledThing)
    {
        if (board is not (Board.OledThing or Board.LedThing or Board.Wren24)) throw new ArgumentException("There is a kernel for the OLED Thing, the LED Thing and Wren 24 only", nameof(board));
        var assembler = new Assembler { IncludeResolver = source };
        assembler.Defines["BOARD"] = (long)board;
        string main = source("Kernel.asm") ?? throw new FileNotFoundException("Kernel.asm is missing");
        var result = assembler.Assemble(main, "Kernel.asm");
        if (!result.Success) throw new InvalidOperationException("The kernel did not assemble:\n" + string.Join("\n", result.Errors));
        // On the OLED board and Wren 24 the fonts sit below the store; Wren 24's serial code
        // sits in the store's first blocks, which its FAT marks reserved.
        int top = StoreLayout.For(board).BlockAddress(ReservedBlocks(board));
        int end = result.Image.Bytes.Max(kv => kv.Key);
        if (end >= top)
            throw new InvalidOperationException($"The kernel ends at ${end:X4}, inside the program store at ${top:X4}");
        if (result.Symbols["kernel_end"] > KernelInfo.Address)
            throw new InvalidOperationException($"The kernel's code ends at ${result.Symbols["kernel_end"]:X4}, past its info block at ${KernelInfo.Address:X4}");
        return new Kernel(result, board);
    }

    /// <summary>Program store blocks a board's kernel keeps for itself: Wren 24's serial code takes the first 12.</summary>
    public static int ReservedBlocks(Board board) => board == Board.Wren24 ? 12 : 0;

    /// <summary>Looks upward from a folder for the repository's firmware folder.</summary>
    public static string? FindFirmwareFolder(string start)
    {
        var dir = new DirectoryInfo(start);
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, "firmware", "kernel", "Kernel.asm");
            if (File.Exists(candidate)) return Path.Combine(dir.FullName, "firmware");
            dir = dir.Parent;
        }
        return null;
    }
}
