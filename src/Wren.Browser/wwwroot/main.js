// Why this file exists: a browser starts a WebAssembly app from JavaScript. These lines start
// .NET, which runs Wren (Program.cs); nothing else is here. Nobody needs to edit this file.
import { dotnet } from './_framework/dotnet.js'

const runtime = await dotnet.withApplicationArgumentsFromQuery().create();
await runtime.runMain();
