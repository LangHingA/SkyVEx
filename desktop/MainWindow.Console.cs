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
            if (path.Length == 0) throw new IOException("请先填写或选择导出目录");

            var directory = new DirectoryInfo(path);
            if (!directory.Exists) throw new DirectoryNotFoundException($"导出目录不存在 · {directory.FullName}");
            if (!await Launcher.LaunchDirectoryInfoAsync(directory))
                throw new IOException($"无法打开导出目录 · {directory.FullName}");

            Report($"已打开导出目录 · {directory.FullName}");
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

    private async Task RunConsoleCommandAsync()
    {
        string command = ConsoleCommand.Text?.Trim() ?? "";
        if (command.Length == 0) return;
        ConsoleCommand.Clear();
        Report($"> {command}");

        switch (command.ToLowerInvariant())
        {
            case "help":
                Report("""
                    help         查看可用指令
                    open-export  打开当前导出目录
                    scan         扫描当前游戏目录或 APK / ZIP
                    export       导出当前选中的资源
                    cancel       取消当前操作
                    """);
                break;
            case "open-export":
                await OpenExportDirectoryAsync();
                break;
            case "scan" or "export" when _busy:
                Report("有操作正在执行，可输入 cancel 取消。");
                break;
            case "scan":
                StartScan();
                break;
            case "export":
                StartExport();
                break;
            case "cancel":
                if (_jobCancellation is { } pending) pending.Cancel();
                else Report("当前没有可取消的操作。");
                break;
            default:
                Report("未知指令，输入 help 查看可用指令。");
                break;
        }
    }
}
