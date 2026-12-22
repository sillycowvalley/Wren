using System.Reflection;

namespace Wren;

/// <summary>The start-up screen (shown while the main window is being built) and Help → About.</summary>
public partial class SplashView : HostedView
{
    public SplashView()
    {
        InitializeComponent();
        Title = "Wren";
        OpenSize = new Avalonia.Size(480, 300);
        Resizable = false;
        Borderless = true;
        VersionText.Text = $"Version {Version}   ·   Starting…";
        PointerPressed += (_, _) =>
        {
            if (IsAbout) RequestClose();
        };
    }

    /// <summary>Shown from Help, About: says so, and closes on a click.</summary>
    public bool IsAbout
    {
        get => isAbout;
        init
        {
            isAbout = value;
            if (value) VersionText.Text = $"Version {Version}   ·   MIT licence   ·   Click to close";
        }
    }

    private readonly bool isAbout;

    /// <summary>The app's version, without any source revision suffix (set by the host; the Windows app's own).</summary>
    public static string Version { get; set; } = "";

    /// <summary>An assembly's version and the commit it was built from ("1.2.1, build 7d7ff61"), for the diagnostic log.</summary>
    public static string BuildOf(Assembly assembly)
    {
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        int plus = info.IndexOf('+');
        return plus >= 0 ? $"{info[..plus]}, build {info[(plus + 1)..][..Math.Min(7, info.Length - plus - 1)]}" : info;
    }

    /// <summary>An assembly's version without any source revision suffix.</summary>
    public static string VersionOf(Assembly assembly)
    {
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        int plus = info.IndexOf('+');
        return plus >= 0 ? info[..plus] : info;
    }
}
