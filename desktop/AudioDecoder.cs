// Original SkyVEx audio adapter and C# adaptation: LANGHINGA (MIT).
// Decoding is provided by the upstream vgmstream project; see _vgmstream/COPYING.
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace SkyVEx.Desktop;

internal static class AudioDecoder
{
    private static readonly string Executable = Path.Combine(AppContext.BaseDirectory, "engine", "_vgmstream",
        OperatingSystem.IsWindows() ? "vgmstream-cli.exe" : "vgmstream-cli");

    internal static async Task<int> CountAsync(string bank, CancellationToken cancellation)
    {
        if (!File.Exists(Executable)) return 0;
        var (exitCode, output) = await RunAsync(["-m", bank], cancellation);
        if (exitCode != 0 || !output.Contains("metadata", StringComparison.Ordinal)
            || output.Contains("couldn't", StringComparison.Ordinal) || output.Contains("failed", StringComparison.Ordinal))
            return 0;
        var count = Regex.Match(output, @"stream count:[ 	]*(\d+)");
        return count.Success && int.TryParse(count.Groups[1].Value, CultureInfo.InvariantCulture, out int total) ? total : 1;
    }

    internal static async Task<string> DecodeAsync(ResourceAsset asset, string work, string filename,
        CancellationToken cancellation)
    {
        if (!File.Exists(Executable)) throw new FileNotFoundException(UiLanguage.Pick("找不到 vgmstream 音频解码器", "vgmstream decoder not found"), Executable);
        Directory.CreateDirectory(work);
        string output = Path.Combine(work, filename);
        var (exitCode, _) = await RunAsync(
            ["-s", asset.Subsong.ToString(CultureInfo.InvariantCulture), "-o", output, asset.Path], cancellation);
        if (exitCode != 0 || !File.Exists(output) || new FileInfo(output).Length == 0)
            throw new InvalidDataException(UiLanguage.Pick("音频解码失败", "Audio decoding failed"));
        return output;
    }

    internal static async Task<ExportResult> ExportAsync(ResourceAsset asset, string work, CancellationToken cancellation)
    {
        string name = string.Concat(asset.Name.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_')).Trim('.');
        string file = (name.Length == 0 ? "asset" : name) + ".wav";
        await DecodeAsync(asset, work, file, cancellation);
        return new ExportResult([file]);
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(string[] arguments, CancellationToken cancellation)
    {
        var start = new ProcessStartInfo(Executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        cancellation.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new IOException(UiLanguage.Pick("无法启动 vgmstream 解码器", "Could not start vgmstream"));
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(cancellation);
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                await process.WaitForExitAsync();
            }
        }
        await errors;
        return (process.ExitCode, await output);
    }
}
