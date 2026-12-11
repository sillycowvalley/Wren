using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Wren;

/// <summary>
/// The page as the browser shows it: the main view, with Wren's other windows (the Firmware and
/// Wear windows, the dialogs) as panels over it. A page has one window, so they are drawn as
/// windows inside it, with the same content as on Windows.
/// </summary>
public sealed class BrowserShell : Panel
{
    public BrowserShell(Control main)
    {
        // What the Windows 7 look gives a window (Win7.axaml), for the page, which has none.
        this[!TextElement.FontFamilyProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("WrenUiFont");
        this[!TextElement.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Win7Text");
        this[!BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Win7Window");
        TextElement.SetFontSize(this, 12);
        Children.Add(main);
        Children.Add(Layer);
    }

    /// <summary>Where the panels go, over the main view.</summary>
    public Canvas Layer { get; } = new() { ClipToBounds = true };
}

/// <summary>Wren's other windows in the browser: panels over the page, modal ones over a veil.</summary>
public sealed class OverlayWindows : IWindows
{
    private BrowserShell? shell;
    private int topmost;

    /// <summary>The page the panels open in; set once it is built.</summary>
    public void Attach(BrowserShell page) => shell = page;

    public Task ShowDialogAsync(HostedView content) => Open(content, modal: true);

    public void Show(HostedView content) => Open(content, modal: false);

    private Task Open(HostedView content, bool modal)
    {
        var layer = shell?.Layer ?? throw new InvalidOperationException("The page is not built yet");
        var closed = new TaskCompletionSource();
        Rectangle? veil = null;
        if (modal)
        {
            veil = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(0x40, 0x14, 0x28, 0x46)) };
            veil.Width = layer.Bounds.Width;
            veil.Height = layer.Bounds.Height;
            var cover = veil;
            layer.SizeChanged += (_, e) =>
            {
                cover.Width = e.NewSize.Width;
                cover.Height = e.NewSize.Height;
            };
            veil.ZIndex = ++topmost;
            layer.Children.Add(veil);
        }
        var frame = new PanelFrame(content, layer) { ZIndex = ++topmost };
        frame.PointerPressed += (_, _) => frame.ZIndex = ++topmost;
        content.ActivateRequested += () => frame.ZIndex = ++topmost;
        void Close()
        {
            content.CloseRequested -= Close;
            layer.Children.Remove(frame);
            if (veil != null) layer.Children.Remove(veil);
            content.OnHostClosed();
            SavedSettings.Save();
            closed.TrySetResult();
        }
        content.CloseRequested += Close;
        layer.Children.Add(frame);
        return closed.Task;
    }
}

/// <summary>
/// A window drawn inside the page, in Wren's Windows 7 look: a caption bar with the title and a
/// close button, dragged by its caption, resized from its corner when the content allows.
/// </summary>
public sealed class PanelFrame : Border
{
    private readonly Canvas layer;
    private Point? dragFrom;
    private Point? sizeFrom;
    private Size sizeAtStart;

