using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Wren.Asm;
using Wren.Link;
using Wren.Script;

namespace Wren;

/// <summary>Tools → Firmware: sets a real Thing up through an ST-LINK or a Pico, and checks it.</summary>
public partial class FirmwareView : HostedView
{
    private readonly Kernel? oledKernel, ledKernel, wren24Kernel;
    private readonly Func<bool> wantsWren24;

    /// <summary>The kernel for the connected Thing's board (the OLED Thing's when the board is not known).</summary>
    private Kernel? kernel;
    private IReadOnlyList<ProgrammerInfo> devices = Array.Empty<ProgrammerInfo>();
    private readonly LinkHold<ThingLink> hold = new();

    /// <summary>The Thing this window is connected to; null while it is being let go.</summary>
    private ThingLink? link => hold.Link;

    /// <summary>How a Wren 24's own USB port is opened.</summary>
    internal static Func<string, KernelLink> OpenKernelLink = port => new KernelLink(new SerialKernelPort(port));

    /// <summary>
    /// The port of the Wren 24 this window reads over USB; null when none. The port is opened for
    /// each reading and closed again, so the main window can run programs on the board meanwhile.
    /// </summary>
    private string? usbPort;

    /// <summary>The Thing could not be started as it was let go: what to tell the user, wherever this window is by then.</summary>
    public event Action<string>? LeftStopped;

    /// <summary>A job on the Thing is running (Work).</summary>
    private bool working;
    private bool kernelConfirmed;
    private bool hasWrenKernel;
    private bool hasCurrentKernel;

    /// <summary>The Thing holds exactly the kernel this Wren installs: Install kernel has nothing to do.</summary>
    private bool kernelUpToDate;
    private (string Name, string Text)? imageToWrite;

    /// <summary>Watches the serial ports: the list follows them, and an unplugged programmer is let go.</summary>
    private readonly DispatcherTimer portWatch = new() { Interval = TimeSpan.FromSeconds(1) };
    private HashSet<string>? portNames;

    private static IWrenPlatform Platform => Host.Platform;

    public FirmwareView() : this(null, null) { }

    /// <summary>
    /// For setting a Thing up and checking it: install the kernel, restore factory settings,
    /// write images, read the wear, run the checks. Programs are uploaded, run and debugged
    /// from the main window (Debug → Target → Thing on the programmer).
    /// </summary>
    public FirmwareView(Kernel? oledKernel, Kernel? ledKernel, Kernel? wren24Kernel = null, Func<bool>? wantsWren24 = null)
    {
        InitializeComponent();
        this.oledKernel = oledKernel;
        this.ledKernel = ledKernel;
        this.wren24Kernel = wren24Kernel;
        this.wantsWren24 = wantsWren24 ?? (() => false);
        kernel = oledKernel;
        Title = "Wren — Firmware";
        OpenSize = new Avalonia.Size(720, 560);
        MinimumSize = new Avalonia.Size(560, 420);
        UpdateButtons();
        OnFind(null, new RoutedEventArgs());
        portNames = Platform.SerialPortNames();
        if (portNames != null)
        {
            portWatch.Tick += (_, _) => WatchPorts();
            portWatch.Start();
        }
        CheckDigicoolFirmware();
    }

    public override bool KeepsPlacement => true;

    public override WindowPlacement? Placement
    {
        get => SavedSettings.Current.ProgrammerWindow;
        set => SavedSettings.Current.ProgrammerWindow = value;
    }

    /// <summary>Closing: a connected Thing is let go, and runs.</summary>
    protected override void Closing()
    {
        portWatch.Stop();
        ReleaseThingAsync();
    }

    /// <summary>The letting go last started (by closing, say), for a host that must wait for it. It needs no UI thread.</summary>
    public Task Releasing => hold.Release;

    private static readonly Lazy<HttpClient> GitHub = new(DigicoolFirmware.CreateClient);

