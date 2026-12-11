using System.Runtime.InteropServices.JavaScript;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Wren.Script;

namespace Wren;

/// <summary>
/// What only the browser's File menu has: Examples, as the Arduino IDE has them (a copy of any
/// program from the repository's programs folder, by board), and the ways in and out of the
/// browser: Open from this computer (.bas files, or a zip of them) and the downloads.
/// </summary>
public static class BrowserFileMenu
{
    public static void Extend(MenuItem file, MainView view, BrowserFiles files)
    {
        var examples = new MenuItem { Header = "E_xamples" };
        foreach (var board in OfferedBoards.KernelBoards())
        {
            var programs = BuiltIn.Examples(board);
            if (programs.Count == 0) continue;
            var folder = new MenuItem { Header = "_" + OfferedBoards.Name(board) };
            foreach (string example in programs)
            {
                var item = new MenuItem { Header = example.Replace("_", "__") };
                item.Click += async (_, _) => await OpenExample(view, files, board, example);
                folder.Items.Add(item);
            }
            examples.Items.Add(folder);
        }

        var upload = new MenuItem { Header = "Open from this _computer…" };
        upload.Click += async (_, _) => await OpenFromComputer(view, files);
        var downloadOne = new MenuItem { Header = "_Download this program…" };
        downloadOne.Click += async (_, _) => await DownloadThis(view);
        var downloadAll = new MenuItem { Header = "Download _all programs (zip)…" };
        downloadAll.Click += async (_, _) => await DownloadAll(view, files);

        // After Reload: Examples, then the ways in and out of the browser.
        int at = file.Items.IndexOf(file.Items.OfType<MenuItem>().First(m => m.Header is "_Reload")) + 1;
        foreach (var item in new Control[] { new Separator(), examples, new Separator(), upload, downloadOne, downloadAll }.Reverse())
            file.Items.Insert(at, item);
    }

    private static async Task OpenExample(MainView view, BrowserFiles files, Board board, string example)
    {
        if (!await view.MayCloseAsync()) return;
        string text = BuiltIn.Example(board, example);
        files.Refresh();
        // Opened before and not changed: open that copy again.
        bool same = files.Programs.TryGetValue(example, out var kept) && kept == text;
        string name = same ? example : files.FreeName(example);
        if (!same && files.Put(name, text) is { } problem)
        {
            view.Tell($"This browser's cache would not keep the example {example}: {problem}. Download your programs with File → Download all programs, then delete some.");
            return;
        }
        await view.OpenAsync(name, ask: false);
        view.Tell(name == example ? $"The example {example}, kept in this browser's cache." : $"A copy of the example {example}, as {name}.");
    }

    private static async Task OpenFromComputer(MainView view, BrowserFiles files)
    {
        var top = TopLevel.GetTopLevel(view)!;
        var picked = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Wren BASIC programs from this computer",
            AllowMultiple = true,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Wren BASIC, or a zip of programs") { Patterns = new[] { "*.bas", "*.zip" } },
                new FilePickerFileType("All files") { Patterns = new[] { "*" } },
            },
        });
        var said = new List<string>();
        var found = new List<ProgramFile>();
        foreach (var file in picked)
        {
            try
            {
                if (file.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    var programs = ProgramArchive.Read(await BrowserFiles.ReadBytes(file), out var skipped);
                    if (programs.Count == 0 && skipped.Count == 0) said.Add($"{file.Name} holds no .bas files.");
                    foreach (string name in skipped) said.Add($"Skipped {name} in {file.Name}: Wren cannot use its name.");
                    found.AddRange(programs);
                }
                else
                    found.Add(new ProgramFile(ProgramArchive.Tidy(file.Name) ?? files.FreeName("Program.bas"), await BrowserFiles.ReadText(file)));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                said.Add($"Could not open {file.Name}: {ex.Message}");
            }
        }
        // Opening the last of them replaces the program in the editor: ask about unsaved edits before adding any.
        if (found.Count > 0 && !await view.MayCloseAsync())
        {
            view.Tell("Nothing was added.");
            return;
        }
        files.Refresh();
        string? last = null;
        foreach (var program in found)
        {
            // The same name and text is here already: nothing to add.
            if (files.Programs.TryGetValue(program.Name, out var same) && same == program.Text)
            {
                last = program.Name;
                continue;
            }
            string name = files.FreeName(program.Name);
            if (files.Put(name, program.Text) is { } problem)
            {
                said.Add($"This browser's cache would not keep {program.Name}: {problem}. Download your programs with File → Download all programs, then delete some.");
                continue;
            }
            last = name;
            said.Add(name == program.Name ? $"Added {name}." : $"Added {program.Name} as {name}: another {program.Name} is here already.");
        }
        if (last != null) await view.OpenAsync(last, ask: false);
        foreach (string line in said) view.Tell(line);
    }

    private static async Task DownloadThis(MainView view)
    {
        string name = view.ProgramId ?? "Program.bas";
        await Download(view, name, "Wren BASIC", "*.bas", Encoding.UTF8.GetBytes(view.ProgramText));
    }

    private static async Task DownloadAll(MainView view, BrowserFiles files)
    {
        byte[] zip = ProgramArchive.Write(files.Programs.Select(p => new ProgramFile(p.Key, p.Value)));
        await Download(view, $"Wren programs {DateTime.Now:yyyy-MM-dd}.zip", "Zip", "*.zip", zip);
    }

    private static async Task Download(MainView view, string name, string kind, string pattern, byte[] bytes)
    {
        var top = TopLevel.GetTopLevel(view)!;
        if (!top.StorageProvider.CanSave)
        {
            view.Tell("This browser cannot save files to this computer: open Wren in Chrome or Edge to download.");
            return;
        }
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save to this computer",
            SuggestedFileName = name,
            FileTypeChoices = new[] { new FilePickerFileType(kind) { Patterns = new[] { pattern } } },
        });
        if (file == null) return;
        await using (var stream = await file.OpenWriteAsync()) await stream.WriteAsync(bytes);
        view.Tell($"Saved {file.Name} to this computer.");
    }
}

