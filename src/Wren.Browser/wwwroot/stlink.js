// Why this file exists: browsers let only JavaScript reach USB (WebUSB). Wren's C# code
// (WebUsbPipe.cs) calls these few functions to pass bytes to and from an ST-LINK, as text in
// base64; everything else, the ST-LINK and SWIM protocols included, is C#. Nobody needs to
// edit this file.

const toBytes = text => Uint8Array.from(atob(text), c => c.charCodeAt(0));
const toText = bytes => btoa(String.fromCharCode(...bytes));

// True in browsers with WebUSB (Chrome, Edge, Opera); false in Firefox and Safari.
export function supported() { return !!navigator.usb; }

// An ST-LINK this site may already use (allowed on an earlier visit), else null.
export async function known() {
    const devices = await navigator.usb.getDevices();
    return devices.find(d => d.vendorId === 0x0483) ?? null;
}

// Asks the person to pick an ST-LINK; the browser shows its own list.
export async function choose() {
    return await navigator.usb.requestDevice({ filters: [{ vendorId: 0x0483 }] });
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