    /// <summary>
    /// Wren carries none of Digicool's firmware: each time this window opens it fetches any new
    /// or changed .s19 file from Digicool's GitHub into the per-user folder Write image… opens.
    /// Quiet in the background; offline, what was fetched before is still there.
    /// </summary>
    private async void CheckDigicoolFirmware()
    {
        var firmware = new DigicoolFirmware(GitHub.Value, Platform.DigicoolFolder);
        firmware.LearnFolder();
        var check = await firmware.UpdateAsync();
        foreach (string name in check.Downloaded) Log($"Digicool firmware: fetched {name} from Digicool's GitHub.");
        foreach (string failure in check.Failures) DiagnosticLog.Write($"Firmware: Digicool firmware: {failure}");
        if (check.Downloaded.Count == 0 && check.Failures.Count == 0)
            Log($"Digicool firmware: up to date ({check.UpToDate.Count} files).");
        else if (check.Failures.Count > 0)
            Log(check.UpToDate.Count + check.Downloaded.Count > 0
                ? $"Digicool firmware: not all checked ({check.Failures[0]})."
                : $"Digicool firmware: could not check Digicool's GitHub ({check.Failures[0]}).");
    }

    private void Log(string message)
    {
        DiagnosticLog.Write($"Firmware: {message}");
        Dispatcher.UIThread.Post(() =>
        {
            LogBox.Text += message + Environment.NewLine;
            LogBox.CaretIndex = LogBox.Text?.Length ?? 0;
        });
    }

    /// <summary>The window takes no clicks while a job runs on the Thing or the Thing is being let go.</summary>
    private void UpdateEnabled() => IsEnabled = !working && !hold.Releasing;

    private void UpdateButtons()
    {
        bool connected = link != null;
        bool open = connected && !link!.Target.NoAccess;
        ConnectButton.IsEnabled = !connected && usbPort == null && !heldByMainWindow && devices.Count > 0;
        DisconnectButton.IsEnabled = connected || usbPort != null || heldByMainWindow;
        KernelButton.IsEnabled = open && kernel != null && !kernelUpToDate;
        ImageButton.IsEnabled = connected;                     // on a protected Thing too: it removes the protection
        WearButton.IsEnabled = (open || usbPort != null) && hasWrenKernel;
        DebugChecksButton.IsEnabled = open && hasCurrentKernel && kernel != null;
        KernelButton.Content = kernelConfirmed ? "Click again to install" : "Install kernel";
        ImageButton.Content = imageToWrite is { } image ? $"Click again to write {image.Name}" : "Write image…";
    }

    /// <summary>Runs work off the UI thread, logging what it says and any failure.</summary>
    private async Task Work(string title, Func<Task> action)
    {
        working = true;
        UpdateEnabled();
        Log($"--- {title}");
        try
        {
            await hold.Run(action);
        }
        catch (Exception ex) when (ex is LinkException or InvalidOperationException or ArgumentException or IOException
            or UnauthorizedAccessException or TimeoutException)
        {
            Log($"Failed: {ex.Message}");
        }
        finally
        {
            working = false;
            UpdateEnabled();
            UpdateButtons();
        }
    }

    private void OnFind(object? sender, RoutedEventArgs e) => Refresh(quiet: false);

    private void Refresh(bool quiet)
    {
        devices = Platform.FindProgrammers(out string? why);
        DeviceBox.ItemsSource = devices;
        DeviceBox.SelectedIndex = ThingLink.Preferred(devices, SavedSettings.Current.LastProgrammer);
        if (why != null && !quiet) Log(why);
        Log(devices.Count == 0
            ? Platform.NoProgrammerHelp
            : $"Found: {string.Join(", ", devices)}");
        UpdateButtons();
    }

    private async void OnConnect(object? sender, RoutedEventArgs e)
    {
        if (DeviceBox.SelectedItem is not ProgrammerInfo device) return;
        if (device is Wren24PortInfo wren24)
        {
            await Work("Connect", () => ConnectOverUsbAsync(wren24.Port));
            return;
        }
        await Work("Connect", async () =>
        {
            var opened = await Platform.OpenProgrammerAsync(device);
            try
            {
                foreach (string line in opened.About) Log(line);
                await opened.Target.ConnectAsync();
                if (opened.Link is PicoLink pico)
                    Log($"Sync pulse: {pico.SyncMicroseconds:F1} µs (16 is right).");
                Log($"SWIM connected; the Thing's program is stopped while it is connected. SWIM_CSR = ${opened.Target.ConnectedCsr:X2}" +
                    (opened.Target.WaitedForAccess > 0 ? $", after waiting {opened.Target.WaitedForAccess} ms for the chip to allow memory access." : "."));
                if (opened.Target.NoAccess)
                {
                    const string text = "Read-out protection is on: the Thing cannot be read.\nWrite image… removes it (erasing the chip).";
                    Log(text);
                    Dispatcher.UIThread.Post(() => SetStatus(text));
                    hold.Take(opened);
                    return;
                }
                await ShowStatusAsync(opened);
                hold.Take(opened);
                SavedSettings.Current.LastProgrammer = device.ToString();
            }
            catch
            {
                opened.Dispose();
                throw;
            }
        });
    }

