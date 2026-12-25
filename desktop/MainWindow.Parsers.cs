using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace SkyVEx.Desktop;

public partial class MainWindow
{
    private static readonly string ParserSettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkyVEx", "parser-modules.json");
    private static readonly string ParserModuleDirectory = Path.Combine(AppContext.BaseDirectory, "tool", "scripts");
    private ParserSettings _parserSettings = new();
    private BackendCatalog _pythonModules = new([], []);
    private string? _pythonExecutable;
    private bool UsePython => _parserSettings.UsePython == true;

    private sealed record ParserSettings(string? TerrainScript = null, string? ModelScript = null,
        string? TerrainSelected = null, string? ModelSelected = null, bool? UsePython = null,
        string? NativeTerrainSelected = null);
    private sealed record ParserTestResult(int? VertexCount, int? FaceCount);

    internal static string? FindPythonOnPath(string? path)
    {
        string[] names = OperatingSystem.IsWindows() ? ["python.exe", "python3.exe", "py.exe"] : ["python3", "python"];
        var folders = (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string aliases = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps");
        foreach (string name in names)
            foreach (string folder in folders)
            {
                string directory = folder.Trim('"');
                if (!Path.IsPathFullyQualified(directory)) continue;
                string fullPath = Path.Combine(directory, name);
                if (!File.Exists(fullPath)) continue;
                if (OperatingSystem.IsWindows()
                    && Path.TrimEndingDirectorySeparator(directory).Equals(aliases, StringComparison.OrdinalIgnoreCase)
                    && new FileInfo(fullPath).Length == 0)
                    continue;
                return fullPath;
            }
        return null;
    }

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
        if (_parserSettings.UsePython == null)
        {
            string? terrain = _parserSettings.TerrainSelected;
            string? model = _parserSettings.ModelSelected;
            bool nativeTerrain = terrain is TerrainParser.BakedBackend or TerrainParser.GeometryBackend;
            _parserSettings = _parserSettings with
            {
                UsePython = (terrain != null && !nativeTerrain) || (model != null && model != MeshParser.BackendName),
                NativeTerrainSelected = nativeTerrain ? terrain : null,
                TerrainSelected = nativeTerrain ? null : terrain,
                ModelSelected = model == MeshParser.BackendName ? null : model
            };
        }
        _refreshing = true;
        ParserMode.SelectedIndex = UsePython ? 1 : 0;
        _refreshing = false;
    }

