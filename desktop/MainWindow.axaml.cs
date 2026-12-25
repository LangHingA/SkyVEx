using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace SkyVEx.Desktop;

public partial class MainWindow : Window
{
    private static readonly string[] CategoryNames = ["地形", "模型", "贴图", "音频"];
    private static readonly string[] Formats = ["OBJ", "OBJ", "PNG", "WAV"];
    private readonly EngineClient _engine = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "SkyVEx", Guid.NewGuid().ToString("N"));
    private ResourceCatalog _catalog = new([], [], []);
    private ResourceGroup[][] _groups = [[], [], [], []];
    private string? _archiveWork;
    private MarkerClass[]? _markerClasses;
    private CancellationTokenSource? _jobCancellation, _previewCancellation;
    private Task _job = Task.CompletedTask, _previewJob = Task.CompletedTask;
    private Bitmap? _image;
    private bool _busy, _refreshing;

    public MainWindow()
    {
        InitializeComponent();
        InitializeAudio();
        double scale = ReferenceArtwork.DirectoryTextScale;
        GameDirectory.LayoutTransform = new ScaleTransform(scale, scale);
        ExportDirectory.LayoutTransform = new ScaleTransform(scale, scale);
        LibraryScale.LayoutTransform = new ScaleTransform(scale, scale);
        Categories.ItemsSource = CategoryNames;
        Categories.SelectionChanged += (_, _) => RefreshGroups();
        GroupPicker.SelectionChanged += (_, _) =>
        {
            if (!_refreshing) RefreshAssets();
        };
        Search.TextChanged += (_, _) => RefreshAssets();
        Assets.SelectionChanged += (_, _) => _previewJob = ShowAssetAsync();
        TerrainBackend.SelectionChanged += (_, _) => BackendChanged();
        ModelBackend.SelectionChanged += (_, _) => BackendChanged();
        Categories.SelectedIndex = 0;
        Opened += (_, _) =>
        {
            ReadParserSettings();
            _job = RunJobAsync(LoadModulesAsync);
        };
        Closed += (_, _) =>
        {
            _lifetime.Cancel();
            ClearAudio();
            _jobCancellation?.Cancel();
            _previewCancellation?.Cancel();
            _ = Task.WhenAll(_job, _previewJob).ContinueWith(_ => DeleteWork(_tempRoot));
            _image?.Dispose();
        };
    }

    private void ResizeLibrary(object? sender, SizeChangedEventArgs e) =>
        LibraryContent.Height = e.NewSize.Height / ReferenceArtwork.DirectoryTextScale;

    private void ChooseCategory(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string category }) Categories.SelectedIndex = int.Parse(category);
    }

    private void RefreshAssets()
    {
        int category = Math.Max(Categories.SelectedIndex, 0);
        LibraryArtwork.SelectedCategory = category;
        LibraryArtwork.InvalidateVisual();
        SearchHint.IsVisible = string.IsNullOrEmpty(Search.Text);
        string query = Search.Text?.Trim() ?? "";
        var previous = Assets.SelectedItem as ResourceAsset;
        var group = GroupPicker.SelectedItem as ResourceGroup;
        var matches = ResourceGroups.Filter(group, query);
        _refreshing = true;
        Assets.ItemsSource = matches;
        Assets.SelectedItem = matches.Contains(previous) ? previous : matches.FirstOrDefault();
        _refreshing = false;
        AssetCount.Text = $"{matches.Length} 项";
        ExportGroupButton.IsEnabled = !_busy && group is { IsAll: false };
        _previewJob = ShowAssetAsync();
    }

    private void RefreshGroups()
    {
        var groups = _groups[Math.Max(Categories.SelectedIndex, 0)];
        _refreshing = true;
        GroupPicker.ItemsSource = groups;
        GroupPicker.SelectedIndex = groups.Length == 0 ? -1 : 0;
        GroupBar.IsVisible = groups.Length > 0;
        _refreshing = false;
        RefreshAssets();
    }

    private void BackendChanged()
    {
        if (_refreshing || _busy) return;
        SaveParserSelection();
        _previewJob = ShowAssetAsync();
    }

    private Dictionary<string, object?> Request(string command, ResourceAsset? asset = null, string? work = null) => new()
    {
        ["command"] = command, ["asset"] = asset, ["work"] = work,
        ["terrainBackend"] = (TerrainBackend.SelectedItem as BackendOption)?.Name,
        ["modelBackend"] = (ModelBackend.SelectedItem as BackendOption)?.Name,
        ["terrainScript"] = _parserSettings.TerrainScript,
        ["modelScript"] = _parserSettings.ModelScript,
        ["meshDirs"] = _catalog.MeshDirs, ["imageDirs"] = _catalog.ImageDirs,
        ["materials"] = IncludeMaterial.IsChecked == true,
        ["textures"] = IncludeTexture.IsChecked == true && IncludeMaterial.IsChecked == true,
        ["markers"] = IncludeMarkers.IsChecked == true,
        ["markerClasses"] = _markerClasses?.Where(marker => marker.Enabled).Select(marker => marker.Name).ToArray()
    };

    private async Task<T> CallAsync<T>(Dictionary<string, object?> request, CancellationToken cancellation)
    {
        string python = PythonPath.Text?.Trim() ?? "";
        if (python.Length == 0) throw new InvalidOperationException("请在设置中填写 Python 可执行文件路径");
        return await _engine.RunAsync<T>(python, request,
            line => Dispatcher.UIThread.Post(() => Report(line)), cancellation);
    }

    private async Task LoadModulesAsync(CancellationToken cancellation)
    {
        var modules = await CallAsync<BackendCatalog>(Request("modules"), cancellation);
        BackendOption[] terrain = WithImportedParser(modules.Terrain, "terrain", _parserSettings.TerrainScript);
        BackendOption[] model = WithImportedParser(
            [new(MeshParser.BackendName, "内置 C# 模型解析器", true, "模型解析器（C#）"), .. modules.Model],
            "model", _parserSettings.ModelScript);
        _refreshing = true;
        TerrainBackend.ItemsSource = terrain;
        ModelBackend.ItemsSource = model;
        TerrainBackend.SelectedItem = terrain.FirstOrDefault(option => option.Name == _parserSettings.TerrainSelected && option.Available)
            ?? terrain.FirstOrDefault(option => option.Available);
        ModelBackend.SelectedItem = model.FirstOrDefault(option => option.Name == _parserSettings.ModelSelected && option.Available)
            ?? model.FirstOrDefault(option => option.Available);
        _refreshing = false;
        ModuleStatus.Text = string.Join(Environment.NewLine, terrain.Concat(model)
            .Select(option => $"{option} · {option.Description}"));
        Status.Text = "解析模块已就绪，请选择游戏或资源目录并扫描。";
    }

    private async Task ShowAssetAsync()
    {
        if (_refreshing) return;
        _previewCancellation?.Cancel();
        var asset = Assets.SelectedItem as ResourceAsset;
        int category = Math.Max(Categories.SelectedIndex, 0);
        Preview.Clear();
        Preview.IsVisible = false;
        ImagePreview.IsVisible = false;
        _image?.Dispose();
        _image = null;
        ImagePreview.Source = null;
        if (asset != _audioAsset) ClearAudio();
        AudioPanel.IsVisible = asset?.Category == 3;
        PlayAudio.IsEnabled = !_busy;
        PreviewTools.IsVisible = PreviewHint.IsVisible = asset != null && category < 2;
        ModelOptions.IsVisible = category < 2;
        IncludeTexture.IsEnabled = category == 0;
        IncludeMarkers.IsVisible = category == 0;
        MarkerOptions.IsVisible = category == 0;
        CategoryTitle.Text = CategoryNames[category];
        AssetTitle.Text = asset?.Name ?? "请选择资源";
        AssetFile.Text = asset?.Path ?? "尚未选择资源";
        ExportFormat.Text = "导出格式  " + Formats[category];
        PreviewLabel.Text = asset == null ? "扫描目录后选择资源" : category switch { 2 => "正在解码纹理…", 3 => "音频试听", _ => "正在解析模型…" };
        if (asset == null || category == 3 || _busy) return;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _previewCancellation = cancellation;
        string work = Path.Combine(_tempRoot, Guid.NewGuid().ToString("N"));
        try
        {
            if (asset.Category == 1 && (ModelBackend.SelectedItem as BackendOption)?.Name == MeshParser.BackendName)
            {
                var native = await Task.Run(() => NativeMeshOperations.ReadPreview(asset.Path), cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                ShowMesh(native);
                return;
            }
            var result = await CallAsync<PreviewResult>(Request("preview", asset, work), cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (result.Kind == "geometry")
            {
                string json = await File.ReadAllTextAsync(result.Path, cancellation.Token);
                var mesh = JsonSerializer.Deserialize<MeshGeometry>(json, EngineClient.JsonOptions)
                    ?? throw new InvalidDataException("未返回模型数据");
                ShowMesh(mesh);
            }
            else
            {
                using var stream = File.OpenRead(result.Path);
                _image = new Bitmap(stream);
                ImagePreview.Source = _image;
                ImagePreview.IsVisible = true;
                PreviewLabel.Text = $"{_image.PixelSize.Width} × {_image.PixelSize.Height}";
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            if (!cancellation.IsCancellationRequested)
            {
                PreviewLabel.Text = "预览失败，详见设置中的指令控制台";
                Report("预览失败 · " + error.Message);
            }
        }
        finally
        {
            DeleteWork(work);
            if (ReferenceEquals(_previewCancellation, cancellation)) _previewCancellation = null;
        }
    }

    private void ShowMesh(MeshGeometry mesh)
    {
        Preview.LoadMesh(mesh);
        Preview.IsVisible = true;
        PreviewLabel.Text = $"{mesh.VertexCount:N0} 顶点 · {mesh.FaceCount:N0} 面";
        if (mesh.FaceCount > mesh.Faces.Length) PreviewLabel.Text += $" · 预览 {mesh.Faces.Length:N0} 面";
    }

    private async void BrowseGame(object? sender, RoutedEventArgs e) => await PickFolder(GamePath, "选择游戏或资源目录");
    private async void BrowseExport(object? sender, RoutedEventArgs e) => await PickFolder(ExportPath, "选择导出目录");
    private async Task PickFolder(TextBox target, string title)
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title });
            if (folders.FirstOrDefault()?.TryGetLocalPath() is { } path) target.Text = path;
        }
        catch (Exception error) { Status.Text = error.Message; Report(error.Message); }
    }

    private async void BrowseArchive(object? sender, RoutedEventArgs e)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "打开光遇 APK 或资源 ZIP",
                FileTypeFilter = [new FilePickerFileType("APK / ZIP") { Patterns = ["*.apk", "*.zip"] }]
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is { } path)
                _job = RunJobAsync(cancellation => ScanSourceAsync(path, cancellation));
        }
        catch (Exception error) { Status.Text = error.Message; Report(error.Message); }
    }

    private void Scan(object? sender, RoutedEventArgs e) => StartScan();

    private void StartScan() =>
        _job = RunJobAsync(cancellation => ScanSourceAsync(GamePath.Text?.Trim() ?? "", cancellation));

    private async Task ScanSourceAsync(string source, CancellationToken cancellation)
    {
        bool archive = File.Exists(source) && (Path.GetExtension(source).Equals(".apk", StringComparison.OrdinalIgnoreCase)
            || Path.GetExtension(source).Equals(".zip", StringComparison.OrdinalIgnoreCase));
        if (!archive && !Directory.Exists(source))
            throw new IOException("请选择有效的游戏目录或 APK / ZIP 文件");
        Status.Text = archive ? "正在解包并扫描资源…" : "正在扫描资源目录…";
        Report(Status.Text);
        string? work = archive ? Path.Combine(_tempRoot, "archive-" + Guid.NewGuid().ToString("N")) : null;
        try
        {
            var request = Request(archive ? "scanArchive" : "scan", work: work);
            request["path"] = source;
            var catalog = await CallAsync<ResourceCatalog>(request, cancellation);
            cancellation.ThrowIfCancellationRequested();
            string? previousArchive = _archiveWork;
            _archiveWork = work;
            GamePath.Text = source;
            _catalog = catalog;
            _groups = ResourceGroups.Build(catalog);
            _markerClasses = null;
            MarkerList.ItemsSource = null;
            MarkerPanel.IsVisible = MarkerPanel.IsExpanded = false;
            RefreshGroups();
            if (previousArchive != null) DeleteWork(previousArchive);
            Status.Text = catalog.Items.Length == 0 ? catalog.Diagnostic ?? "未找到原始资源文件。"
                : $"扫描完成，共 {catalog.Items.Length:N0} 项资源。可按 Ctrl / Shift 多选后导出。";
            Report(Status.Text);
        }
        finally
        {
            if (work != null && work != _archiveWork) DeleteWork(work);
        }
    }

    private void ScanMarkerClasses(object? sender, RoutedEventArgs e) => _job = RunJobAsync(async cancellation =>
    {
        var folders = _catalog.Items.Where(item => item.Category == 0)
            .Select(item => Path.GetDirectoryName(item.Path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (folders.Length == 0) throw new InvalidOperationException("请先扫描包含关卡的资源目录或压缩包");
        Status.Text = "正在扫描标记类名…";
        var request = Request("scanMarkerClasses");
        request["mapFolders"] = folders;
        var result = await CallAsync<MarkerScanResult>(request, cancellation);
        cancellation.ThrowIfCancellationRequested();
        var previous = _markerClasses?.ToDictionary(marker => marker.Name, marker => marker.Enabled);
        _markerClasses = result.Classes.Select(name => new MarkerClass(name)
        {
            Enabled = previous?.GetValueOrDefault(name, true) ?? true
        }).ToArray();
        MarkerList.ItemsSource = _markerClasses;
        MarkerPanel.Header = $"标记类名（{_markerClasses.Length}）";
        MarkerPanel.IsVisible = MarkerPanel.IsExpanded = _markerClasses.Length > 0;
        Status.Text = $"已扫描 {result.Scanned} 个关卡，找到 {_markerClasses.Length} 个标记类名。";
        if (result.Failed > 0) Status.Text += $" {result.Failed} 个关卡解析失败，详见指令控制台。";
        Report(Status.Text);
    });

    private void Export(object? sender, RoutedEventArgs e) => StartExport();

    private void StartExport() =>
        _job = RunJobAsync(cancellation => ExportResourcesAsync(
            Assets.SelectedItems?.OfType<ResourceAsset>().ToArray() ?? [], null, cancellation));

    private void ExportGroup(object? sender, RoutedEventArgs e)
    {
        if (GroupPicker.SelectedItem is ResourceGroup { IsAll: false } group)
            _job = RunJobAsync(cancellation => ExportResourcesAsync(group.Items, group.Name, cancellation));
    }

    private async Task ExportResourcesAsync(ResourceAsset[] selected, string? groupName, CancellationToken cancellation)
    {
        if (selected.Length == 0) throw new InvalidOperationException("请先选择要导出的资源");
        string output = ExportPath.Text?.Trim() ?? "";
        if (output.Length == 0) throw new IOException("请先选择导出目录");
        output = Path.GetFullPath(output);
        Directory.CreateDirectory(output);
        string groupOutput = groupName == null ? output : Path.Combine(output, ExportFolderName(groupName));
        var options = Request("export");
        if (groupName != null) Report($"开始导出分组 · {groupName} · {selected.Length:N0} 项");
        int success = 0;
        for (int index = 0; index < selected.Length; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var asset = selected[index];
            // Stage beside the destination so the completed directory can be renamed atomically.
            string staging = Path.Combine(output, ".skyvex-" + Guid.NewGuid().ToString("N"));
            try
            {
                Status.Text = $"正在导出 {index + 1}/{selected.Length} · {asset.Name}";
                Report(Status.Text);
                var request = new Dictionary<string, object?>(options) { ["asset"] = asset, ["work"] = staging };
                var result = asset.Category == 1 && options["modelBackend"] as string == MeshParser.BackendName
                    ? await Task.Run(() => NativeMeshOperations.Export(asset, staging, options["materials"] is true, cancellation), cancellation)
                    : await CallAsync<ExportResult>(request, cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (result.Files.Length == 0) throw new IOException("没有生成输出文件");
                Directory.CreateDirectory(groupOutput);
                string destination = Path.Combine(groupOutput, ExportFolderName(asset.Name));
                Directory.Move(staging, destination);
                Report($"导出完成 · {result.Files.Length} 个文件 → {destination}");
                success++;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) { Report($"导出失败 · {asset.Name} · {error.Message}"); }
            finally { DeleteWork(staging); }
        }
        Status.Text = $"导出结束，成功 {success}/{selected.Length}。详细结果见设置中的指令控制台。";
        Report(Status.Text);
    }

    private static string ExportFolderName(string name)
    {
        string safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        return $"{safe}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
    }

    private void RefreshModules(object? sender, RoutedEventArgs e) => _job = RunJobAsync(LoadModulesAsync);
    private void CancelJob(object? sender, RoutedEventArgs e) => _jobCancellation?.Cancel();

    private async Task RunJobAsync(Func<CancellationToken, Task> action)
    {
        if (_busy) return;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _jobCancellation = cancellation;
        _busy = true;
        SetBusy(true);
        _previewCancellation?.Cancel();
        try { await action(cancellation.Token); }
        catch (OperationCanceledException) { Status.Text = "操作已取消。"; Report(Status.Text); }
        catch (Exception error) { Status.Text = error.Message; Report("操作失败 · " + error.Message); }
        finally
        {
            _busy = false;
            _jobCancellation = null;
            SetBusy(false);
            if (!_lifetime.IsCancellationRequested) _previewJob = ShowAssetAsync();
        }
    }

    private void SetBusy(bool busy)
    {
        GameDirectory.IsEnabled = ExportDirectory.IsEnabled = !busy;
        TerrainBackend.IsEnabled = ModelBackend.IsEnabled = PythonPath.IsEnabled = ReloadModules.IsEnabled = !busy;
        ImportTerrain.IsEnabled = ImportModel.IsEnabled = !busy;
        CancelOperation.IsVisible = busy;
        PlayAudio.IsEnabled = !busy;
        MarkerOptions.IsEnabled = IncludeMarkers.IsEnabled = !busy;
        GroupPicker.IsEnabled = !busy;
        ExportGroupButton.IsEnabled = !busy && GroupPicker.SelectedItem is ResourceGroup { IsAll: false };
    }

    private sealed class MarkerClass(string name)
    {
        public string Name { get; } = name;
        public bool Enabled { get; set; } = true;
    }

    private static void DeleteWork(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void Report(string message)
    {
        Log.Text += $"{Environment.NewLine}[{DateTime.Now:HH:mm:ss}] {message}";
        if (Log.Text.Length > 150000) Log.Text = Log.Text[^100000..];
        Log.CaretIndex = Log.Text.Length;
    }

    private void TogglePage(object? sender, RoutedEventArgs e)
    {
        bool settings = !SettingsPage.IsVisible;
        SettingsPage.IsVisible = settings;
        GameDirectory.IsVisible = ExportDirectory.IsVisible = WorkspaceLayout.IsVisible = !settings;
        StarMark.RenderTransform = new RotateTransform(settings ? -45 : 0);
        AutomationProperties.SetName(PageSwitch, settings ? "返回主界面" : "打开设置");
        ToolTip.SetTip(PageSwitch, settings ? "返回主界面" : "设置");
    }

    private void ResetPreview(object? sender, RoutedEventArgs e) => Preview.Reset();
    private void ToggleWireframe(object? sender, RoutedEventArgs e) =>
        Preview.SetWireframe(sender is ToggleButton { IsChecked: true });
}
