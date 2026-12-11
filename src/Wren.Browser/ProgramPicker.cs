using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Wren.Script;

namespace Wren;

/// <summary>
/// File → Open and Save As in the browser: the programs kept in this browser's cache in a list, as the
/// Windows dialogs show a folder. Open can delete one too.
/// </summary>
public sealed class ProgramPicker : HostedView
{
    private readonly BrowserFiles files;
    private readonly bool saving;
    private readonly string? current;
    private readonly ListBox list = new() { MinHeight = 220 };
    private readonly TextBox name = new();
    private readonly TextBlock problem = new() { Foreground = Avalonia.Media.Brushes.Firebrick, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private string? chosen;

    private ProgramPicker(BrowserFiles files, string? current, bool saving)
    {
        this.files = files;
        this.saving = saving;
        this.current = current;
        files.Refresh();
        Title = saving ? "Save the Wren BASIC program" : "Open a Wren BASIC program";
        OpenSize = new Size(440, 400);
        MinimumSize = new Size(360, 320);
        Fill();
        if (current != null && files.Programs.ContainsKey(current)) list.SelectedItem = current;
        name.Text = current ?? files.FreeName("Program.bas");

        var main = new Button { Content = saving ? "Save" : "Open", MinWidth = 80, IsDefault = true };
        main.Click += (_, _) => Finish();
        var cancel = new Button { Content = "Cancel", MinWidth = 80, IsCancel = true };
        cancel.Click += (_, _) => RequestClose();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
        if (!saving)
        {
            var delete = new Button { Content = "Delete", MinWidth = 80 };
            delete.Click += (_, _) => Delete();
            buttons.Children.Add(delete);
        }
        buttons.Children.Add(main);
        buttons.Children.Add(cancel);

        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is string selected) name.Text = selected;
        };
        list.DoubleTapped += (_, _) => Finish();

        var panel = new DockPanel { Margin = new Thickness(12) };
        var top = new TextBlock { Text = "Programs kept in this browser's cache:", Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        var bottom = new StackPanel { Spacing = 6, Margin = new Thickness(0, 8, 0, 8) };
        if (saving)
        {
            bottom.Children.Add(new TextBlock { Text = "Name:" });
            bottom.Children.Add(name);
        }
        bottom.Children.Add(problem);
        DockPanel.SetDock(bottom, Dock.Bottom);
        panel.Children.Add(top);
        panel.Children.Add(buttons);
        panel.Children.Add(bottom);
        panel.Children.Add(new Border { Classes = { "view" }, Child = list });
        Content = panel;
    }

    private void Fill() => list.ItemsSource = files.Programs.Keys.ToList();

    private void Finish()
    {
        if (saving)
        {
            string? tidy = ProgramArchive.Tidy(name.Text ?? "");
            if (tidy == null)
            {
                problem.Text = "That name cannot be used.";
                return;
            }
            // Another program of that name: replace it only on a second click.
            if (files.Programs.Keys.FirstOrDefault(k => string.Equals(k, tidy, StringComparison.OrdinalIgnoreCase)) is { } other
                && !string.Equals(other, current, StringComparison.OrdinalIgnoreCase)
                && problem.Text != Replace(other))
            {
                problem.Text = Replace(other);
                return;
            }
            chosen = tidy;
        }
        else
        {
            if (list.SelectedItem is not string selected) return;
            chosen = selected;
        }
        RequestClose();
    }

    private static string Replace(string other) => $"{other} is here already. Click Save again to replace it.";

    private void Delete()
    {
        if (list.SelectedItem is not string selected) return;
        if (problem.Text != $"Click Delete again to delete {selected} from this browser's cache.")
        {
            problem.Text = $"Click Delete again to delete {selected} from this browser's cache.";
            return;
        }
        problem.Text = files.Delete(selected) is { } why ? $"This browser's cache would not keep the change: {why}" : $"Deleted {selected}.";
        Fill();
    }

    /// <summary>The program to open, or null.</summary>
    public static async Task<string?> OpenAsync(BrowserFiles files, string? current)
    {
        var picker = new ProgramPicker(files, current, saving: false);
        await Host.Platform.Windows.ShowDialogAsync(picker);
        return picker.chosen;
    }

    /// <summary>The name to save as, or null.</summary>
    public static async Task<string?> SaveAsAsync(BrowserFiles files, string? current)
    {
        var picker = new ProgramPicker(files, current, saving: true);
        await Host.Platform.Windows.ShowDialogAsync(picker);
        return picker.chosen;
    }
}