    private void SaveParserSelection()
    {
        var terrain = (TerrainBackend.SelectedItem as BackendOption)?.Name;
        var model = (ModelBackend.SelectedItem as BackendOption)?.Name;
        _parserSettings = UsePython
            ? _parserSettings with
            {
                TerrainSelected = terrain ?? _parserSettings.TerrainSelected,
                ModelSelected = model ?? _parserSettings.ModelSelected
            }
            : _parserSettings with { NativeTerrainSelected = terrain ?? _parserSettings.NativeTerrainSelected };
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

    private void ChangeParserMode(object? sender, SelectionChangedEventArgs e)
    {
        if (_refreshing || _busy || ParserMode.SelectedIndex < 0) return;
        _parserSettings = _parserSettings with { UsePython = ParserMode.SelectedIndex == 1 };
        ApplyBackendMode();
        SaveParserSelection();
        ClearAudio();
        _previewJob = ShowAssetAsync();
    }

    private void ApplyBackendMode()
    {
        BackendOption[] terrain = UsePython
            ? WithImportedParser(_pythonModules.Terrain, "terrain", _parserSettings.TerrainScript)
            : [new(TerrainParser.BakedBackend, "内置 C# 烘焙地形解析器", TerrainParser.IsAvailable, "烘焙地形（C#）"),
               new(TerrainParser.GeometryBackend, "内置 C# GEO0 网格解析器", TerrainParser.IsAvailable, "GEO0 几何（C#）")];
        BackendOption[] model = UsePython
            ? WithImportedParser(_pythonModules.Model, "model", _parserSettings.ModelScript)
            : [new(MeshParser.BackendName, "内置 C# 模型解析器", true, "独立模型（C#）")];
        _refreshing = true;
        TerrainBackend.ItemsSource = terrain;
        ModelBackend.ItemsSource = model;
        string? preferredTerrain = UsePython ? _parserSettings.TerrainSelected : _parserSettings.NativeTerrainSelected;
        TerrainBackend.SelectedItem = terrain.FirstOrDefault(option => option.Name == preferredTerrain && option.Available)
            ?? terrain.FirstOrDefault(option => option.Available);
        ModelBackend.SelectedItem = model.FirstOrDefault(option => option.Name == _parserSettings.ModelSelected && option.Available)
            ?? model.FirstOrDefault(option => option.Available);
        PythonModuleControls.IsVisible = ImportTerrain.IsVisible = ImportModel.IsVisible = UsePython;
        NativeParserHint.IsVisible = !UsePython;
        _refreshing = false;
        ModuleStatus.Text = string.Join(Environment.NewLine, terrain.Concat(model)
            .Select(option => $"{option} · {option.Description}"));
    }

    private static BackendOption[] WithImportedParser(BackendOption[] modules, string kind, string? script) =>
        script == null ? modules : [.. modules, new BackendOption(
            $"external-{kind}", script, File.Exists(script), Path.GetFileName(script))];

    private async void OpenParserDirectory(object? sender, RoutedEventArgs e)
    {
        try
        {
            var directory = Directory.CreateDirectory(ParserModuleDirectory);
            if (!await Launcher.LaunchDirectoryInfoAsync(directory))
                throw new IOException($"无法打开解析模块目录 · {directory.FullName}");
        }
        catch (Exception error) { Report(error.Message); }
    }

    private void TestTerrainParser(object? sender, RoutedEventArgs e) => StartParserTest("terrain", TerrainBackend);
    private void TestModelParser(object? sender, RoutedEventArgs e) => StartParserTest("model", ModelBackend);

    private void StartParserTest(string kind, ComboBox picker) => _job = RunJobAsync(async cancellation =>
    {
        bool terrain = kind == "terrain";
        string label = terrain ? "地形" : "模型";
        if (picker.SelectedItem is not BackendOption { Available: true } parser)
            throw new InvalidOperationException($"请先选择可用的{label}解析模块");
        string extension = terrain ? ".meshes" : ".mesh";
        bool Matches(ResourceAsset asset) => Path.GetExtension(asset.Path).Equals(extension, StringComparison.OrdinalIgnoreCase)
            && File.Exists(asset.Path);
        var sample = Assets.SelectedItems?.OfType<ResourceAsset>().FirstOrDefault(Matches)
            ?? _catalog.Items.FirstOrDefault(Matches);
        string title = $"{label} · {parser}";
        Report(sample == null ? $"测试模块 · {title} · 检查入口与依赖"
            : $"测试模块 · {title} · 样本 {sample.Name} ({sample.File})");

        ParserTestResult result = new(null, null);
        if (UsePython)
        {
            var request = Request("testParser", sample);
            request["kind"] = kind;
            result = await CallAsync<ParserTestResult>(request, cancellation);
        }
        else if (sample != null)
        {
            if (terrain)
            {
                var geometry = await Task.Run(() => TerrainParser.Read(sample.Path,
                    parser.Name == TerrainParser.GeometryBackend, cancellation), cancellation);
                result = new(geometry.Vertices.Count, geometry.Faces.Count);
            }
            else
            {
                var geometry = await Task.Run(() => NativeMeshOperations.ReadPreview(sample.Path), cancellation);
                result = new(geometry.VertexCount, geometry.FaceCount);
            }
        }

        cancellation.ThrowIfCancellationRequested();
        if (result is { VertexCount: > 0, FaceCount: > 0 })
            Report($"样本解析通过 · {title} · {result.VertexCount:N0} 顶点，{result.FaceCount:N0} 面");
        else if (sample == null)
            Report($"模块加载检查通过 · {title} · 尚无对应样本，请先扫描游戏目录再测试实际解析");
        else
            throw new InvalidDataException($"模块未从样本 {sample.File} 解析出网格");
    });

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
