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
        foreach (var (board, name) in new[] { (Board.OledThing, "_OLED Thing"), (Board.LedThing, "_LED Thing") })
        {
            var folder = new MenuItem { Header = name };
            foreach (string example in BuiltIn.Examples(board))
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
        string text = BuiltIn.Example(board, example);
        // Opened before and not changed: open that copy again.
        string name = files.Programs.TryGetValue(example, out var same) && same == text ? example : files.FreeName(example);
        files.Programs[name] = text;
        if (files.Save() is { } problem) view.Tell($"This browser's cache would not keep {name}: {problem}.");
        await view.OpenAsync(name);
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
        string? last = null;
        var said = new List<string>();
        foreach (var file in picked)
        {
            try
            {
                IReadOnlyList<ProgramFile> found = file.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                    ? ProgramArchive.Read(await BrowserFiles.ReadBytes(file))
                    : new[] { new ProgramFile(ProgramArchive.Tidy(file.Name) ?? "Program.bas", await BrowserFiles.ReadText(file)) };
                if (found.Count == 0) said.Add($"{file.Name} holds no .bas files.");
                foreach (var program in found)
                {
                    // The same name and text is here already: nothing to add.
                    if (files.Programs.TryGetValue(program.Name, out var same) && same == program.Text)
                    {
                        last = program.Name;
                        continue;
                    }
                    last = files.FreeName(program.Name);
                    files.Programs[last] = program.Text;
                    said.Add(last == program.Name ? $"Added {last}." : $"Added {program.Name} as {last}: another {program.Name} is here already.");
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                said.Add($"Could not open {file.Name}: {ex.Message}");
            }
        }
        if (files.Save() is { } problem) said.Add($"This browser's cache would not keep them: {problem}.");
        if (last != null) await view.OpenAsync(last);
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

/// <summary>The page itself: its title.</summary>
public static class BrowserPage
{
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
