using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace SkyVEx.Desktop;

public sealed record ResourceAsset(string Name, string File, string Path, int Category, int Subsong);
public sealed record BackendOption(string Name, string Description, bool Available, string? DisplayName = null)
{
    public string LocalDescription => UiLanguage.Code == "zh" ? Description : Name switch
    {
        "bstbake" => "Sky_Bstbake.py + lz4 (native dependency)",
        "meshes2obj_json" => "meshes2obj_json.py (pure Python)",
        "mesh_parser" => "mesh_parser.py (pure Python)",
        _ => Description
    };

    public override string ToString() => $"{DisplayName ?? Name}{(Available ? "" : UiLanguage.Pick(" · 不可用", " · unavailable"))}";
}
public sealed record BackendCatalog(BackendOption[] Terrain, BackendOption[] Model);
public sealed record ResourceCatalog(ResourceAsset[] Items, string[] MeshDirs, string[] ImageDirs,
    string? Diagnostic = null, string? Root = null, string[]? AudioBanks = null);
public sealed record MarkerScanResult(string[] Classes, int Scanned, int Failed);
public sealed record PreviewResult(string Path, string Kind);
public sealed record ExportResult(string[] Files);
public sealed record MeshGeometry(double[][] Vertices, int[][] Faces, int VertexCount, int FaceCount,
    double[][]? Colors = null, string? PreviewNote = null);

public sealed class EngineClient
{
    internal static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    public async Task<T> RunAsync<T>(string python, Dictionary<string, object?> request, Action<string> log, CancellationToken cancellation)
    {
        string bridge = System.IO.Path.Combine(AppContext.BaseDirectory, "engine", "desktop_bridge.py");
        string host = OperatingSystem.IsWindows() ? "SkyVEx.Desktop.exe" : "SkyVEx.Desktop";
        string executable = Path.Combine(AppContext.BaseDirectory, host);
        if (request.GetValueOrDefault("modelBackend") as string == MeshParser.BackendName)
            request["meshWorker"] = executable;
        if (request.GetValueOrDefault("nativeParsing") is true)
            request["parserWorker"] = executable;
        var start = new ProcessStartInfo(python.Trim())
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        start.ArgumentList.Add("-X");
        start.ArgumentList.Add("utf8");
        start.ArgumentList.Add("-B");
        start.ArgumentList.Add("-u");
        start.ArgumentList.Add(bridge);
        using var process = new Process { StartInfo = start };
        cancellation.ThrowIfCancellationRequested();
        if (!process.Start()) throw new IOException(UiLanguage.Pick("无法启动 Python 解析进程", "Could not start the Python parser"));
        using var registration = cancellation.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        });
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = ReadLogsAsync(process.StandardError, log);
        try
        {
            await process.StandardInput.WriteAsync(JsonSerializer.Serialize(request, JsonOptions));
            process.StandardInput.Close();
            await process.WaitForExitAsync(CancellationToken.None);
            string result = await output;
            string error = await errors;
            cancellation.ThrowIfCancellationRequested();
            if (process.ExitCode != 0) throw new IOException(error.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? UiLanguage.Pick("解析进程失败", "Parser process failed"));
            return JsonSerializer.Deserialize<T>(result, JsonOptions) ?? throw new IOException(UiLanguage.Pick("解析进程没有返回结果", "Parser returned no result"));
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
        }
    }

    private static async Task<string> ReadLogsAsync(StreamReader reader, Action<string> log)
    {
        var errors = new StringBuilder();
        while (await reader.ReadLineAsync() is { } line)
        {
            log(line);
            errors.AppendLine(line);
            if (errors.Length > 16000) errors.Remove(0, errors.Length - 8000);
        }
        return errors.ToString();
    }
}
