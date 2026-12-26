using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace SkyVEx.Desktop;

public partial class MainWindow : Window
{
    private static string[] CategoryNames => [UiLanguage.Pick("地形", "Terrain"), UiLanguage.Pick("模型", "Models"), UiLanguage.Pick("贴图", "Textures"), UiLanguage.Pick("音频", "Audio")];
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
        _refreshing = true;
        InitializeComponent();
        UiLanguage.Apply(Resources, UiLanguage.Code);
        _refreshing = false;
        InitializeAudio();
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (FocusManager?.GetFocusedElement() is TextBox field &&
                e.Source is Avalonia.Visual target && target != field && !field.IsVisualAncestorOf(target))
                FocusManager.ClearFocus();
        }, RoutingStrategies.Tunnel);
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
        Search.GotFocus += (_, _) => SearchHint.IsVisible = false;
        Search.LostFocus += (_, _) => SearchHint.IsVisible = string.IsNullOrEmpty(Search.Text);
        Search.TextChanged += (_, _) =>
        {
            _collapsedSearchGroups.Clear();
            SearchHint.IsVisible = !Search.IsFocused && string.IsNullOrEmpty(Search.Text);
            RefreshAssets();
        };
        Assets.AddHandler(PointerWheelChangedEvent, ScrollAssets, RoutingStrategies.Tunnel);
        PinnedGroup.AddHandler(PointerWheelChangedEvent, ScrollAssets, RoutingStrategies.Tunnel);
        Assets.AddHandler(ScrollViewer.ScrollChangedEvent, (_, _) => UpdatePinnedGroup());
        Assets.SizeChanged += (_, _) => UpdatePinnedGroup();
        Assets.AddHandler(KeyDownEvent, (_, _) => _scrolling = false, RoutingStrategies.Tunnel);
        Assets.AddHandler(PointerPressedEvent, (_, e) =>
        {
            _scrolling = false;
            SelectExportRange(e);
        }, RoutingStrategies.Tunnel);
        Assets.SelectionChanged += (_, _) => _previewJob = ShowAssetAsync();
        TerrainBackend.SelectionChanged += (_, _) => BackendChanged();
        ModelBackend.SelectionChanged += (_, _) => BackendChanged();
        Categories.SelectedIndex = 0;
        Opened += (_, _) =>
        {
            bool loaded = ReadParserSettings();
            if (_parserSettings.Language is "zh" or "en")
                ApplyLanguage(_parserSettings.Language);
            if (string.IsNullOrEmpty(Log.Text)) Log.Text = UiLanguage.Pick("就绪", "Ready");
            if (loaded && (!_parserSettings.SettingsHintShown || _parserSettings.Language is not ("zh" or "en")))
            {
                SettingsHint.IsVisible = !_parserSettings.SettingsHintShown;
                _parserSettings = _parserSettings with { SettingsHintShown = true, Language = UiLanguage.Code };
                SaveSettings();
            }
            _job = RunJobAsync(LoadModulesAsync);
        };
        Closing += (_, _) =>
        {
            if ((GamePath.Text?.Trim() ?? "") != (_parserSettings.GameSource ?? "") ||
                (ExportPath.Text?.Trim() ?? "") != (_parserSettings.ExportDirectory ?? ""))
                SaveSettings();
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

    private bool _scrolling, _scrollFramePending;
    private double _scrollFrom, _scrollTo;
    private long _scrollStart;

    private void ScrollAssets(object? sender, PointerWheelEventArgs e)
    {
        if (Assets.Scroll is not { } scroll || e.Delta.Y == 0) return;
        double limit = scroll.Extent.Height - scroll.Viewport.Height;
        if (limit <= 0) return;

        // Accumulate wheel ticks, but discard pending travel when reversing direction.
        double delta = -e.Delta.Y * 120;
        _scrollFrom = scroll.Offset.Y;
        double origin = _scrolling && (_scrollTo - _scrollFrom) * delta > 0 ? _scrollTo : _scrollFrom;
        _scrollTo = Math.Clamp(origin + delta, 0, limit);
        _scrollStart = System.Diagnostics.Stopwatch.GetTimestamp();
        e.Handled = true;
        _scrolling = true;
        if (_scrollFramePending) return;
        _scrollFramePending = true;
        RequestAnimationFrame(AdvanceAssetScroll);
    }

    private void AdvanceAssetScroll(TimeSpan timestamp)
    {
        _scrollFramePending = false;
        if (!_scrolling || Assets.Scroll is not { } scroll) return;
        double t = Math.Min(1, System.Diagnostics.Stopwatch.GetElapsedTime(_scrollStart).TotalMilliseconds / 170);
        double y = _scrollTo + (_scrollFrom - _scrollTo) * Math.Pow(1 - t, 3);
        double limit = Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height);
        scroll.Offset = new Avalonia.Vector(scroll.Offset.X, Math.Clamp(y, 0, limit));
        _scrolling = _scrollFramePending = t < 1 && _scrollFrom != _scrollTo;
        if (_scrolling) RequestAnimationFrame(AdvanceAssetScroll);
    }

    private readonly HashSet<ResourceAsset> _checkedAssets = [];
    private ResourceAsset? _selectionAnchor;
    private ResourceAsset[] _selectionScope = [];
    private readonly HashSet<ResourceGroup> _collapsedGroups = [];
    private readonly HashSet<ResourceGroup> _collapsedSearchGroups = [];

    private readonly List<int> _headerRows = [];

    private void IndexGroupRows(AvaloniaList<object> rows)
    {
        PinnedGroup.IsVisible = false;
        PinnedGroup.Content = null;
        _headerRows.Clear();
        for (int i = 0; i < rows.Count && rows[i] is ResourceGroupHeader header; )
        {
            _headerRows.Add(i);
            i += 1 + (header.Expanded ? header.Count : 0);
        }
        Dispatcher.UIThread.Post(UpdatePinnedGroup, DispatcherPriority.Loaded);
    }

    private void UpdatePinnedGroup()
    {
        if (_headerRows.Count == 0 || Assets.Scroll?.Offset.Y <= 0 ||
            Assets.ItemsPanelRoot is not VirtualizingStackPanel panel || panel.FirstRealizedIndex < 0)
        {
            PinnedGroup.IsVisible = false;
            return;
        }

        // Use actual row bounds because asset rows and group headers differ in height.
        for (int i = panel.FirstRealizedIndex; i <= panel.LastRealizedIndex; i++)
        {
            if (Assets.ContainerFromIndex(i) is not { } row || row.TranslatePoint(default, Assets) is not { } top ||
                top.Y + row.Bounds.Height + row.Margin.Bottom <= 0) continue;
            int group = _headerRows.BinarySearch(i);
            if (group < 0) group = ~group - 1;
            if (group < 0 || (_headerRows[group] == i && top.Y >= 0)) break;
            var header = Assets.Items[_headerRows[group]];
            if (!ReferenceEquals(PinnedGroup.Content, header)) PinnedGroup.Content = header;
            if (PinnedGroup.Width != row.Bounds.Width) PinnedGroup.Width = row.Bounds.Width;
            double shift = 0;
            if (group + 1 < _headerRows.Count && _headerRows[group + 1] <= panel.LastRealizedIndex &&
                Assets.ContainerFromIndex(_headerRows[group + 1]) is { } next &&
                next.TranslatePoint(default, Assets) is { } point)
                shift = Math.Min(0, point.Y - next.Bounds.Height);
            ((TranslateTransform)PinnedGroup.RenderTransform!).Y = shift;
            PinnedGroup.IsVisible = true;
            return;
        }
        PinnedGroup.IsVisible = false;
    }

    private void ToggleResourceGroup(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ResourceGroupHeader header } ||
            Assets.ItemsSource is not AvaloniaList<object> rows) return;
        int index = rows.IndexOf(header);
        if (index < 0) return;
        _scrolling = false;
        // Reveal a pinned header while its original rows still have valid layout bounds.
        if (ReferenceEquals(PinnedGroup.Content, header) && PinnedGroup.IsVisible)
            Assets.ScrollIntoView(index);
        var collapsed = string.IsNullOrWhiteSpace(Search.Text) ? _collapsedGroups : _collapsedSearchGroups;
        if (header.Expanded)
        {
            collapsed.Add(header.Group);
            rows.RemoveRange(index + 1, header.Count);
        }
        else
        {
            collapsed.Remove(header.Group);
            rows.InsertRange(index + 1, header.Matches);
        }
        rows[index] = header with { Expanded = !header.Expanded };
        IndexGroupRows(rows);
    }

    private void RefreshAssets()
    {
        _scrolling = false;
        string query = Search.Text?.Trim() ?? "";
        var previous = Assets.SelectedItem as ResourceAsset;
        var group = GroupPicker.SelectedItem as ResourceGroup;
        var rows = new AvaloniaList<object>();

        if (group is { IsAll: true })
        {
            var filtered = query.Length == 0 ? null : new List<ResourceAsset>();
            var collapsed = query.Length == 0 ? _collapsedGroups : _collapsedSearchGroups;
            foreach (var section in _groups[Math.Max(0, Categories.SelectedIndex)].Skip(1))
            {
                var matches = query.Length == 0 ? section.Items : ResourceGroups.Filter(section, query);
                if (matches.Length == 0) continue;
                filtered?.AddRange(matches);
                bool expanded = !collapsed.Contains(section);
                rows.Add(new ResourceGroupHeader(section, matches, expanded));
                if (expanded) rows.AddRange(matches);
            }
            _selectionScope = filtered?.ToArray() ?? group.Items;
        }
        else
        {
            _selectionScope = query.Length == 0 ? group?.Items ?? [] : ResourceGroups.Filter(group, query);
            rows.AddRange(_selectionScope);
        }

        _refreshing = true;
        _selectionAnchor = null;
        Assets.ItemsSource = rows;
        IndexGroupRows(rows);
        Assets.SelectedItem = previous != null && rows.Contains(previous) ? previous : rows.OfType<ResourceAsset>().FirstOrDefault();
        _refreshing = false;
        AssetCount.Text = UiLanguage.Pick($"{_selectionScope.Length:N0} 项", $"{_selectionScope.Length:N0} items");
        UpdateExportSelection();
        _previewJob = ShowAssetAsync();
    }

    private void RefreshGroups()
    {
        int category = Math.Max(Categories.SelectedIndex, 0);
        LibraryArtwork.CategoryPosition = category;
        var groups = _groups[category];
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
        ["language"] = UiLanguage.Code, ["command"] = command, ["asset"] = asset, ["work"] = work,
        ["terrainBackend"] = (TerrainBackend.SelectedItem as BackendOption)?.Name,
        ["modelBackend"] = (ModelBackend.SelectedItem as BackendOption)?.Name,
        ["terrainScript"] = _parserSettings.TerrainScript,
        ["modelScript"] = _parserSettings.ModelScript,
        ["parserDirectory"] = ParserModuleDirectory,
        ["nativeParsing"] = !UsePython,
        ["meshDirs"] = _catalog.MeshDirs, ["imageDirs"] = _catalog.ImageDirs,
        ["materials"] = IncludeMaterial.IsChecked == true,
        ["textures"] = IncludeTexture.IsChecked == true && IncludeMaterial.IsChecked == true,
        ["markers"] = IncludeMarkers.IsChecked == true,
        ["markerClasses"] = _markerClasses?.Where(marker => marker.Enabled).Select(marker => marker.Name).ToArray()
    };

    private async Task<T> CallAsync<T>(Dictionary<string, object?> request, CancellationToken cancellation)
    {
        string python = _pythonExecutable ?? throw new InvalidOperationException(UiLanguage.Pick("系统 PATH 中未找到 Python", "Python not found on PATH"));
        return await _engine.RunAsync<T>(python, request,
            line => Dispatcher.UIThread.Post(() => Report(line)), cancellation);
    }

    private async Task LoadModulesAsync(CancellationToken cancellation)
    {
        _pythonModules = new([], []);
        try
        {
            Directory.CreateDirectory(ParserModuleDirectory);
            _pythonExecutable = FindPythonOnPath(Environment.GetEnvironmentVariable("PATH"));
            PythonStatus.Text = _pythonExecutable == null ? UiLanguage.Pick("PATH 中未找到 Python", "Python not found on PATH") : UiLanguage.Pick("已从 PATH 检测到 Python", "Python detected on PATH");
            ToolTip.SetTip(PythonStatus, _pythonExecutable);
            if (UsePython && _pythonExecutable != null)
                _pythonModules = await CallAsync<BackendCatalog>(Request("modules"), cancellation);
            cancellation.ThrowIfCancellationRequested();
        }
        finally { ApplyBackendMode(); }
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
        AssetTitle.Text = asset?.Name ?? UiLanguage.Pick("请选择资源", "Choose an asset");
        AssetFile.Text = asset?.File ?? UiLanguage.Pick("尚未选择资源", "No asset selected");
        ToolTip.SetTip(AssetFile, asset?.Path);
        CopyAssetPathButton.IsVisible = asset != null;
        ExportFormat.Text = UiLanguage.Pick("导出格式  ", "Format  ") + Formats[category];
        PreviewLabel.Text = asset == null ? (_catalog.Items.Length == 0 ? UiLanguage.Pick("扫描目录后选择资源", "Scan a folder and select an asset") : UiLanguage.Pick("请选择资源", "Choose an asset")) : category switch { 2 => UiLanguage.Pick("正在解码纹理…", "Decoding texture…"), 3 => UiLanguage.Pick("音频试听", "Audio preview"), _ => UiLanguage.Pick("正在解析模型…", "Parsing mesh…") };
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
            if (asset.Category == 0 && !UsePython && !asset.File.Equals("objects.level.bin", StringComparison.OrdinalIgnoreCase))
            {
                string? backend = (TerrainBackend.SelectedItem as BackendOption)?.Name;
                if (backend == null) throw new InvalidOperationException(UiLanguage.Pick("C# 地形解析器不可用，请检查 meshoptimizer 或切换到 Python", "C# terrain parser unavailable. Check meshoptimizer or switch to Python."));
                bool geoOnly = backend == TerrainParser.GeometryBackend;
                var terrain = await Task.Run(() => TerrainParser.Read(asset.Path, geoOnly, cancellation.Token), cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                if (terrain.Vertices.Count == 0 || terrain.Faces.Count == 0)
                    throw new InvalidDataException(UiLanguage.Pick("解析结果为空，请检查文件格式和解析模块", "Empty result. Check the format and parser."));
                ShowMesh(new MeshGeometry(terrain.Vertices.ToArray(), terrain.Faces.ToArray(),
                    terrain.Vertices.Count, terrain.Faces.Count, terrain.Colors.ToArray()));
                return;
            }
            PreviewResult result;
            if (asset.Category == 2 && !UsePython)
            {
                Directory.CreateDirectory(work);
                string path = Path.Combine(work, "preview.png");
                await Task.Run(() => TextureDecoder.Decode(asset.Path, path, cancellation.Token), cancellation.Token);
                result = new PreviewResult(path, "image");
            }
            else
            {
                result = await CallAsync<PreviewResult>(Request("preview", asset, work), cancellation.Token);
            }
            cancellation.Token.ThrowIfCancellationRequested();
            if (result.Kind == "geometry")
            {
                string json = await File.ReadAllTextAsync(result.Path, cancellation.Token);
                var mesh = JsonSerializer.Deserialize<MeshGeometry>(json, EngineClient.JsonOptions)
                    ?? throw new InvalidDataException(UiLanguage.Pick("未返回模型数据", "No mesh data returned"));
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
                PreviewLabel.Text = UiLanguage.Pick("预览失败，详见设置中的指令控制台", "Preview failed. See the console in Settings.");
                Report(UiLanguage.Pick("预览失败 · ", "Preview failed · ") + error.Message);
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
        PreviewLabel.Text = UiLanguage.Pick($"{mesh.VertexCount:N0} 顶点 · {mesh.FaceCount:N0} 面", $"{mesh.VertexCount:N0} vertices · {mesh.FaceCount:N0} faces");
        if (mesh.FaceCount > mesh.Faces.Length) PreviewLabel.Text += UiLanguage.Pick($" · 预览 {mesh.Faces.Length:N0} 面", $" · previewing {mesh.Faces.Length:N0} faces");
        if (mesh.PreviewNote is { } note) PreviewLabel.Text += $" · {note}";
    }

    private async void CopyAssetPath(object? sender, RoutedEventArgs e)
    {
        if (Assets.SelectedItem is not ResourceAsset asset || Clipboard is not { } clipboard) return;
        try
        {
            await clipboard.SetTextAsync(asset.Path);
            Status.Text = UiLanguage.Pick("已复制资源路径。", "Asset path copied.");
        }
        catch (Exception error)
        {
            Status.Text = UiLanguage.Pick("复制资源路径失败。", "Could not copy asset path.");
            Report($"{Status.Text} {error.Message}");
        }
    }

    private async void BrowseGame(object? sender, RoutedEventArgs e) => await PickFolder(GamePath, UiLanguage.Pick("选择游戏或资源目录", "Choose game or asset folder"));
    private async void BrowseExport(object? sender, RoutedEventArgs e) => await PickFolder(ExportPath, UiLanguage.Pick("选择导出目录", "Choose output folder"));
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
                Title = UiLanguage.Pick("打开光遇 APK 或资源 ZIP", "Open Sky APK or asset ZIP"),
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
            throw new IOException(UiLanguage.Pick("请选择有效的游戏目录或 APK / ZIP 文件", "Choose a valid game folder, APK or ZIP file"));
        Status.Text = archive ? UiLanguage.Pick("正在解包并扫描资源…", "Extracting and scanning…") : UiLanguage.Pick("正在扫描资源目录…", "Scanning folder…");
        Report(Status.Text);
        string? work = archive ? Path.Combine(_tempRoot, "archive-" + Guid.NewGuid().ToString("N")) : null;
        try
        {
            var request = Request(archive ? "scanArchive" : "scan", work: work);
            request["path"] = source;
            request["nativeAudio"] = !UsePython;
            var catalog = await CallAsync<ResourceCatalog>(request, cancellation);
            if (catalog.AudioBanks is { Length: > 0 } banks)
            {
                var items = new List<ResourceAsset>(catalog.Items);
                // Limit decoder processes and preserve scan order regardless of completion order.
                var counts = new int[banks.Length];
                await Parallel.ForEachAsync(Enumerable.Range(0, banks.Length), new ParallelOptions
                {
                    MaxDegreeOfParallelism = Math.Min(3, Environment.ProcessorCount),
                    CancellationToken = cancellation
                }, async (i, token) => counts[i] = await AudioDecoder.CountAsync(banks[i], token));
                for (int i = 0; i < banks.Length; i++)
                {
                    string bank = banks[i];
                    int count = counts[i];
                    string filename = Path.GetFileName(bank);
                    for (int index = 1; index <= count; index++)
                        items.Add(new ResourceAsset($"{filename[..^13]} #{index:000}", filename, bank, 3, index));
                    if (count == 0) Report(UiLanguage.Pick($"无法读取音频条目 · {bank}", $"Cannot read audio entries · {bank}"));
                }
                catalog = catalog with { Items = items.ToArray() };
                if (archive && items.Count == 0) throw new IOException(UiLanguage.Pick("压缩包内没有可识别的音频条目", "No supported audio entries in archive"));
            }
            cancellation.ThrowIfCancellationRequested();
            string? previousArchive = _archiveWork;
            _archiveWork = work;
            GamePath.Text = source;
            _catalog = catalog;
            _groups = ResourceGroups.Build(catalog);
            _checkedAssets.Clear();
            _collapsedGroups.Clear();
            _collapsedSearchGroups.Clear();
            foreach (var groups in _groups.Skip(1))
                _collapsedGroups.UnionWith(groups.Skip(2));
            _markerClasses = null;
            MarkerList.ItemsSource = null;
            MarkerPanel.IsVisible = MarkerPanel.IsExpanded = false;
            RefreshGroups();
            if (previousArchive != null) DeleteWork(previousArchive);
            Status.Text = catalog.Items.Length == 0 ? catalog.Diagnostic ?? UiLanguage.Pick("未找到原始资源文件。", "No source assets found.")
                : UiLanguage.Pick($"扫描完成，共 {catalog.Items.Length:N0} 项资源。Ctrl 点选，Shift 连选，Ctrl + Shift 追加范围。", $"Found {catalog.Items.Length:N0} assets. Ctrl toggles, Shift selects a range, Ctrl + Shift adds a range.");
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
            .Select(item => Path.GetDirectoryName(item.Path)!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (folders.Length == 0) throw new InvalidOperationException(UiLanguage.Pick("请先扫描包含关卡的资源目录或压缩包", "Scan a folder or archive containing levels first"));
        Status.Text = UiLanguage.Pick("正在扫描标记类名…", "Scanning marker classes…");
        var request = Request("scanMarkerClasses");
        request["mapFolders"] = folders;
        var result = UsePython ? await CallAsync<MarkerScanResult>(request, cancellation)
            : await Task.Run(() => LevelParser.ScanMarkers(folders,
                line => Dispatcher.UIThread.Post(() => Report(line)), cancellation), cancellation);
        cancellation.ThrowIfCancellationRequested();
        var previous = _markerClasses?.ToDictionary(marker => marker.Name, marker => marker.Enabled);
        _markerClasses = result.Classes.Select(name => new MarkerClass(name)
        {
            Enabled = previous?.GetValueOrDefault(name, true) ?? true
        }).ToArray();
        MarkerList.ItemsSource = _markerClasses;
        MarkerPanel.Header = UiLanguage.Pick($"标记类名（{_markerClasses.Length}）", $"Marker classes ({_markerClasses.Length})");
        MarkerPanel.IsVisible = MarkerPanel.IsExpanded = _markerClasses.Length > 0;
        Status.Text = UiLanguage.Pick($"已扫描 {result.Scanned} 个关卡，找到 {_markerClasses.Length} 个标记类名。", $"Scanned {result.Scanned} levels and found {_markerClasses.Length} marker classes.");
        if (result.Failed > 0) Status.Text += UiLanguage.Pick($" {result.Failed} 个关卡解析失败，详见指令控制台。", $" {result.Failed} levels failed. See the console.");
        Report(Status.Text);
    });

    private void Export(object? sender, RoutedEventArgs e) => StartExport();

    private void ExportCheckLoaded(object? sender, RoutedEventArgs e) => SyncExportCheck(sender, e);

    private void SyncExportCheck(object? sender, EventArgs e)
    {
        if (sender is not CheckBox box) return;
        if (box.DataContext is ResourceAsset asset)
            box.IsChecked = _checkedAssets.Contains(asset);
        else if (box.DataContext is ResourceGroupHeader header)
        {
            var items = header.Group.Items;
            int count = items.Count(_checkedAssets.Contains);
            box.IsChecked = count == 0 ? false : count == items.Length ? true : null;
        }
    }

    private void SelectExportRange(PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(Assets).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed ||
            e.Source is not Avalonia.Visual source || Assets.ItemsSource is not AvaloniaList<object> rows) return;
        var row = source as ListBoxItem ?? source.FindAncestorOfType<ListBoxItem>();
        if (row?.DataContext is not ResourceAsset asset) return;

        bool extend = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        bool toggle = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (!extend)
        {
            _selectionAnchor = asset;
            if (!toggle) return; // Normal clicks go to the preview or the checkbox.
            ToggleAsset(asset);
        }
        else
        {
            int end = rows.IndexOf(asset);
            if (end < 0) return;
            int start = _selectionAnchor == null ? -1 : rows.IndexOf(_selectionAnchor);
            if (start < 0)
            {
                _selectionAnchor = asset;
                start = end;
            }
            // Keep checked items outside the displayed list, including collapsed groups.
            if (!toggle) _checkedAssets.ExceptWith(rows.OfType<ResourceAsset>());
            for (int i = Math.Min(start, end); i <= Math.Max(start, end); i++)
                if (rows[i] is ResourceAsset item) _checkedAssets.Add(item);
        }
        e.Handled = true;
        UpdateExportSelection();
    }

    private void ToggleAsset(ResourceAsset asset)
    {
        if (!_checkedAssets.Add(asset)) _checkedAssets.Remove(asset);
    }

    private void ToggleExportCheck(object? sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox box) return;
        if (box.DataContext is ResourceAsset asset)
        {
            _selectionAnchor = asset;
            ToggleAsset(asset);
        }
        else if (box.DataContext is ResourceGroupHeader header)
        {
            ToggleRange(header.Group.Items);
        }
        UpdateExportSelection();
    }

    private void ToggleAllAssets(object? sender, RoutedEventArgs e)
    {
        ToggleRange(_selectionScope);
        UpdateExportSelection();
    }

    private void ToggleRange(ResourceAsset[] items)
    {
        if (items.All(_checkedAssets.Contains)) _checkedAssets.ExceptWith(items);
        else _checkedAssets.UnionWith(items);
    }

    private void UpdateExportSelection()
    {
        foreach (var box in Assets.GetVisualDescendants().OfType<CheckBox>())
            SyncExportCheck(box, EventArgs.Empty);
        if (PinnedGroup.IsVisible)
            foreach (var box in PinnedGroup.GetVisualDescendants().OfType<CheckBox>())
                SyncExportCheck(box, EventArgs.Empty);
        ToggleAllButton.IsEnabled = !_busy && _selectionScope.Length > 0;
        ToggleAllButton.Content = _selectionScope.Length > 0 && _selectionScope.All(_checkedAssets.Contains)
            ? UiLanguage.Pick("全不选", "Clear all") : UiLanguage.Pick("全选", "Select all");
        ExportCount.Text = UiLanguage.Pick($"待导出 {_checkedAssets.Count:N0} 项", $"{_checkedAssets.Count:N0} selected");
    }

    private void StartExport()
    {
        var selected = _catalog.Items.Where(_checkedAssets.Contains).ToArray();
        string? groupName = GroupPicker.SelectedItem is ResourceGroup { IsAll: false } group
            && selected.Length == group.Items.Length && group.Items.All(_checkedAssets.Contains) ? group.Name : null;
        _job = RunJobAsync(cancellation => ExportResourcesAsync(selected, groupName, cancellation));
    }

    private async Task ExportResourcesAsync(ResourceAsset[] selected, string? groupName, CancellationToken cancellation)
    {
        if (selected.Length == 0) throw new InvalidOperationException(UiLanguage.Pick("请先勾选要导出的资源", "Check assets to export first"));
        string output = ExportPath.Text?.Trim() ?? "";
        if (output.Length == 0) throw new IOException(UiLanguage.Pick("请先选择导出目录", "Choose an output folder first"));
        output = Path.GetFullPath(output);
        Directory.CreateDirectory(output);
        string groupOutput = groupName == null ? output : Path.Combine(output, ExportFolderName(groupName));
        var options = Request("export");
        if (groupName != null) Report(UiLanguage.Pick($"开始导出分组 · {groupName} · {selected.Length:N0} 项", $"Exporting group · {groupName} · {selected.Length:N0} items"));
        int success = 0;
        for (int index = 0; index < selected.Length; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var asset = selected[index];
            // Stage beside the destination so the completed directory can be renamed atomically.
            string staging = Path.Combine(output, ".skyvex-" + Guid.NewGuid().ToString("N"));
            try
            {
                Status.Text = UiLanguage.Pick($"正在导出 {index + 1}/{selected.Length} · {asset.Name}", $"Exporting {index + 1}/{selected.Length} · {asset.Name}");
                Report(Status.Text);
                if (!UsePython && asset.Category == 0 && options["terrainBackend"] == null
                    && !asset.File.Equals("objects.level.bin", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(UiLanguage.Pick("C# 地形解析器不可用，请检查 meshoptimizer 或切换到 Python", "C# terrain parser unavailable. Check meshoptimizer or switch to Python."));
                var request = new Dictionary<string, object?>(options) { ["asset"] = asset, ["work"] = staging };
                var result = asset.Category == 1 && options["modelBackend"] as string == MeshParser.BackendName
                    ? await Task.Run(() => NativeMeshOperations.Export(asset, staging, options["materials"] is true, cancellation), cancellation)
                    : asset.Category == 2 && !UsePython ? await Task.Run(() => TextureDecoder.Export(asset, staging, cancellation), cancellation)
                    : asset.Category == 3 && !UsePython ? await AudioDecoder.ExportAsync(asset, staging, cancellation)
                    : await CallAsync<ExportResult>(request, cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (result.Files.Length == 0) throw new IOException(UiLanguage.Pick("没有生成输出文件", "No output files generated"));
                Directory.CreateDirectory(groupOutput);
                string destination = Path.Combine(groupOutput, ExportFolderName(asset.Name));
                Directory.Move(staging, destination);
                Report(UiLanguage.Pick($"导出完成 · {result.Files.Length} 个文件 → {destination}", $"Exported {result.Files.Length} files → {destination}"));
                success++;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) { Report(UiLanguage.Pick($"导出失败 · {asset.Name} · {error.Message}", $"Export failed · {asset.Name} · {error.Message}")); }
            finally { DeleteWork(staging); }
        }
        Status.Text = UiLanguage.Pick($"导出结束，成功 {success}/{selected.Length}。详细结果见设置中的指令控制台。", $"Exported {success}/{selected.Length}. See the console in Settings for details.");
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
        catch (OperationCanceledException) { Status.Text = UiLanguage.Pick("操作已取消。", "Canceled."); Report(Status.Text); }
        catch (Exception error) { Status.Text = error.Message; Report(UiLanguage.Pick("操作失败 · ", "Operation failed · ") + error.Message); }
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
        TerrainBackend.IsEnabled = ModelBackend.IsEnabled = ParserMode.IsEnabled = ReloadModules.IsEnabled = !busy;
        BrowseParserDirectoryButton.IsEnabled = ImportTerrain.IsEnabled = ImportModel.IsEnabled = !busy;
        TestTerrain.IsEnabled = TestModel.IsEnabled = !busy;
        CancelOperation.IsVisible = busy;
        PlayAudio.IsEnabled = !busy;
        MarkerOptions.IsEnabled = IncludeMarkers.IsEnabled = !busy;
        GroupPicker.IsEnabled = !busy;
        ToggleAllButton.IsEnabled = !busy && _selectionScope.Length > 0;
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

    private void DismissSettingsHint(object? sender, RoutedEventArgs e) => SettingsHint.IsVisible = false;

    private void TogglePage(object? sender, RoutedEventArgs e)
    {
        SettingsHint.IsVisible = false;
        _scrolling = false;
        bool settings = !SettingsPage.IsVisible;
        SettingsPage.IsVisible = settings;
        GameDirectory.IsVisible = ExportDirectory.IsVisible = WorkspaceLayout.IsVisible = !settings;
        ((RotateTransform)StarMark.RenderTransform!).Angle = settings ? -45 : 0;
        UpdatePageSwitch(settings);
        if (settings && !_busy && UsePython) _job = RunJobAsync(LoadModulesAsync);
    }

    private void UpdatePageSwitch(bool settings)
    {
        AutomationProperties.SetName(PageSwitch, settings ? UiLanguage.Pick("返回主界面", "Back to library") : UiLanguage.Pick("打开设置", "Open settings"));
        ToolTip.SetTip(PageSwitch, settings ? UiLanguage.Pick("返回主界面", "Back to library") : UiLanguage.Pick("设置", "Settings"));
    }

    private void ResetPreview(object? sender, RoutedEventArgs e) => Preview.Reset();
    private void ToggleWireframe(object? sender, RoutedEventArgs e) =>
        Preview.SetWireframe(sender is ToggleButton { IsChecked: true });
}
