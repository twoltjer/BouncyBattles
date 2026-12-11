using Avalonia;

namespace BouncyBastions.Desktop;

internal static class Program
{
    /// <summary>
    /// Command-line options (for development):
    ///   --demo                 start straight into a match where an AI plays your seat
    ///   --screenshot DIR       with --demo, save screenshots of the world and base maps to DIR, then exit
    ///   --seed N               match seed
    /// </summary>
    public static LaunchOptions Options { get; private set; } = new();

    [STAThread]
    public static void Main(string[] args)
    {
        Options = LaunchOptions.Parse(args);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
        // Avalonia's Windows default (ANGLE on Direct3D) ran at 4 fps on a desktop with both
        // an NVIDIA and an AMD GPU, while OpenGL (WGL) and Vulkan ran at 60. Prefer WGL.
        // BB_RENDER=software|wgl|vulkan|angleegl overrides the first choice.
        Win32RenderingMode[] modes = [Win32RenderingMode.Wgl, Win32RenderingMode.AngleEgl, Win32RenderingMode.Software];
        if (Enum.TryParse<Win32RenderingMode>(Environment.GetEnvironmentVariable("BB_RENDER"), true, out var chosen))
            modes = [chosen, Win32RenderingMode.Software];
        return builder.With(new Win32PlatformOptions { RenderingMode = modes });
    }
}

public sealed class LaunchOptions
{
    public bool Demo { get; private init; }
    public string? ScreenshotDir { get; private init; }
    public ulong? Seed { get; private init; }

    public static LaunchOptions Parse(string[] args)
    {
        string? Value(string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        return new LaunchOptions
        {
            Demo = args.Contains("--demo"),
            ScreenshotDir = Value("--screenshot"),
            Seed = ulong.TryParse(Value("--seed"), out var s) ? s : null,
        };
    }
}
