using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Wren.Link;
using Wren.Script;

namespace Wren;

/// <summary>A grid of the program store's blocks and the writes the board has recorded for each.</summary>
public partial class WearWindow : Window
{
    /// <summary>The rated program/erase cycles of a Thing's (STM8S003) flash.</summary>
    public const int RatedWrites = 100;

    public WearWindow() : this(new StoreWear(new int[StoreLayout.Version3.Blocks], Array.Empty<int>(), 0, 0, StoreLayout.Version3.StoreAddress)) { }

    private readonly WindowLayout layout;

    public WearWindow(StoreWear wear)
    {
        InitializeComponent();
        layout = new WindowLayout(this, SavedSettings.Current.WearWindow);
        Closing += (_, _) =>
        {
            KeepLayout();
            SavedSettings.Save();
        };
        Fill(wear);
    }

    private void OnClose(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => Close();

    /// <summary>Puts this window's placement in the settings (saved when a window closes).</summary>
    public void KeepLayout() => SavedSettings.Current.WearWindow = layout.Placement;

    /// <summary>Fills the summary and the grid from a fresh reading.</summary>
    public void Fill(StoreWear wear)
    {
        Cells.Children.Clear();
        var program = wear.ProgramBlocks.ToHashSet();
        var layout = wear.Program is { Count: > 0 } bytes ? ProgramLayout.Of(bytes, wear.Board) : null;
        Parts.Text = layout == null ? "" :
            $"The program: header and handlers {layout.Bytes(ProgramPart.Header)} bytes, " +
            (layout.GlyphBytes > 0 ? $"glyphs {layout.GlyphBytes} ({GlyphCount(layout)}), " : "") +
            $"code {layout.Bytes(ProgramPart.Code)}, text {layout.Bytes(ProgramPart.Text)}.";
        Legend.Children.Clear();
        if (layout != null)
            foreach (var (part, name) in PartNames)
                Legend.Children.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Margin = new Thickness(0, 0, 14, 0),
                    Children =
                    {
                        new Border { Width = 12, Height = 12, Background = new SolidColorBrush(PartColour(part)), Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center },
                        new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center },
                    },
                });
        int most = wear.WriteCounts.Count > 0 ? wear.WriteCounts.Max() : 0;
        int total = wear.WriteCounts.Sum();
        Summary.Text = $"{wear.Uploads} upload{(wear.Uploads == 1 ? "" : "s")}.  " +
                       (wear.ProgramLength > 0
                           ? $"Program: {wear.ProgramLength} bytes in block{(program.Count == 1 ? "" : "s")} {string.Join(", ", wear.ProgramBlocks)}.  "
                           : "No program.  ") +
                       $"Most writes to one block: {most} of about {RatedWrites}.  Writes in all: {total}." +
                       (wear.Installs >= 0 ? $"  Kernel installs counted: {wear.Installs}." : "");

        for (int block = 0; block < wear.WriteCounts.Count; block++)
        {
            int writes = block < wear.WriteCounts.Count ? wear.WriteCounts[block] : 0;
            bool holdsProgram = program.Contains(block);
            int address = wear.StoreAddress + block * ProgramStore.BlockSize;
            int index = wear.ProgramBlocks.ToList().IndexOf(block);
            int[]? held = layout != null && index >= 0 ? layout.InBlock(index) : null;
            var cell = new Border
            {
                Background = new SolidColorBrush(Shade(writes)),
                BorderBrush = holdsProgram ? ProgramBorder() : new SolidColorBrush(Color.Parse("#A3BDE3")),
                BorderThickness = new Thickness(holdsProgram ? 3 : 1),
                CornerRadius = new CornerRadius(3),
                Margin = new Thickness(2),
                Padding = new Thickness(2, 4),
                Child = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = $"Block {block}", FontSize = 10, Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center },
                        new TextBlock { Text = writes.ToString(), FontSize = 18, Foreground = Brushes.Black, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center },
                        new TextBlock { Text = $"${address:X4}", FontSize = 10, Foreground = Brushes.Black, Opacity = 0.7, HorizontalAlignment = HorizontalAlignment.Center },
                        Stripe(held),
                    },
                },
            };
            ToolTip.SetTip(cell, $"Store block {block} at ${address:X4}-${address + 63:X4}: written {writes} time{(writes == 1 ? "" : "s")}" +
                                 (held != null ? $"; holds part {index + 1} of the program: {Holds(held)}"
                                  : holdsProgram ? "; holds part of the current program" : ""));
            Cells.Children.Add(cell);
        }
    }

    private static readonly (ProgramPart Part, string Name)[] PartNames =
    {
        (ProgramPart.Header, "Header and handlers"), (ProgramPart.Glyphs, "Glyphs"), (ProgramPart.Code, "Code"), (ProgramPart.Text, "Text"),
    };

    /// <summary>Strong colours, so they read on any wear shade.</summary>
    public static Color PartColour(ProgramPart part) => part switch
    {
        ProgramPart.Header => Color.Parse("#7E57C2"),
        ProgramPart.Glyphs => Color.Parse("#E07A1F"),
        ProgramPart.Code => Color.Parse("#1F6FD1"),
        _ => Color.Parse("#2E9E55"),
    };

    private static string GlyphCount(ProgramLayout layout) =>
        string.Join(" and ", new[] { (layout.NormalGlyphs, "NORMAL"), (layout.LargeGlyphs, "LARGE") }
            .Where(g => g.Item1 > 0).Select(g => $"{g.Item1} {g.Item2}"));

    /// <summary>The bytes of each part a block holds, in words.</summary>
    private static string Holds(int[] held) =>
        string.Join(", ", PartNames.Where(p => held[(int)p.Part] > 0).Select(p => $"{p.Name.ToLowerInvariant()} {held[(int)p.Part]}")) +
        (held.Sum() < ProgramStore.BlockSize ? $", unused {ProgramStore.BlockSize - held.Sum()}" : "") + " bytes";

    /// <summary>A bar across a program block, each part as wide as its share of the 64 bytes.</summary>
    private static Control Stripe(int[]? held)
    {
        var grid = new Grid { Height = 6, Margin = new Thickness(0, 3, 0, 0) };
        if (held == null) return grid;
        foreach (var (part, _) in PartNames)
        {
            if (held[(int)part] == 0) continue;
            grid.ColumnDefinitions.Add(new ColumnDefinition(held[(int)part], GridUnitType.Star));
            var piece = new Border { Background = new SolidColorBrush(PartColour(part)) };
            Grid.SetColumn(piece, grid.ColumnDefinitions.Count - 1);
            grid.Children.Add(piece);
        }
        int unused = ProgramStore.BlockSize - held.Sum();
        if (unused > 0) grid.ColumnDefinitions.Add(new ColumnDefinition(unused, GridUnitType.Star));
        return grid;
    }

    /// <summary>The heavy border of the current program's blocks, from the theme: dark blue, or bright blue in dark mode.</summary>
    private IBrush ProgramBorder() =>
        this.TryFindResource("Win7ProgramBlock", ActualThemeVariant, out var found) && found is IBrush brush
            ? brush : new SolidColorBrush(Color.Parse("#1F4E99"));

    /// <summary>Pale green when unused, amber at half the rating, red at the rating and beyond.</summary>
    public static Color Shade(int writes)
    {
        double t = Math.Clamp(writes / (double)RatedWrites, 0, 1);
        Color green = Color.Parse("#E3F4DC"), amber = Color.Parse("#FCEFC2"), red = Color.Parse("#F4B8B0");
        return t < 0.5 ? Mix(green, amber, t * 2) : Mix(amber, red, (t - 0.5) * 2);
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}
