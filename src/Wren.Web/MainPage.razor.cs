using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Wren.Link;
using Wren.Script;

namespace Wren.Web;

public partial class MainPage
{
    private Shelf? shelf;
    private readonly Dictionary<Board, Kernel> kernels = new();
    private Emulation? emulation;
    private Board board = Board.OledThing;
    private string? current;
    private string text = "";
    private bool changedSinceBuild;
    private readonly List<string> messages = new();
    private string status = "";
    private string? menu;
    private string? dialog;
    private string dialogText = "";
    private string? dialogError;
    private CancellationTokenSource? saveDelay;
    private Task pendingSave = Task.CompletedTask;
    private ElementReference windowElement;
    private bool usbSupported;
    private bool thingBusy;
    private bool focused;

    /// <summary>The boards Wren offers (OfferedBoards), as the kernel names them.</summary>
    private static IEnumerable<Board> Boards => OfferedBoards.Boards(OfferedBoards.ShowUnfinishedBoards)
        .Select(c => c switch { BoardChoice.Thing => (Board?)Board.OledThing, BoardChoice.LedThing => Board.LedThing, _ => null })
        .OfType<Board>();

    private static string BoardName(Board b) => b == Board.LedThing ? "LED Thing" : "OLED Thing";

    protected override async Task OnInitializedAsync()
    {
        shelf = new Shelf(JS);
        await shelf.LoadAsync();
        board = Boards.Contains(shelf.Settings.Board) ? shelf.Settings.Board : Board.OledThing;
        usbSupported = await WebUsbPipe.SupportedAsync(JS);
        await Task.Yield();          // shows "Getting the kernel ready" while the kernels assemble
        foreach (var b in Boards) kernels[b] = BuiltIn.Kernel(b);
        emulation = new Emulation(kernels[board]);
        if (shelf.Programs.Count == 0)
        {
            // A first visit: start with the board's own program.
            string own = BuiltIn.OwnProgram(board);
            shelf.Programs[own] = BuiltIn.Example(board, own);
            shelf.Settings.Current = own;
            messages.Add($"Welcome. {own} is what the {BoardName(board)} does out of the box: press F8 to run it here. Programs you write are kept in this browser.");
        }
        Open(shelf.Settings.Current is { } c && shelf.Programs.ContainsKey(c) ? c : shelf.Programs.Keys.First());
        status = "Ready.";
    }

    // ---- Menus and keys ----