    public PanelFrame(HostedView content, Canvas layer)
    {
        this.layer = layer;
        BorderThickness = new Thickness(1);
        this[!BorderBrushProperty] = Theme("Win7Border");
        CornerRadius = new CornerRadius(6);
        BoxShadow = BoxShadows.Parse("0 4 16 0 #60000000");
        this[!BackgroundProperty] = Theme("Win7Window");
        ClipToBounds = true;

        var caption = new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 1),
            Height = 28,
            Cursor = new Cursor(StandardCursorType.SizeAll),
        };
        // The theme's own colours, so the caption reads in Dark Mode too.
        caption[!BackgroundProperty] = Theme("Win7MenuBar");
        caption[!BorderBrushProperty] = Theme("Win7Border");
        var close = new Button
        {
            // A cross drawn, not a character: the page's font has no ✕.
            Content = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse("M0,0 L8,8 M8,0 L0,8"),

                StrokeThickness = 1.6,
            },
            Width = 30,
            Height = 20,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
            Cursor = new Cursor(StandardCursorType.Arrow),
        };
        close.Click += (_, _) => content.Close();
        var captionRow = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(close, Dock.Right);
        captionRow.Children.Add(close);
        var title = new TextBlock { Text = content.Title, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        title[!TextBlock.ForegroundProperty] = Theme("Win7Text");
        captionRow.Children.Add(title);
        if (close.Content is Avalonia.Controls.Shapes.Path cross) cross[!Avalonia.Controls.Shapes.Shape.StrokeProperty] = Theme("Win7Text");
        caption.Child = captionRow;
        caption.PointerPressed += (_, e) =>
        {
            if (e.Source is Visual v && v.FindAncestorOfType<Button>(true) != null) return;
            dragFrom = e.GetPosition(layer) - new Point(Canvas.GetLeft(this), Canvas.GetTop(this));
            e.Pointer.Capture(caption);
        };
        caption.PointerMoved += (_, e) =>
        {
            if (dragFrom is not { } from) return;
            var at = e.GetPosition(layer) - from;
            Canvas.SetLeft(this, Math.Clamp(at.X, 40 - Bounds.Width, layer.Bounds.Width - 40));
            Canvas.SetTop(this, Math.Clamp(at.Y, 0, layer.Bounds.Height - 28));
        };
        caption.PointerReleased += (_, e) =>
        {
            dragFrom = null;
            e.Pointer.Capture(null);
        };

        var body = new DockPanel();
        DockPanel.SetDock(caption, Dock.Top);
        if (!content.Borderless) body.Children.Add(caption);
        if (content.Resizable)
        {
            var grip = new Border
            {
                Width = 14,
                Height = 14,
                Background = Brushes.Transparent,
                HorizontalAlignment = HorizontalAlignment.Right,
                Cursor = new Cursor(StandardCursorType.BottomRightCorner),
                Child = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M10,2 L10,10 L2,10 Z"), Fill = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Right },
            };
            grip.PointerPressed += (_, e) =>
            {
                sizeFrom = e.GetPosition(layer);
                sizeAtStart = Bounds.Size;
                e.Pointer.Capture(grip);
                e.Handled = true;
            };
            grip.PointerMoved += (_, e) =>
            {
                if (sizeFrom is not { } from) return;
                var d = e.GetPosition(layer) - from;
                Width = Math.Max(content.MinimumSize.Width, sizeAtStart.Width + d.X);
                Height = Math.Max(content.MinimumSize.Height + 28, sizeAtStart.Height + d.Y);
            };
            grip.PointerReleased += (_, e) =>
            {
                sizeFrom = null;
                e.Pointer.Capture(null);
            };
            DockPanel.SetDock(grip, Dock.Bottom);
            body.Children.Add(grip);
        }
        body.Children.Add(content);
        Child = body;

        // Keys go to the panel once it shows: its first box to type in, else its default button.
        AttachedToVisualTree += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            var first = content.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.IsEffectivelyVisible && !t.IsReadOnly)
                ?? (Control?)content.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsDefault)
                ?? content.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Focusable && c.IsEffectivelyEnabled);
            if (first is TextBox box) box.SelectAll();
            first?.Focus();
        }, Avalonia.Threading.DispatcherPriority.Loaded);

        if (content.Borderless)
        {
            BorderThickness = new Thickness(0);
            CornerRadius = new CornerRadius(0);
        }

        // The size it opens at, at most the page; centred, as a dialog opens over its owner.
        double chrome = content.Borderless ? 0 : 2;
        double width = Math.Min(content.OpenSize.Width + chrome, Math.Max(200, layer.Bounds.Width - 20));
        Width = width;
        if (!double.IsNaN(content.OpenSize.Height))
            Height = Math.Min(content.OpenSize.Height + chrome + (content.Borderless ? 0 : 28), Math.Max(150, layer.Bounds.Height - 20));
        Canvas.SetLeft(this, Math.Max(10, (layer.Bounds.Width - width) / 2));
        Canvas.SetTop(this, Math.Max(10, (layer.Bounds.Height - (double.IsNaN(Height) ? 200 : Height)) / 2.5));
    }

    private static Avalonia.Data.IBinding Theme(string key) => new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(key);
}
