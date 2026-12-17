# C# / .NET Project Rules
- Target the existing .NET version and C# language level defined in the `.csproj` files.
- Before finishing any multi-file change, run `dotnet build` to verify zero compiler errors, and `dotnet test` if test projects exist.
- Never read or modify `bin/`, `obj/`, `.vs/`, or NuGet package caches.
- Prefer nullable reference types, `async`/`await` with `CancellationToken` where appropriate, and file-scoped namespaces.
- Keep edits minimal and idiomatic; do not reformat untouched code or add new NuGet packages without asking first.
