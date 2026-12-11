// Why this file exists: a browser starts a WebAssembly app from JavaScript. These lines start
// .NET, which runs Wren (Program.cs), and fill the loading screen's bar as Wren's files arrive:
// the bytes received against size.txt, the total the publish step (web.yml) writes beside this
// page. The first visit downloads about 9 MB; later visits come from the browser's cache.
// Nothing else is here. Nobody needs to edit this file.
import { dotnet } from './_framework/dotnet.js'

const bar = document.getElementById('bar');
const note = document.getElementById('note');
let total = 0, received = 0;
try { total = Number(await (await fetch('./size.txt', { cache: 'no-store' })).text()) || 0; } catch { }

function show() {
    if (total <= 0) return;
    const part = Math.min(1, received / total);
    bar.style.width = (100 * part) + '%';
    note.textContent = part < 1 ? `Loading Wren… ${Math.floor(100 * part)}%` : 'Starting Wren…';
}

// Each file as .NET would fetch it, counted as it streams in.
function counted(response) {
    if (!response.ok || !response.body) return response;
    const reader = response.body.getReader();
    const stream = new ReadableStream({
        async pull(controller) {
            const { done, value } = await reader.read();
            if (done) { controller.close(); return; }
            received += value.length;
            show();
            controller.enqueue(value);
        }
    });
    return new Response(stream, { status: response.status, statusText: response.statusText, headers: response.headers });
}

const runtime = await dotnet
    .withResourceLoader((type, name, defaultUri, integrity) =>
        name.endsWith('.js') ? null : fetch(defaultUri, { integrity }).then(counted))   // scripts load as .NET loads them
    .withModuleConfig({ onDownloadResourceProgress: (loaded, all) => { if (loaded === all) note.textContent = 'Starting Wren…'; } })
    .withApplicationArgumentsFromQuery()
    .create();
await runtime.runMain();
