using System.Security.Cryptography;
using Xunit;

namespace Wren.Script.Tests;

/// <summary>
/// The OLED Thing's and LED Thing's kernels stay byte for byte as they were last meant to be:
/// Wren 24's parts live in IF BOARD = BOARD_WREN24 blocks, and a change that moves either
/// Thing's bytes has to be meant (docs/Wren24.md, The kernel source). Both kernels' last
/// such change was the VM's values on the CPU stack and NEXT (OLED kernel version 7, LED
/// kernel version 4).
/// </summary>
public class KernelHashTests
{
    private const string OledThingHash = "E015EEA72AD882CC1B0A6782FDA94793588F1B08AD75F2545F466FF0E0D78B3F";
    private const string LedThingHash = "AFCDEB26DE222B843C649917A7F02747D39F9BA2A77FF35402FB0F754C3F9A4B";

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
