// Original TGCL parser and C# adaptation: LANGHINGA (SkyVEx, MIT).
// Format reference: Miau · https://github.com/Miau0x1/Sky-.bin-reader
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace SkyVEx.Desktop;

internal static class LevelParser
{
    private sealed record LevelClass(string Name, LevelProperty[] Properties);
    private sealed record LevelProperty(string Name, uint Type, uint Size, uint ElementClass);
    internal sealed record Level(uint Version,
        [property: JsonPropertyName("BSTNodes")] Dictionary<string, Dictionary<string, object?>> Nodes);

    internal static Level Read(string path, CancellationToken cancellation = default)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream, Encoding.UTF8);
        if (!reader.ReadBytes(4).AsSpan().SequenceEqual("TGCL"u8))
            throw new InvalidDataException(UiLanguage.Pick("不是 TGCL 关卡文件", "Not a TGCL level"));
        uint version = reader.ReadUInt32();
        uint classCount = reader.ReadUInt32(), propertyCount = reader.ReadUInt32(), nodeCount = reader.ReadUInt32();
        reader.ReadUInt32();
        uint classOffset = reader.ReadUInt32(), propertyOffset = reader.ReadUInt32();
        uint nameOffset = reader.ReadUInt32(), nodeOffset = reader.ReadUInt32();
        reader.ReadUInt32();

        CheckTable(classOffset, classCount, 12);
        CheckTable(propertyOffset, propertyCount, 16);
        CheckTable(nodeOffset, nodeCount, 5);
        CheckTable(nameOffset, 0, 1);
        stream.Position = classOffset;
        var classes = new (uint Name, uint Start, uint Count)[classCount];
        for (int i = 0; i < classes.Length; i++)
            classes[i] = (reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32());
        stream.Position = propertyOffset;
        var properties = new (uint Type, uint Name, uint Size, uint ElementClass)[propertyCount];
        for (int i = 0; i < properties.Length; i++)
            properties[i] = (reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32());
        var names = new Dictionary<uint, string>();
        var definitions = new LevelClass[classes.Length];
        for (int i = 0; i < classes.Length; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var (name, start, count) = classes[i];
            int end = (int)Math.Min((long)start + count, properties.Length);
            var fields = new LevelProperty[start < end ? end - (int)start : 0];
            for (int k = 0; k < fields.Length; k++)
            {
                var field = properties[(int)start + k];
                fields[k] = new LevelProperty(ReadName(field.Name), field.Type, field.Size, field.ElementClass);
            }
            definitions[i] = new LevelClass(ReadName(name), fields);
        }

        stream.Position = nodeOffset;
        var nodes = new Dictionary<string, Dictionary<string, object?>>();
        for (uint i = 0; i < nodeCount; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            uint index = reader.ReadUInt32();
            nodes[ReadString()] = ReadClass(index, 0);
        }
        return new Level(version, nodes);

        string ReadName(uint offset)
        {
            if (names.TryGetValue(offset, out var value)) return value;
            stream.Position = (long)nameOffset + offset;
            if (stream.Position >= stream.Length) throw new InvalidDataException(UiLanguage.Pick("关卡名称偏移无效", "Invalid level name offset"));
            return names[offset] = ReadString();
        }

        string ReadString()
        {
            using var buffer = new MemoryStream();
            int next;
            while ((next = stream.ReadByte()) > 0) buffer.WriteByte((byte)next);
            return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
        }

        void CheckTable(uint offset, uint count, int stride)
        {
            if (offset + (long)count * stride > stream.Length)
                throw new InvalidDataException(UiLanguage.Pick("关卡表超出文件范围", "Level table exceeds file bounds"));
        }

        Dictionary<string, object?> ReadClass(uint index, int depth)
        {
            if (depth >= 128) throw new InvalidDataException(UiLanguage.Pick("关卡数据嵌套过深", "Level nesting is too deep"));
            var record = new Dictionary<string, object?>();
            if (index >= definitions.Length) return record;
            var definition = definitions[index];
            var fields = new Dictionary<string, object?>();
            record.Add(definition.Name, fields);
            foreach (var field in definition.Properties)
            {
                try
                {
                    fields[field.Name] = field.Type switch
                    {
                        0 => ReadRaw(field.Size),
                        1 => ReadString(),
                        2 => reader.ReadUInt32(),
                        3 => ReadArray(field.ElementClass, depth),
                        _ => ReadHex(Math.Max(field.Size, 4))
                    };
                }
                catch (EndOfStreamException) { break; }
            }
            return record;
        }

        object[] ReadArray(uint elementClass, int depth)
        {
            int count = (int)Math.Min(reader.ReadUInt32(), 100000);
            var array = new object[count];
            for (int i = 0; i < array.Length; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                array[i] = elementClass < definitions.Length
                    ? ReadClass(elementClass, depth + 1) : reader.ReadUInt32();
            }
            return array;
        }

        object ReadRaw(uint size) => size switch
        {
            1 => reader.ReadByte(),
            2 => reader.ReadUInt16(),
            4 => (double)reader.ReadSingle(),
            8 => reader.ReadDouble(),
            10 => ReadPaddedDouble(),
            16 or 64 => new Dictionary<string, object?>
            {
                ["_raw_floats"] = Enumerable.Range(0, (int)size / 4)
                    .Select(_ => ((double)reader.ReadSingle()).ToString("R", CultureInfo.InvariantCulture)).ToArray()
            },
            _ => ReadHex(size)
        };

        double ReadPaddedDouble()
        {
            double value = reader.ReadDouble();
            reader.ReadUInt16();
            return value;
        }

        string ReadHex(uint size) =>
            Convert.ToHexStringLower(reader.ReadBytes((int)Math.Min(size, stream.Length - stream.Position)));
    }

    internal static MarkerScanResult ScanMarkers(IEnumerable<string> folders, Action<string> log, CancellationToken cancellation)
    {
        var classes = new HashSet<string>(StringComparer.Ordinal);
        int scanned = 0, failed = 0;
        foreach (string folder in folders)
        {
            cancellation.ThrowIfCancellationRequested();
            string? path = null;
            try
            {
                path = Directory.EnumerateFiles(folder)
                    .Where(file => Path.GetFileName(file).Equals("objects.level.bin", StringComparison.OrdinalIgnoreCase))
                    .Order(StringComparer.Ordinal).LastOrDefault();
                if (path == null) continue;
                var level = Read(path, cancellation);
                foreach (var node in level.Nodes.Values)
                    foreach (var (name, data) in node)
                        if (!name.Contains("LevelMesh", StringComparison.Ordinal)
                            && data is Dictionary<string, object?> fields && HasTransform(fields))
                            classes.Add(name);
                scanned++;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                failed++;
                log(UiLanguage.Pick($"[WARN] 标记扫描失败: {path ?? folder} · {error.Message}", $"[WARN] Marker scan failed: {path ?? folder} · {error.Message}"));
            }
        }
        if (scanned == 0 && failed > 0) throw new InvalidDataException(UiLanguage.Pick("所有关卡定义均解析失败，详见指令控制台", "All level definitions failed to parse. See the console."));
        return new MarkerScanResult(classes.Order(StringComparer.OrdinalIgnoreCase).ThenBy(name => name, StringComparer.Ordinal).ToArray(), scanned, failed);
    }

    private static object? FindTransform(Dictionary<string, object?> fields)
    {
        foreach (var (key, value) in fields)
            if (key.Contains("transform", StringComparison.OrdinalIgnoreCase)) return value;
        foreach (object? value in fields.Values)
            if (value is Dictionary<string, object?> nested && FindTransform(nested) is { } match) return match;
        return null;
    }

    private static bool HasTransform(Dictionary<string, object?> fields) => FindTransform(fields) switch
    {
        Dictionary<string, object?> matrix => matrix.GetValueOrDefault("_raw_floats") is string[] { Length: >= 16 },
        object[] { Length: >= 16 } values => values[12] is uint && values[13] is uint && values[14] is uint,
        _ => false
    };
}
