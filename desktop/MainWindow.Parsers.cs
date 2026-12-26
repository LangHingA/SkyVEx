using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace SkyVEx.Desktop;

public partial class MainWindow
{
    private static readonly string ParserSettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkyVEx", "parser-modules.json");
    private string ParserModuleDirectory => _parserSettings.ModuleDirectory ?? Path.Combine(AppContext.BaseDirectory, "tool", "scripts");
    private ParserSettings _parserSettings = new();
    private BackendCatalog _pythonModules = new([], []);
    private string? _pythonExecutable;
    private bool UsePython => _parserSettings.UsePython == true;

    private sealed record ParserSettings(string? TerrainScript = null, string? ModelScript = null,
        string? TerrainSelected = null, string? ModelSelected = null, bool? UsePython = null,
        string? NativeTerrainSelected = null, string? ModuleDirectory = null,
        string? GameSource = null, string? ExportDirectory = null, bool SettingsHintShown = false, string? Language = null);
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

    private bool ReadParserSettings()
    {
        bool loaded = true;
        try
        {
            if (File.Exists(ParserSettingsPath))
                _parserSettings = JsonSerializer.Deserialize<ParserSettings>(File.ReadAllText(ParserSettingsPath)) ?? new();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            loaded = false;
            Report(UiLanguage.Pick("读取设置失败 · ", "Could not read settings · ") + error.Message);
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
        GamePath.Text = _parserSettings.GameSource ?? "";
        ExportPath.Text = _parserSettings.ExportDirectory ?? "";
        ParserDirectoryPath.Text = ParserModuleDirectory;
        ParserMode.SelectedIndex = UsePython ? 1 : 0;
        _refreshing = false;
        return loaded;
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
        SaveSettings();
    }

    private void SaveSettings()
    {
        var settings = _parserSettings with
        {
            GameSource = GamePath.Text?.Trim() ?? "",
            ExportDirectory = ExportPath.Text?.Trim() ?? ""
        };
        string temporary = ParserSettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ParserSettingsPath)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings));
            File.Move(temporary, ParserSettingsPath, overwrite: true);
            _parserSettings = settings;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Report(UiLanguage.Pick("保存设置失败 · ", "Could not save settings · ") + error.Message);
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private void ChangeParserMode(object? sender, SelectionChangedEventArgs e)
    {
        if (_refreshing || _busy || ParserMode.SelectedIndex < 0) return;
        _parserSettings = _parserSettings with { UsePython = ParserMode.SelectedIndex == 1 };
        ClearAudio();
        if (UsePython)
        {
            SaveSettings();
            _job = RunJobAsync(LoadModulesAsync);
            return;
        }
        ApplyBackendMode();
        SaveParserSelection();
        _previewJob = ShowAssetAsync();
    }

    private void ApplyBackendMode()
    {
        BackendOption[] terrain = UsePython
            ? WithImportedParser(_pythonModules.Terrain, "terrain", _parserSettings.TerrainScript)
            : [new(TerrainParser.BakedBackend, UiLanguage.Pick("内置 C# 烘焙地形解析器", "Built-in C# baked terrain parser"), TerrainParser.IsAvailable, UiLanguage.Pick("烘焙地形（C#）", "Baked terrain (C#)")),
               new(TerrainParser.GeometryBackend, UiLanguage.Pick("内置 C# GEO0 网格解析器", "Built-in C# GEO0 parser"), TerrainParser.IsAvailable, UiLanguage.Pick("GEO0 几何（C#）", "GEO0 mesh (C#)"))];
        BackendOption[] model = UsePython
            ? WithImportedParser(_pythonModules.Model, "model", _parserSettings.ModelScript)
            : [new(MeshParser.BackendName, UiLanguage.Pick("内置 C# 模型解析器", "Built-in C# model parser"), true, UiLanguage.Pick("独立模型（C#）", "Model (C#)"))];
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
            .Select(option => $"{option} · {option.LocalDescription}"));
    }

    private static BackendOption[] WithImportedParser(BackendOption[] modules, string kind, string? script) =>
        script == null ? modules : [.. modules, new BackendOption(
            $"external-{kind}", script, File.Exists(script), Path.GetFileName(script))];

    private async void BrowseParserDirectory(object? sender, RoutedEventArgs e)
    {
        try
        {
            using var current = await StorageProvider.TryGetFolderFromPathAsync(ParserModuleDirectory);
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = UiLanguage.Pick("选择可信的 Python 解析模块目录", "Choose a trusted Python parser folder"),
                SuggestedStartLocation = current
            });
            using var folder = folders.FirstOrDefault();
            if (folder?.TryGetLocalPath() is not { } path) return;
            _job = RunJobAsync(async cancellation =>
            {
                var previous = _parserSettings;
                var modules = _pythonModules;
                _parserSettings = previous with { ModuleDirectory = path };
                try { await LoadModulesAsync(cancellation); }
                catch
                {
                    _parserSettings = previous;
                    _pythonModules = modules;
                    ApplyBackendMode();
                    throw;
                }
                ParserDirectoryPath.Text = path;
                SaveParserSelection();
                Report(UiLanguage.Pick($"已切换解析模块目录 · {path}", $"Changed parser folder · {path}"));
            });
        }
        catch (Exception error) { Report(error.Message); }
    }

    private async void OpenParserDirectory(object? sender, RoutedEventArgs e)
    {
        try
        {
            var directory = Directory.CreateDirectory(ParserModuleDirectory);
            if (!await Launcher.LaunchDirectoryInfoAsync(directory))
                throw new IOException(UiLanguage.Pick($"无法打开解析模块目录 · {directory.FullName}", $"Cannot open parser folder · {directory.FullName}"));
        }
        catch (Exception error) { Report(error.Message); }
    }

    private void TestTerrainParser(object? sender, RoutedEventArgs e) => StartParserTest("terrain", TerrainBackend);
    private void TestModelParser(object? sender, RoutedEventArgs e) => StartParserTest("model", ModelBackend);

    private void StartParserTest(string kind, ComboBox picker) => _job = RunJobAsync(async cancellation =>
    {
        bool terrain = kind == "terrain";
        string label = terrain ? UiLanguage.Pick("地形", "terrain") : UiLanguage.Pick("模型", "model");
        if (picker.SelectedItem is not BackendOption { Available: true } parser)
            throw new InvalidOperationException(UiLanguage.Pick($"请先选择可用的{label}解析模块", $"Choose an available {label} parser first"));
        string extension = terrain ? ".meshes" : ".mesh";
        bool Matches(ResourceAsset asset) => Path.GetExtension(asset.Path).Equals(extension, StringComparison.OrdinalIgnoreCase)
            && File.Exists(asset.Path);
        var sample = Assets.SelectedItems?.OfType<ResourceAsset>().FirstOrDefault(Matches)
            ?? _catalog.Items.FirstOrDefault(Matches);
        string title = $"{label} · {parser}";
        Report(sample == null ? UiLanguage.Pick($"测试模块 · {title} · 检查入口与依赖", $"Testing · {title} · checking entry point and dependencies")
            : UiLanguage.Pick($"测试模块 · {title} · 样本 {sample.Name} ({sample.File})", $"Testing · {title} · sample {sample.Name} ({sample.File})"));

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
            Report(UiLanguage.Pick($"样本解析通过 · {title} · {result.VertexCount:N0} 顶点，{result.FaceCount:N0} 面", $"Sample parsed · {title} · {result.VertexCount:N0} vertices, {result.FaceCount:N0} faces"));
        else if (sample == null)
            Report(UiLanguage.Pick($"模块加载检查通过 · {title} · 尚无对应样本，请先扫描游戏目录再测试实际解析", $"Parser loaded · {title} · scan a game folder to test with a sample"));
        else
            throw new InvalidDataException(UiLanguage.Pick($"模块未从样本 {sample.File} 解析出网格", $"No mesh parsed from {sample.File}"));
    });

    private async void ImportTerrainParser(object? sender, RoutedEventArgs e) => await PickParserAsync("terrain");
    private async void ImportModelParser(object? sender, RoutedEventArgs e) => await PickParserAsync("model");

    private async Task PickParserAsync(string kind)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = kind == "terrain" ? UiLanguage.Pick("导入地形解析组件入口", "Import terrain parser") : UiLanguage.Pick("导入模型解析组件入口", "Import model parser"),
                FileTypeFilter = [new FilePickerFileType(UiLanguage.Pick("Python 解析组件", "Python parser")) { Patterns = ["*.py"] }]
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
                Status.Text = UiLanguage.Pick($"已启用解析组件 · {Path.GetFileName(path)}", $"Enabled parser · {Path.GetFileName(path)}");
                Report(Status.Text);
            });
        }
        catch (Exception error) { Status.Text = error.Message; Report(error.Message); }
    }
}
