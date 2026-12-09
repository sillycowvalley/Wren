using System.Security.Cryptography;
using Xunit;

namespace Wren.Script.Tests;

/// <summary>
/// The OLED Thing's and LED Thing's kernels stay byte for byte as they were last meant to be:
/// Wren 24's parts live in IF BOARD = BOARD_WREN24 blocks, and a change that moves either
/// Thing's bytes has to be meant (docs/Wren24.md, The kernel source). The OLED kernel's last
/// such change gave its fonts blocks of their own (docs/FontSpace.md); the LED kernel's bytes
/// are as they were when Wren 24's kernel work began.
/// </summary>
public class KernelHashTests
{
    private const string OledThingHash = "EC775B98CF590C9AFC4671865F879796F38B0AB465BB118B33DF9C479D2DA006";
    private const string LedThingHash = "447EBA0AEC6B20E120E65DFA39C25A8909FC57FB49CE9BB292641FC24B99FE1A";

    /// <summary>SHA-256 over every byte of the image, each as its address (4 bytes, little-endian) then its value.</summary>
    public static string HashOf(Wren.Asm.MemoryImage image)
    {
        using var sha = SHA256.Create();
        var data = new List<byte>();
        foreach (var kv in image.Bytes)
        {
            data.AddRange(BitConverter.GetBytes(kv.Key));
            data.Add(kv.Value);
        }
        return Convert.ToHexString(sha.ComputeHash(data.ToArray()));
    }

    [Fact]
    public void TheOledThingKernelIsUnchanged() =>
        Assert.Equal(OledThingHash, HashOf(Kernel.Assemble(Path.Combine(AppContext.BaseDirectory, "firmware"), Board.OledThing).Image));

    [Fact]
    public void TheLedThingKernelIsUnchanged() =>
        Assert.Equal(LedThingHash, HashOf(Kernel.Assemble(Path.Combine(AppContext.BaseDirectory, "firmware"), Board.LedThing).Image));
}
