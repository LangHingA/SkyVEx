using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SkyVEx.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args is ["--mesh-worker"])
        {
            NativeMeshOperations.Serve(Console.OpenStandardInput(), Console.OpenStandardOutput());
            return;
        }
        if (args is ["--read-level" or "--read-terrain" or "--read-geo", var path])
        {
            try
            {
                using var output = Console.OpenStandardOutput();
                object data = args[0] == "--read-level" ? LevelParser.Read(path)
                    : TerrainParser.Read(path, args[0] == "--read-geo");
                JsonSerializer.Serialize(output, data,
                    new JsonSerializerOptions(EngineClient.JsonOptions)
                    {
                        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
                    });
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error.Message);
                Environment.ExitCode = 1;
            }
            return;
        }
        if (args is ["--decode-texture", var input, var outputPath])
        {
            try { TextureDecoder.Decode(input, outputPath); }
            catch (Exception error)
            {
                Console.Error.WriteLine(error.Message);
                Environment.ExitCode = 1;
            }
            return;
        }
        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    }
}

public sealed class App : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }
}
