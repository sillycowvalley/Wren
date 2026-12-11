using System.Security.Cryptography;
using Xunit;

namespace Wren.Script.Tests;

/// <summary>
/// The OLED Thing's and LED Thing's kernels stay byte for byte as they were last meant to be:
/// Wren 24's parts live in IF BOARD = BOARD_WREN24 blocks, and a change that moves either
/// Thing's bytes has to be meant (docs/Wren24.md, The kernel source). Both kernels' last
/// such change was text drawn a column at a time and a smaller NEXT (OLED kernel version 8,
/// LED kernel version 5).
/// </summary>
public class KernelHashTests
{
    private const string OledThingHash = "8C45CEAE47D3C10FA2FE55D06BDA7641B8A07CE16C46EC31A99F3CD63E86D5F0";
    private const string LedThingHash = "47BB40CDCF80BD187796B58776B0DDDF61B4D89FF35EA7DF84CFCD8857948C80";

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
