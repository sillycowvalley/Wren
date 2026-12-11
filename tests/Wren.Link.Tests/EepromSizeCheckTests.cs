using Wren.Emu;
using Xunit;

namespace Wren.Link.Tests;

public class EepromSizeCheckTests
{
    private static async Task<(OledThing Thing, ThingLink Link)> Connect(DeviceInfo chip)
    {
        var thing = new OledThing(chip);
        var link = await ThingLink.ConnectAsync(new PicoLink(new FakePico(thing.Mcu)), "COM9");
        link.Link.Delay = _ => Task.CompletedTask;
        await link.Target.ConnectAsync();
        return (thing, link);
    }

    private static byte[] Read(OledThing thing, int address, int length) =>
        Enumerable.Range(address, length).Select(a => thing.Mcu.Read(a)).ToArray();

    [Fact]
    public async Task A640ByteEepromIsFoundAndGetsItsBytesBack()
    {
        var (thing, link) = await Connect(DeviceInfo.Stm8s103f3);
        var original = Enumerable.Range(0, 64).Select(i => (byte)(i * 3)).ToArray();
        await link.Target.WriteBlocksAsync(EepromSizeCheck.ExtraStart, original, TargetMemory.Eeprom);
        byte[] wren = Read(thing, EepromSizeCheck.WrenEeprom, EepromSizeCheck.WrenSize);
        Assert.True(await EepromSizeCheck.HasExtraEepromAsync(link.Target));
        Assert.Equal(original, Read(thing, EepromSizeCheck.ExtraStart, 64));
        Assert.Equal(wren, Read(thing, EepromSizeCheck.WrenEeprom, EepromSizeCheck.WrenSize));
    }

    [Fact]
    public async Task A128ByteEepromIsFoundWantingAndWrensBytesAreUntouched()
    {
        var (thing, link) = await Connect(DeviceInfo.Stm8s003f3);
        byte[] wren = Read(thing, EepromSizeCheck.WrenEeprom, EepromSizeCheck.WrenSize);
        int[] flash = (int[])thing.Mcu.FlashWrites.Clone();
        Assert.False(await EepromSizeCheck.HasExtraEepromAsync(link.Target));
        Assert.Equal(wren, Read(thing, EepromSizeCheck.WrenEeprom, EepromSizeCheck.WrenSize));
        Assert.Equal(flash, thing.Mcu.FlashWrites);
    }
}
