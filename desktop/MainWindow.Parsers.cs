using System.Text.Json;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace SkyVEx.Desktop;

public partial class MainWindow
{
    private static readonly string ParserSettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkyVEx", "parser-modules.json");
    private ParserSettings _parserSettings = new();

    private sealed record ParserSettings(string? TerrainScript = null, string? ModelScript = null,
        string? TerrainSelected = null, string? ModelSelected = null);

    private void ReadParserSettings()
    {
        try
        {
            if (File.Exists(ParserSettingsPath))
                _parserSettings = JsonSerializer.Deserialize<ParserSettings>(File.ReadAllText(ParserSettingsPath)) ?? new();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Report("读取解析模块设置失败 · " + error.Message);
        }
    }

    private void SaveParserSelection()
    {
        _parserSettings = _parserSettings with
        {
            TerrainSelected = (TerrainBackend.SelectedItem as BackendOption)?.Name,
            ModelSelected = (ModelBackend.SelectedItem as BackendOption)?.Name
        };
        string temporary = ParserSettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ParserSettingsPath)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(_parserSettings));
            File.Move(temporary, ParserSettingsPath, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Report("保存解析模块设置失败 · " + error.Message);
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static BackendOption[] WithImportedParser(BackendOption[] modules, string kind, string? script) =>
        script == null ? modules : [.. modules, new BackendOption(
            $"external-{kind}", script, File.Exists(script), Path.GetFileName(script))];

    private async void ImportTerrainParser(object? sender, RoutedEventArgs e) => await PickParserAsync("terrain");
    private async void ImportModelParser(object? sender, RoutedEventArgs e) => await PickParserAsync("model");

    private async Task PickParserAsync(string kind)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = kind == "terrain" ? "导入地形解析组件入口" : "导入模型解析组件入口",
                FileTypeFilter = [new FilePickerFileType("Python 解析组件") { Patterns = ["*.py"] }]
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
            _job = RunJobAsync(async cancellation =>
            {
                var request = Request("probeParser");
                request["kind"] = kind;
                request["path"] = path;
                var option = await CallAsync<BackendOption>(request, cancellation);
                cancellation.ThrowIfCancellationRequested();
                var previous = _parserSettings;
                _parserSettings = kind == "terrain"
                    ? previous with { TerrainScript = path, TerrainSelected = option.Name }
                    : previous with { ModelScript = path, ModelSelected = option.Name };
                try { await LoadModulesAsync(cancellation); }
                catch
                {
                    _parserSettings = previous;
                    throw;
                }
                SaveParserSelection();
                Status.Text = $"已启用解析组件 · {Path.GetFileName(path)}";
                Report(Status.Text);
            });
        }
        catch (Exception error) { Status.Text = error.Message; Report(error.Message); }
    }
}
