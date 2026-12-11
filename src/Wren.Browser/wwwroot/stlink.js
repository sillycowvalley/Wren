// Why this file exists: browsers let only JavaScript reach USB (WebUSB). Wren's C# code
// (WebUsbPipe.cs) calls these few functions to pass bytes to and from an ST-LINK, as text in
// base64; everything else, the ST-LINK and SWIM protocols included, is C#. Nobody needs to
// edit this file.

const toBytes = text => Uint8Array.from(atob(text), c => c.charCodeAt(0));
const toText = bytes => btoa(String.fromCharCode(...bytes));

// True in browsers with WebUSB (Chrome, Edge, Opera); false in Firefox and Safari.
export function supported() { return !!navigator.usb; }

// ST's vendor id; productIds (from StLink.ProductIds) are the ST-LINKs Wren works with, so
// another ST device the site was allowed (an STM32 board's own USB, say) is never taken for one.
const vendorId = 0x0483;

// An ST-LINK this site may already use (allowed on an earlier visit), else null.
export async function known(productIds) {
    const devices = await navigator.usb.getDevices();
    return devices.find(d => d.vendorId === vendorId && productIds.includes(d.productId)) ?? null;
}

// Asks the person to pick an ST-LINK; the browser shows its own list. productIds arrives from
// C# as a typed array, whose map would make numbers, so Array.from builds the filters.
export async function choose(productIds) {
    return await navigator.usb.requestDevice({ filters: Array.from(productIds, productId => ({ vendorId, productId })) });
}

export async function open(device) {
    if (!device.opened) await device.open();
    if (device.configuration === null) await device.selectConfiguration(1);
    await device.claimInterface(0);
}

export function productId(device) { return device.productId; }

// Sends the bytes; the number sent, or -1 when the ST-LINK stalled.
export async function write(device, endpoint, text) {
    const result = await device.transferOut(endpoint, toBytes(text).buffer);   // Chrome takes an ArrayBuffer
    return result.status === "ok" ? result.bytesWritten : -1;
}

// Up to length bytes, as base64; null when the ST-LINK stalled.
export async function read(device, endpoint, length) {
    const result = await device.transferIn(endpoint, length);
    if (result.status !== "ok") return null;
    return toText(new Uint8Array(result.data.buffer, result.data.byteOffset, result.data.byteLength));
}

export async function clear(device, direction, endpoint) { await device.clearHalt(direction, endpoint); }

export async function close(device) {
    try { await device.close(); } catch { }
}