/// <summary>Write image… in the browser: Digicool's firmware fetched from GitHub, or a file from this computer.</summary>
public sealed class FirmwareChooser : HostedView
{
    public const string FromComputer = "\u0001computer";
    private string? chosen;

    private FirmwareChooser(IReadOnlyList<string> fetched)
    {
        Title = "Choose a firmware image to write to the Thing";
        OpenSize = new Size(440, 340);
        MinimumSize = new Size(360, 260);
        var list = new ListBox { ItemsSource = fetched };
        if (fetched.Count > 0) list.SelectedIndex = 0;
        var write = new Button { Content = "Write", MinWidth = 80, IsDefault = true, IsEnabled = fetched.Count > 0 };
        write.Click += (_, _) =>
        {
            chosen = list.SelectedItem as string;
            if (chosen != null) RequestClose();
        };
        list.DoubleTapped += (_, _) =>
        {
            chosen = list.SelectedItem as string;
            if (chosen != null) RequestClose();
        };
        var computer = new Button { Content = "From this computer…" };
        computer.Click += (_, _) =>
        {
            chosen = FromComputer;
            RequestClose();
        };
        var cancel = new Button { Content = "Cancel", MinWidth = 80, IsCancel = true };
        cancel.Click += (_, _) => RequestClose();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(computer);
        buttons.Children.Add(write);
        buttons.Children.Add(cancel);
        var top = new TextBlock
        {
            Text = fetched.Count > 0 ? "Digicool's firmware, fetched from Digicool's GitHub:" : "Digicool's firmware has not been fetched from GitHub (offline?).",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6),
        };
        var panel = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(top);
        panel.Children.Add(buttons);
        panel.Children.Add(new Border { Classes = { "view" }, Child = list });
        Content = panel;
    }

    /// <summary>The name of a fetched file, FromComputer, or null.</summary>
    public static async Task<string?> AskAsync(IReadOnlyList<string> fetched)
    {
        var chooser = new FirmwareChooser(fetched);
        await Host.Platform.Windows.ShowDialogAsync(chooser);
        return chooser.chosen;
    }
}

/// <summary>The page itself: its title, and whether closing the tab would lose unsaved edits (main.js asks).</summary>
public static partial class BrowserPage
{
    /// <summary>The view whose unsaved edits the page asks about before the tab closes.</summary>
    public static MainView? View { get; set; }

    /// <summary>True when the program in the editor has edits not saved (main.js asks before the tab closes or reloads).</summary>
    [JSExport]
    public static bool HasUnsavedChanges() => View?.HasChanges == true;

    public static void SetTitle(string title)
    {
        try
        {
            JSHost.GlobalThis.GetPropertyAsJSObject("document")?.SetProperty("title", title);
        }
        catch (JSException)
        {
        }
    }
}