    /// <summary>Reads what a Wren 24 holds through its kernel, over its own USB port.</summary>
    private Task ConnectOverUsbAsync(string port)
    {
        if (wren24Kernel == null) throw new LinkException("This Wren has no Wren 24 kernel to compare with.");
        KernelStatus s;
        using (var l = OpenKernelLink(port)) s = l.ReadStatus(wren24Kernel);
        if (s.Hello.Board != Board.Wren24) throw new LinkException($"The board on {port} is not a Wren 24.");
        string firmware = s.KernelBlocksDiffering == 0
            ? "Wren's USB kernel, up to date"
            : $"Wren's USB kernel, from another build ({s.KernelBlocksDiffering} block{(s.KernelBlocksDiffering == 1 ? "" : "s")} differ): install it again through an ST-LINK or a Pico";
        string text = $"Board: Wren 24 on {port}" + (s.Hello.Info is { } info ? $", {info.EepromSize} bytes of EEPROM" : "") +
            $"\nFirmware: {firmware}" +
            $"\nProgram: {(s.ProgramLength > 0 ? $"{s.ProgramLength} bytes" : "none")}";
        Log(text);
        Dispatcher.UIThread.Post(() => SetStatus(text));
        hasWrenKernel = s.Hello.Info?.Layout == KernelLink.Store;
        usbPort = port;
        return Task.CompletedTask;
    }