    /// <summary>
    /// Takes the keyboard when the page has loaded and after a menu or dialog closes (the item
    /// clicked is gone, and the keys with it), so F7 and F8 work without clicking first.
    /// </summary>
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (kernels.Count == 0) return;
        bool open = menu != null || dialog != null;
        if (!focused || (wasOpen && !open))
        {
            focused = true;
            await windowElement.FocusAsync();
        }
        wasOpen = open;
    }

    private bool wasOpen;

    private void Toggle(string name) => menu = menu == name ? null : name;

    private void CloseMenu() => menu = null;

    private async Task OnKey(KeyboardEventArgs e)
    {
        if (dialog != null)
        {
            if (e.Key == "Escape") CloseDialog();
            else if (e.Key == "Enter" && dialog == "Rename") await FinishRename();
            return;
        }
        switch (e.Key)
        {
            case "F7": Build(); break;
            case "F8" when e.ShiftKey: Stop(); break;
            case "F8": Run(); break;
            case "Escape": menu = null; break;
        }
    }

    private static string DataUrl(string type, byte[] bytes) => $"data:{type};base64,{Convert.ToBase64String(bytes)}";

    // ---- Programs ----

    private void Open(string name)
    {
        current = name;
        text = shelf!.Programs[name];
        shelf.Settings.Current = name;
        changedSinceBuild = true;
        menu = null;
        pendingSave = SaveSoon(0);
    }

    private void Edited()
    {
        if (current == null) return;
        shelf!.Programs[current] = text;
        changedSinceBuild = true;
        pendingSave = SaveSoon(800);
    }

    /// <summary>Saves to the browser once typing has paused for delayMs.</summary>
    private async Task SaveSoon(int delayMs)
    {
        saveDelay?.Cancel();
        var mine = saveDelay = new CancellationTokenSource();
        try
        {
            await Task.Delay(delayMs, mine.Token);
        }
        catch (TaskCanceledException)
        {
            return;
        }
        if (await shelf!.SaveAsync() is { } problem)
        {
            messages.Add(problem);
            StateHasChanged();
        }
    }

    private void NewProgram()
    {
        string name = shelf!.FreeName("Program.bas");
        shelf.Programs[name] = board == Board.LedThing
            ? "' The inputs b7-b0 on the LEDs.\n\nON CHANGE\n  LEDS VALUE\nEND ON\n"
            : "' The inputs b7-b0 as two hex digits.\n\nON CHANGE\n  CLS\n  HEX 16, 2, VALUE, 2, LARGE\n  SHOW\nEND ON\n";
        Open(name);
        StartRename();
    }

    private void OpenExample(string name)
    {
        string mine = shelf!.FreeName(name);
        shelf.Programs[mine] = BuiltIn.Example(board, name);
        Open(mine);
        messages.Add($"Opened a copy of the example {name} as {mine}.");
    }

    private async Task OnOpenFiles(InputFileChangeEventArgs e)
    {
        menu = null;
        string? last = null;
        foreach (var file in e.GetMultipleFiles(100))
        {
            try
            {
                using var stream = file.OpenReadStream(4_000_000);
                using var memory = new MemoryStream();
                await stream.CopyToAsync(memory);
                IReadOnlyList<ProgramFile> found = file.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                    ? ProgramArchive.Read(memory.ToArray())
                    : new[] { new ProgramFile(ProgramArchive.Tidy(file.Name) ?? "Program.bas", System.Text.Encoding.UTF8.GetString(memory.ToArray())) };
                foreach (var program in found)
                {
                    // A program of the same name and text is already here: nothing to add.
                    if (shelf!.Programs.TryGetValue(program.Name, out var same) && same == program.Text) { last = program.Name; continue; }
                    last = shelf.FreeName(program.Name);
                    shelf.Programs[last] = program.Text;
                    messages.Add(last == program.Name ? $"Opened {last}." : $"Opened {program.Name} as {last}: a different {program.Name} is already here.");
                }
                if (found.Count == 0) messages.Add($"{file.Name} holds no .bas files.");
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                messages.Add($"Could not open {file.Name}: {ex.Message}");
            }
        }
        if (last != null) Open(last);
    }

    private void StartRename()
    {
        menu = null;
        if (current == null) return;
        dialog = "Rename";
        dialogText = current;
        dialogError = null;
    }

    private async Task FinishRename()
    {
        string? name = ProgramArchive.Tidy(dialogText);
        if (name == null) { dialogError = "That name cannot be used."; return; }
        if (!string.Equals(name, current, StringComparison.OrdinalIgnoreCase) && shelf!.Programs.ContainsKey(name))
        {
            dialogError = $"There is already a program called {name}.";
            return;
        }
        shelf!.Programs.Remove(current!);
        shelf.Programs[name] = text;
        CloseDialog();
        Open(name);
        await shelf.SaveAsync();
    }

    private void StartDelete()
    {
        menu = null;
        if (current != null) dialog = "Delete";
    }

    private async Task FinishDelete()
    {
        shelf!.Programs.Remove(current!);
        messages.Add($"Deleted {current}.");
        CloseDialog();
        if (shelf.Programs.Count == 0)
        {
            current = null;
            text = "";
            shelf.Settings.Current = null;
        }
        else Open(shelf.Programs.Keys.First());
        await shelf.SaveAsync();
    }

    private void CloseDialog()
    {
        dialog = null;
        dialogError = null;
    }

    // ---- Board, build and run ----

    private void ChooseBoard(Board b)
    {
        menu = null;
        if (b == board) return;
        emulation?.Stop();
        board = b;
        shelf!.Settings.Board = b;
        emulation = new Emulation(kernels[b]);
        changedSinceBuild = true;
        messages.Add($"Board: the {BoardName(b)}. F8 runs the program on it.");
        status = "Ready.";
        pendingSave = SaveSoon(0);
    }

    /// <summary>Compiles the program for the board; errors go to Messages. The program, or null.</summary>
    private CompiledProgram? Build()
    {
        menu = null;
        if (current == null) return null;
        messages.Clear();
        var program = Compiler.Compile(text, board);
        if (!program.Success)
        {
            foreach (var error in program.Errors) messages.Add(error.ToString());
            messages.Add("Build failed.");
            status = "Build failed.";
            return null;
        }
        changedSinceBuild = false;
        messages.Add($"Built {current}: {program.Image.Length} bytes in {program.Blocks} blocks.");
        status = "Built.";
        return program;
    }

    private void Run()
    {
        menu = null;
        var program = Build();
        if (program == null) return;
        emulation!.Start(program);
        status = $"Running {current} on the emulated {BoardName(board)}.";
    }

    private void Stop()
    {
        menu = null;
        if (emulation?.Running != true) return;
        emulation.Stop();
        status = "Stopped.";
    }

    private void EmulationStopped()
    {
        if (emulation?.Stopped() is { } why)
        {
            messages.Add(why);
            status = why;
        }
        StateHasChanged();
    }

    // ---- The real Thing, through an ST-LINK over WebUSB ----

    /// <summary>
    /// Opens the ST-LINK, does the work and lets it go again, reporting progress in the status
    /// bar and a failure in Messages. With ask, the browser asks which ST-LINK to use; else the
    /// one allowed before is used, without asking.
    /// </summary>
    private async Task ThingWork(string what, Func<ThingLink, Task> work, bool ask = false)
    {
        menu = null;
        if (thingBusy) return;
        thingBusy = true;
        status = what + "…";
        StateHasChanged();
        ThingLink? link = null;
        try
        {
            link = await ThingLink.OpenUsbAsync(await WebUsbPipe.OpenAsync(JS, ask));
            // A browser's shortest timer wait is several milliseconds, and the ST-LINK is polled
            // thousands of times with 1 ms waits: those only yield, as a USB round trip takes about that.
            link.Link.Delay = async ms => { if (ms <= 1) await Task.Yield(); else await Task.Delay(ms); };
            link.Programmer.Progress += ShowProgress;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            await work(link);
            messages.Add($"{what}: {clock.Elapsed.TotalSeconds:F1} s.");
        }
        catch (Exception ex) when (ex is LinkException or InvalidOperationException or TimeoutException)
        {
            messages.Add($"{what}: {ex.Message}");
            status = what + " failed: see Messages.";
        }
        finally
        {
            link?.Dispose();
            thingBusy = false;
            StateHasChanged();
        }
    }

    private void ShowProgress(string line)
    {
        status = line;
        messages.Add(line);
        StateHasChanged();
    }

    private Task ConnectThing() => ThingWork("Connect", async link =>
    {
        messages.Clear();
        foreach (string line in link.About) messages.Add(line);
        await link.Target.ConnectAsync();
        await SayStatusAsync(link);
        if (!link.Target.NoAccess) await link.Programmer.RunAsync();     // let go: the Thing runs on
        status = "The ST-LINK and the Thing answer: see Messages.";
    }, ask: true);

    private void StartInstallKernel()
    {
        menu = null;
        dialog = "Install kernel";
    }

    private Task FinishInstallKernel()
    {
        CloseDialog();
        return ThingWork("Install kernel", async link =>
        {
            messages.Clear();
            await link.Target.ConnectAsync();
            if (link.Target.NoAccess)
            {
                messages.Add("Read-out protection is on: the Thing cannot be read or written. The Windows app's Tools → Firmware… can remove it.");
                return;
            }
            int written = await link.Programmer.InstallKernelAsync(Boards.Select(b => kernels[b].Image), wren24: false);
            messages.Add($"Kernel installed: {written} block{(written == 1 ? "" : "s")} written.");
            await SayStatusAsync(link);
            await link.Programmer.RunAsync();
            status = "Kernel installed.";
        });
    }

    private Task UploadAndRun()
    {
        var program = Build();
        if (program == null) return Task.CompletedTask;
        string name = current!;
        return ThingWork("Upload and run", async link =>
        {
            var debugger = await ThingDebugger.AttachAsync(link, kernels[board]);
            await debugger.StartAsync(program, debug: false);
            messages.Add($"{name} is running on the Thing.");
            status = $"Running {name} on the Thing.";
        });
    }

    /// <summary>What the Thing holds, in Messages: its board, its firmware and its program.</summary>
    private async Task SayStatusAsync(ThingLink link)
    {
        if (link.Target.NoAccess)
        {
            messages.Add("Read-out protection is on: the Thing cannot be read. The Windows app's Tools → Firmware… can remove it.");
            return;
        }
        var found = (await link.Programmer.DetectBoardAsync()).Board;
        if (found == Board.Wren24) found = Board.OledThing;     // Wren 24 looks like an OLED Thing to SWIM
        var kernel = kernels.GetValueOrDefault(found) ?? kernels[Board.OledThing];
        var s = await link.Programmer.ReadStatusAsync(kernel.Image);
        string boardName = found switch { Board.OledThing => "OLED Thing", Board.LedThing => "LED Thing", _ => "not known" };
        if (s.Info is { } info) boardName += $", {info.EepromSize} bytes of EEPROM";
        messages.Add("Board: " + boardName);
        messages.Add("Firmware: " + s.Flash switch
        {
            FlashContents.Empty => "empty (Install kernel puts Wren's on it)",
            FlashContents.OtherFirmware => "not Wren's (Install kernel replaces it)",
            FlashContents.WrenKernelOlder => "Wren's kernel, out of date (Install kernel updates it)",
            FlashContents.WrenKernelOtherBuild => $"Wren's kernel, out of date (Install kernel updates {s.KernelBlocksDiffering} block{(s.KernelBlocksDiffering == 1 ? "" : "s")})",
            _ => "Wren's kernel, up to date",
        });
        if (s.HasKernel) messages.Add("Program: " + (s.ProgramLength > 0 ? $"{s.ProgramLength} bytes" : "none"));
        if (found is Board.OledThing or Board.LedThing && found != board)
            messages.Add($"This is an {BoardName(found)}: choose Board → {BoardName(found)} to build for it.");
    }
}
