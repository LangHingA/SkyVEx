using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace SkyVEx.Desktop;

public partial class MainWindow
{
    private async void OpenExportDirectory(object? sender, RoutedEventArgs e) => await OpenExportDirectoryAsync();

    private async Task OpenExportDirectoryAsync()
    {
        try
        {
            string path = ExportPath.Text?.Trim() ?? "";
            if (path.Length == 0) throw new IOException(UiLanguage.Pick("请先填写或选择导出目录", "Choose an output folder first"));

            var directory = new DirectoryInfo(path);
            if (!directory.Exists) throw new DirectoryNotFoundException(UiLanguage.Pick($"导出目录不存在 · {directory.FullName}", $"Output folder does not exist · {directory.FullName}"));
            if (!await Launcher.LaunchDirectoryInfoAsync(directory))
                throw new IOException(UiLanguage.Pick($"无法打开导出目录 · {directory.FullName}", $"Cannot open output folder · {directory.FullName}"));

            Report(UiLanguage.Pick($"已打开导出目录 · {directory.FullName}", $"Opened output folder · {directory.FullName}"));
        }
        catch (Exception error)
        {
            Status.Text = error.Message;
            Report(error.Message);
        }
    }

    private async void SubmitConsoleCommand(object? sender, RoutedEventArgs e) => await RunConsoleCommandAsync();

    private async void SubmitConsoleCommandOnEnter(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await RunConsoleCommandAsync();
    }

    private void ApplyLanguage(string language)
    {
        UiLanguage.Apply(Resources, language);
        GameArtwork.InvalidateVisual();
        ExportArtwork.InvalidateVisual();
        LibraryArtwork.InvalidateVisual();
        UpdatePageSwitch(SettingsPage.IsVisible);
    }

    private void LanguageCommand(string argument)
    {
        string? language = argument.ToLowerInvariant() switch
        {
            "english" or "en" => "en",
            "chinese" or "cn" => "zh",
            _ => null
        };
        if (language == null)
        {
            Report(UiLanguage.Pick("当前语言：中文", "Current language: English") +
                " · /language  /lg English | Chinese | en | cn");
            return;
        }
        if (_busy)
        {
            Report(UiLanguage.Pick("请在当前操作完成后切换语言。", "Wait for the current operation to finish."));
            return;
        }

        _parserSettings = _parserSettings with { Language = language };
        ApplyLanguage(language);
        SaveSettings();
        ApplyBackendMode();
        PythonStatus.Text = _pythonExecutable == null
            ? UiLanguage.Pick("PATH 中未找到 Python", "Python not found on PATH")
            : UiLanguage.Pick("已从 PATH 检测到 Python", "Python detected on PATH");
        if (_markerClasses != null)
            MarkerPanel.Header = UiLanguage.Pick($"标记类名（{_markerClasses.Length}）", $"Marker classes ({_markerClasses.Length})");
        int group = GroupPicker.SelectedIndex;
        _refreshing = true;
        GroupPicker.ItemsSource = null;
        GroupPicker.ItemsSource = _groups[Math.Max(0, Categories.SelectedIndex)];
        GroupPicker.SelectedIndex = group;
        _refreshing = false;
        RefreshAssets();
        Status.Text = UiLanguage.Pick("已切换为中文。", "Switched to English.");
        Report(Status.Text);
    }

    private async Task RunConsoleCommandAsync()
    {
        string command = ConsoleCommand.Text?.Trim() ?? "";
        if (command.Length == 0) return;
        ConsoleCommand.Clear();
        Report($"> {command}");

        string[] parts = command.Split((char[]?)null, 2, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts[0].ToLowerInvariant() is "/language" or "/lg" or "lg" or "language")
        {
            LanguageCommand(parts.Length == 2 ? parts[1] : "");
            return;
        }

        switch (command.ToLowerInvariant())
        {
            case "help":
                Report(UiLanguage.Pick("""
                    help         查看可用指令
                    open-export  打开当前导出目录
                    scan         扫描当前游戏目录或 APK / ZIP
                    export       导出所有分类中已勾选的资源
                    cancel       取消当前操作
                    /language 或 /lg  English | Chinese | en | cn
                    """, """
                    help         Show available commands
                    open-export  Open the output folder
                    scan         Scan the current folder, APK or ZIP
                    export       Export checked assets across all categories
                    cancel       Cancel the current operation
                    /language or /lg  English | Chinese | en | cn
                    """));
                break;
            case "open-export":
                await OpenExportDirectoryAsync();
                break;
            case "scan" or "export" when _busy:
                Report(UiLanguage.Pick("有操作正在执行，可输入 cancel 取消。", "Operation in progress. Type cancel to stop."));
                break;
            case "scan":
                StartScan();
                break;
            case "export":
                StartExport();
                break;
            case "cancel":
                if (_jobCancellation is { } pending) pending.Cancel();
                else Report(UiLanguage.Pick("当前没有可取消的操作。", "No active operation."));
                break;
            default:
                Report(UiLanguage.Pick("未知指令，输入 help 查看可用指令。", "Unknown command. Type help for commands."));
                break;
        }
    }
}
