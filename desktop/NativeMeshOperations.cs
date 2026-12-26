using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace SkyVEx.Desktop;

internal static class NativeMeshOperations
{
    internal static MeshGeometry ReadPreview(string path)
    {
        var model = ReadGeometry(path);
        return new MeshGeometry(
            model.Vertices.Select(vertex => new[] { vertex.X, vertex.Y, vertex.Z }).ToArray(),
            model.Faces.Select(face => new[] { face.A, face.B, face.C }).ToArray(),
            model.Vertices.Length, model.Faces.Length);
    }

    internal static ExportResult Export(ResourceAsset asset, string work, bool includeMaterial, CancellationToken cancellation)
    {
        var model = ReadGeometry(asset.Path);
        cancellation.ThrowIfCancellationRequested();
        Directory.CreateDirectory(work);
        string name = string.Concat(asset.Name.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_')).Trim('.');
        if (name.Length == 0) name = "asset";
        string obj = name + ".obj", mtl = name + ".mtl";
        using (var writer = new StreamWriter(Path.Combine(work, obj), false, new UTF8Encoding(false), 65536))
        {
            writer.WriteLine($"# Sky Mesh: {name}");
            if (includeMaterial) writer.WriteLine($"mtllib {mtl}");
            writer.WriteLine($"o {name}");
            if (includeMaterial) writer.WriteLine("usemtl model");
            foreach (var vertex in model.Vertices)
            {
                cancellation.ThrowIfCancellationRequested();
                writer.WriteLine(string.Create(CultureInfo.InvariantCulture, $"v {vertex.X:F6} {vertex.Y:F6} {vertex.Z:F6}"));
            }
            foreach (var uv in model.Uvs)
                writer.WriteLine(string.Create(CultureInfo.InvariantCulture, $"vt {uv.U:F6} {uv.V:F6}"));
            foreach (var triangle in model.Faces)
            {
                cancellation.ThrowIfCancellationRequested();
                int a = triangle.A + 1, b = triangle.B + 1, c = triangle.C + 1;
                writer.WriteLine(model.Uvs.Length == 0 ? $"f {a} {b} {c}" : $"f {a}/{a} {b}/{b} {c}/{c}");
            }
        }
        if (includeMaterial)
            File.WriteAllText(Path.Combine(work, mtl), "newmtl model\nKd 0.7500 0.7300 0.6800\nKa 0.1 0.1 0.1\nKs 0 0 0\nd 1.0\n");
        return new ExportResult(includeMaterial ? [obj, mtl] : [obj]);
    }

    private static MeshParser.Model ReadGeometry(string path)
    {
        var model = MeshParser.Read(path);
        if (model.Vertices.Length == 0 || model.Faces.Length == 0)
            throw new InvalidDataException(UiLanguage.Pick("没有可导出的模型几何数据", "No mesh geometry to export"));
        return model;
    }

    internal static void Serve(Stream input, Stream output)
    {
        using var requests = new StreamReader(input, Encoding.UTF8);
        using var response = new BinaryWriter(output, Encoding.UTF8);
        while (requests.ReadLine() is { } line)
        {
            MeshParser.Model model;
            try
            {
                string path = JsonSerializer.Deserialize<string>(line) ?? throw new InvalidDataException(UiLanguage.Pick("缺少模型路径", "Missing model path"));
                model = ReadGeometry(path);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or
                ArgumentException or OverflowException or IndexOutOfRangeException or JsonException)
            {
                byte[] message = Encoding.UTF8.GetBytes(error.Message);
                response.Write(-1);
                response.Write(message.Length);
                response.Write(message);
                response.Flush();
                continue;
            }
            response.Write(model.Vertices.Length);
            response.Write(model.Uvs.Length);
            response.Write(model.Faces.Length);
            response.Write(MemoryMarshal.AsBytes(model.Vertices.AsSpan()));
            response.Write(MemoryMarshal.AsBytes(model.Uvs.AsSpan()));
            response.Write(MemoryMarshal.AsBytes(model.Faces.AsSpan()));
            response.Flush();
        }
    }
}
