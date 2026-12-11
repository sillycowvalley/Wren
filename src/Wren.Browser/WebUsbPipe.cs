using System.Runtime.InteropServices.JavaScript;
using Wren.Link;

namespace Wren;

/// <summary>
/// An ST-LINK through the browser's WebUSB, the browser's <see cref="IUsbPipe"/>: what
/// WinUsbPipe is on Windows. The bytes pass through wwwroot/stlink.js, since browsers give USB
/// only to JavaScript; the ST-LINK and SWIM protocols stay in Wren.Link. WebUSB needs Chrome or
/// Edge, and a page served over HTTPS (or from localhost). On Windows the ST-LINK needs a WinUSB
/// driver, as for the Windows app: ST's ST-LINK driver is one.
/// </summary>
public sealed partial class WebUsbPipe : IUsbPipe
{
    /// <summary>How long a transfer may take before the ST-LINK counts as silent.</summary>
    private const int TimeoutMs = 2000;

    private const int InEndpoint = 1;
    private readonly JSObject device;
    private readonly int outEndpoint;
    private readonly PatientReader reader;

    /// <summary>
    /// The last pipe's closing, which the browser does in the background: the next pipe waits for
    /// it, since claiming a device that is still closing fails.
    /// </summary>
    private static Task closing = Task.CompletedTask;

    private WebUsbPipe(JSObject device, int productId)
    {
        this.device = device;
        // ST-LINK V2 (product 3748) sends commands on endpoint 2; V2-1 and V3 on endpoint 1.
        outEndpoint = productId == 0x3748 ? 2 : 1;
        reader = new PatientReader(StartRead, TimeSpan.FromMilliseconds(TimeoutMs));
    }

    private static Task? loaded;

    /// <summary>Loads stlink.js, once.</summary>
    private static Task LoadAsync() => loaded ??= JSHost.ImportAsync("stlink", "../stlink.js");

    [JSImport("supported", "stlink")] private static partial bool JsSupported();
    [JSImport("known", "stlink")] private static partial Task<JSObject?> JsKnown([JSMarshalAs<JSType.Array<JSType.Number>>] int[] productIds);
    [JSImport("choose", "stlink")] private static partial Task<JSObject> JsChoose([JSMarshalAs<JSType.Array<JSType.Number>>] int[] productIds);
    [JSImport("open", "stlink")] private static partial Task JsOpen(JSObject device);
    [JSImport("productId", "stlink")] private static partial int JsProductId(JSObject device);
    [JSImport("write", "stlink")] private static partial Task<int> JsWrite(JSObject device, int endpoint, string base64);
    [JSImport("read", "stlink")] private static partial Task<string?> JsRead(JSObject device, int endpoint, int length);
    [JSImport("clear", "stlink")] private static partial Task JsClear(JSObject device, string direction, int endpoint);
    [JSImport("close", "stlink")] private static partial Task JsClose(JSObject device);

    /// <summary>True when this browser has WebUSB.</summary>
    public static async Task<bool> SupportedAsync()
    {
        await LoadAsync();
        return JsSupported();
    }

    /// <summary>
    /// Opens the ST-LINK this site may already use; with ask, or when there is none, the
    /// browser first asks the person to pick one. Throws a LinkException saying why it failed.
    /// </summary>
    public static async Task<WebUsbPipe> OpenAsync(bool ask)
    {
        await LoadAsync();
        if (!JsSupported())
            throw new LinkException("This browser cannot reach USB: open Wren in Chrome or Edge to use the ST-LINK.");
        await closing;
        int[] productIds = StLink.ProductIds.ToArray();
        JSObject? device = null;
        try
        {
            if (!ask) device = await JsKnown(productIds);
            device ??= await JsChoose(productIds);
            await JsOpen(device);
            var pipe = new WebUsbPipe(device, JsProductId(device));
            // A pipe left stalled, or holding a stale reply, would fail the first command.
            await pipe.ResetAsync();
            return pipe;
        }
        catch (JSException ex)
        {
            if (device != null) await JsClose(device);
            string first = ex.Message.Split('\n')[0];
            throw new LinkException(first.Contains("NotFoundError") || first.Contains("No device selected")
                ? "No ST-LINK was chosen."
                : first.Contains("Access denied") || first.Contains("Unable to claim") || first.Contains("NetworkError")
                    ? "The browser could not take the ST-LINK: close the Windows app, ST Visual Programmer or another tab using it, unplug it and plug it in again. (" + first + ")"
                    : "The browser could not open the ST-LINK: " + first);
        }
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> data)
    {
        int sent = await Within(JsWrite(device, outEndpoint, Convert.ToBase64String(data.Span)), $"writing {data.Length} bytes");
        if (sent != data.Length)
            throw new LinkException(sent < 0 ? $"writing {data.Length} bytes: the ST-LINK stalled" : $"writing {data.Length} bytes: only {sent} were sent");
    }

    public Task ReadAsync(Memory<byte> buffer) => reader.ReadAsync(buffer);

    /// <summary>Starts a transfer in: the bytes, or null when the ST-LINK stalled.</summary>
    private async Task<byte[]?> StartRead(int length)
    {
        try
        {
            string? text = await JsRead(device, InEndpoint, length);
            return text == null ? null : Convert.FromBase64String(text);
        }
        catch (JSException ex)
        {
            throw new LinkException(ex.Message.Split('\n')[0]);
        }
    }

    public async Task ResetAsync()
    {
        foreach (var (direction, endpoint) in new[] { ("out", outEndpoint), ("in", InEndpoint) })
        {
            try
            {
                await JsClear(device, direction, endpoint);
            }
            catch (JSException)
            {
                // Nothing to clear, or the device refused: the next transfer will say.
            }
        }
    }

    /// <summary>A transfer that fails as a LinkException if it takes too long or the browser refuses it.</summary>
    private static async Task<T> Within<T>(Task<T> transfer, string what)
    {
        if (await Task.WhenAny(transfer, Task.Delay(TimeoutMs)) != transfer)
            throw new LinkException($"{what}: the ST-LINK did not answer within {TimeoutMs / 1000} s (unplugged?)");
        try
        {
            return await transfer;
        }
        catch (JSException ex)
        {
            throw new LinkException($"{what}: {ex.Message.Split('\n')[0]}");
        }
    }

    /// <summary>
    /// Lets the ST-LINK go; the browser cancels any transfer still waiting. The next pipe waits
    /// for the closing. The device's JSObject is left undisposed: .NET gives the next pipe on
    /// this ST-LINK the same one.
    /// </summary>
    public void Dispose()
    {
        var previous = closing;
        closing = CloseAfter(previous, device);
    }

    private static async Task CloseAfter(Task previous, JSObject device)
    {
        await previous;
        await JsClose(device);                             // stlink.js's close never fails
    }
}