    /// <summary>The status under the buttons, one statement a line: each label (before its colon) in bold.</summary>
    private void SetStatus(string text)
    {
        var inlines = new InlineCollection();
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) inlines.Add(new LineBreak());
            int colon = lines[i].IndexOf(": ", StringComparison.Ordinal);
            if (colon > 0 && colon <= 30)
            {
                inlines.Add(new Run(lines[i][..(colon + 1)]) { FontWeight = FontWeight.Bold });
                inlines.Add(new Run(lines[i][(colon + 1)..]));
            }
            else inlines.Add(new Run(lines[i]));
        }
        StatusText.Inlines = inlines;
    }

    /// <summary>What the Thing holds, as a few short lines under the buttons.</summary>
    private async Task ShowStatusAsync(ThingLink l)
    {
        var found = l.Target.NoAccess ? Board.Unknown : (await l.Programmer.DetectBoardAsync()).Board;
        // Wren 24 looks like an OLED Thing to SWIM; when Wren 24 is not offered (no kernel for
        // it here), it is shown and set up as one.
        if (found == Board.Wren24 && wren24Kernel == null) found = Board.OledThing;
        bool wren24 = wren24Kernel != null && (found == Board.Wren24 || (found == Board.OledThing && wantsWren24()));
        kernel = found == Board.LedThing ? ledKernel : wren24 ? wren24Kernel : oledKernel;
        var s = await l.Programmer.ReadStatusAsync(kernel?.Image);
        hasWrenKernel = s.HasKernel;
        hasCurrentKernel = s.Info != null;
        kernelUpToDate = s.Flash == FlashContents.WrenKernel;
        string text;
        if (s.ReadOutProtected)
            text = "Read-out protection is on: the Thing cannot be read.\nWrite image… removes it (erasing the chip).";
        else
        {
            string board = found switch
            {
                Board.OledThing => "OLED Thing",
                Board.LedThing => "LED Thing",
                Board.Wren24 => "Wren 24",
                _ => "not known",
            };
            if (s.Info is { } info) board += $", {info.EepromSize} bytes of EEPROM";
            string firmware = s.Flash switch
            {
                FlashContents.Empty => "empty",
                FlashContents.OtherFirmware => "not Wren's (Install kernel replaces it)",
                FlashContents.WrenKernelOlder => "Wren's kernel, out of date (Install kernel updates it)",
                FlashContents.WrenKernelOtherBuild => $"Wren's kernel, out of date (Install kernel updates {s.KernelBlocksDiffering} block{(s.KernelBlocksDiffering == 1 ? "" : "s")})",
                _ => "Wren's kernel, up to date",
            };
            text = $"Board: {board}\nFirmware: {firmware}";
            if (s.HasKernel) text += $"\nProgram: {(s.ProgramLength > 0 ? $"{s.ProgramLength} bytes" : "none")}";
        }
        Log(text);
        Dispatcher.UIThread.Post(() => SetStatus(text));
    }

    private async void OnDisconnect(object? sender, RoutedEventArgs e)
    {
        if (heldByMainWindow) releaseMainWindow?.Invoke();
        else if (usbPort != null)
        {
            Log("Disconnected.");
            ForgetState();
            SetStatus("");
            UpdateButtons();
        }
        else await ReleaseThingAsync();
    }

    private bool heldByMainWindow;

    /// <summary>Asks the main window to stop debugging on the Thing, so this window can connect.</summary>
    private Action? releaseMainWindow;

    /// <summary>
    /// The main window holds the programmer while it runs a program on the Thing with the
    /// debugger: this window shows it connected there, and Disconnect stops that session.
    /// </summary>
    public void HeldByMainWindow(bool held, Action release)
    {
        releaseMainWindow = release;
        if (held == heldByMainWindow) return;
        heldByMainWindow = held;
        string text = held
            ? "Connected: the main window is debugging on the Thing.\nDisconnect stops that."
            : "The main window has let go of the Thing.";
        Log(text);
        SetStatus(text);
        UpdateButtons();
    }

    /// <summary>
    /// Lets go of the Thing, leaving it running (connected, its CPU is stalled): Disconnect,
    /// closing the window, and the main window taking the programmer to run or debug a program.
    /// Called on the UI thread; every caller gets the same letting go, which runs after any job in
    /// hand, with the window disabled, and needs no UI thread itself.
    /// </summary>
    public Task ReleaseThingAsync()
    {
        var release = hold.ReleaseAsync(LetGoAsync);
        if (release.IsCompleted) return release;
        ForgetState();
        UpdateEnabled();
        UpdateButtons();
        AfterRelease(release);
        return release;
    }

    /// <summary>Starts the Thing as it is let go (connected, its CPU is stalled); the link is closed after.</summary>
    private async Task LetGoAsync(ThingLink l)
    {
        try
        {
            if (!l.Target.NoAccess) await l.Programmer.RunAsync();
            Log("Disconnected: the Thing runs.");
        }
        catch (Exception ex) when (ex is LinkException or IOException or TimeoutException or InvalidOperationException or UnauthorizedAccessException)
        {
            string text = $"Could not start the board as it was let go: {ex.Message}\n" +
                "It may still be stopped, and a reset does not clear that: unplug its power (Wren 24: its USB cable) and plug it in again. " +
                "Next time, click Disconnect before taking the programmer's wires off.";
            Log(text);
            Dispatcher.UIThread.Post(() =>
            {
                SetStatus(text);
                LeftStopped?.Invoke(text.Replace('\n', ' '));
            });
        }
    }

    /// <summary>Once the Thing is let go, the window takes clicks again.</summary>
    private async void AfterRelease(Task release)
    {
        try
        {
            await release;
        }
        finally
        {
            UpdateEnabled();
            UpdateButtons();
        }
    }

    /// <summary>Closes the link (which never throws) and resets what this window knew about the Thing.</summary>
    private void Forget()
    {
        hold.Forget();
        ForgetState();
    }

    /// <summary>Resets what this window knew about the Thing.</summary>
    private void ForgetState()
    {
        usbPort = null;
        kernelConfirmed = false;
        hasWrenKernel = false;
        hasCurrentKernel = false;
        kernelUpToDate = false;
        imageToWrite = null;
    }

    /// <summary>
    /// Every second: when the serial ports change, the list follows (a Pico plugged in shows at
    /// once), and if the connected programmer's port has gone it was unplugged, so it is let go
    /// here rather than failing at the next click.
    /// </summary>
    private void WatchPorts()
    {
        var now = Platform.SerialPortNames() ?? new HashSet<string>();
        if (portNames != null && now.SetEquals(portNames)) return;
        portNames = now;
        if (link?.PortName is string port && !now.Contains(port))
        {
            Forget();
            const string text = "The programmer was unplugged. Plug it in again and click Connect.";
            Log($"{port} has gone: {text}");
            SetStatus(text);
        }
        if (usbPort != null && !now.Contains(usbPort))
        {
            string text = $"Wren 24 on {usbPort} was unplugged. Plug it in again and click Connect.";
            ForgetState();
            Log(text);
            SetStatus(text);
        }
        if (IsEnabled) Refresh(quiet: true);
        UpdateButtons();
    }

    private async void OnWriteImage(object? sender, RoutedEventArgs e)
    {
        if (link == null) return;
        if (imageToWrite == null)
        {
            var picked = await Platform.PickFirmwareImageAsync(TopLevel.GetTopLevel(this)!);
            if (picked is not { } chosen) return;
            imageToWrite = chosen;
            Log(link.Target.NoAccess
                ? $"Writing {chosen.Name} first removes read-out protection, which erases all the chip's flash and EEPROM, then writes the image, unprotected. Click again to go ahead."
                : $"{chosen.Name} will be written to the Thing's flash: only the blocks that differ, each costing one of a Thing's ~100 flash writes. " +
                  "The EEPROM is cleared (Wren's program table goes with Wren's kernel) and read-out protection stays off. Click again to go ahead.");
            UpdateButtons();
            return;
        }
        var (name, text) = imageToWrite.Value;
        imageToWrite = null;
        var l = link;
        await Work("Write image", async () =>
        {
            var image = MemoryImage.Parse(text);
            if (image.Count == 0) throw new InvalidOperationException($"{name} holds no S-records or Intel HEX data");
            l.Programmer.Progress += Log;
            try
            {
                await l.Programmer.ReplaceFirmwareAsync(image, name);
                await ShowStatusAsync(l);
            }
            finally
            {
                l.Programmer.Progress -= Log;
            }
        });
    }

    private async void OnWearReport(object? sender, RoutedEventArgs e)
    {
        StoreWear? wear = null;
        if (usbPort is string port)
            await Work("Wear report", () =>
            {
                using var usb = OpenKernelLink(port);
                wear = usb.ReadWear();
                return Task.CompletedTask;
            });
        else if (link is { } l) await Work("Wear report", async () => wear = await l.Programmer.ReadWearAsync());
        if (wear == null) return;
        await Platform.Windows.ShowDialogAsync(new WearView(wear));     // modal: it keeps the focus until Close
    }

    private void OnPicoWiring(object? sender, RoutedEventArgs e) => OpenSheet("Pico_Programmer_Wiring.png");

    private void OnStLinkWiring(object? sender, RoutedEventArgs e) => OpenSheet("StLink_Programmer_Wiring.png");

    private async void OpenSheet(string name)
    {
        if (await Platform.OpenDocumentAsync(TopLevel.GetTopLevel(this)!, $"docs/Infographics/{name}") is { } problem) Log(problem);
    }

    private void OnClose(object? sender, RoutedEventArgs e) => RequestClose();

    private void OnClearLog(object? sender, RoutedEventArgs e) => LogBox.Text = "";

    private async void OnCopyLog(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(LogBox.Text ?? "");
    }

    private async void OnDebugChecks(object? sender, RoutedEventArgs e)
    {
        if (link == null || kernel == null) return;
        var l = link;
        var k = kernel;
        DebugModuleFindings? found = null;
        await Work("Debug module checks", async () =>
        {
            bool hasProgram = (await l.Programmer.ReadStatusAsync(k.Image)).ProgramLength > 0;
            found = await new DebugModuleChecks(l.Target, k, Log).RunAsync(hasProgram);
        });
        if (found == null) return;
        static string Say(bool? r) => r switch { true => "yes", false => "no", null => "unknown" };
        Log($"Summary: breakpoint on reading flash {Say(found.ReadBreakpointOnFlash)}; reading RAM while idle {Say(found.LiveReadsWhileIdle)}; " +
            $"STALL stops the CPU {Say(found.StallStopsTheCpu)}; TIM4 freezes {Say(found.Tim4Freezes)}.");
    }

    private async void OnInstallKernel(object? sender, RoutedEventArgs e)
    {
        if (link == null || kernel == null) return;
        if (!kernelConfirmed)
        {
            kernelConfirmed = true;
            Log("Installing the kernel writes the flash blocks that differ from what the Thing holds. " +
                "A Thing's flash is rated for about 100 writes a block. Click again to go ahead.");
            UpdateButtons();
            return;
        }
        kernelConfirmed = false;
        var l = link;
        await Work("Install kernel", async () =>
        {
            l.Programmer.Progress += Log;
            try
            {
                await l.Programmer.InstallKernelAsync(new[] { oledKernel, ledKernel, wren24Kernel }.OfType<Kernel>().Select(k => k.Image), wantsWren24());
                await ShowStatusAsync(l);
            }
            finally
            {
                l.Programmer.Progress -= Log;
            }
        });
    }

}
