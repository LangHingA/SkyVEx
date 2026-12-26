// Adapted from Sky_Bstbake.py, checion (雨人) and Heriel (落秋).
// Copyright (c) 2026 ThatSkyOldServer · MIT (see NOTICE).
// https://github.com/ThatSkyOldServer/SkyBstbake
// C# adaptation and SkyVEx material integration: LANGHINGA.
// GEO0-only compatibility reference: 县小威's meshes2obj_json.py (that-sky-level, LGPL-2.1).
using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace SkyVEx.Desktop;

internal static class TerrainParser
{
    internal const string BakedBackend = "bstbake_csharp";
    internal const string GeometryBackend = "geo0_csharp";
    private const int VertexStride = 36;
    private const int LodCapacity = 0xC00000;
    private static readonly Lazy<Meshopt?> Decoder = new(LoadDecoder);
    internal static bool IsAvailable => Decoder.Value != null;
    private static readonly (double R, double G, double B) DefaultColor = (.5, .5, .5);
    private static readonly Dictionary<byte, (double R, double G, double B)> MaterialColors = new()
    {
        [0x02] = (.90, .90, .92), [0x03] = (.05, .05, .08), [0x04] = (.85, .85, .80),
        [0x10] = (.18, .22, .42), [0x11] = (.20, .25, .45), [0x12] = (.15, .18, .38),
        [0x13] = (.35, .30, .28), [0x14] = (.40, .38, .35), [0x15] = (.85, .70, .25),
        [0x16] = (.60, .78, .88), [0x17] = (.55, .50, .42), [0x18] = (.50, .45, .38),
        [0x19] = (.52, .48, .40), [0x1A] = (.55, .32, .22), [0x1B] = (.25, .22, .18),
        [0x1C] = (.45, .42, .25), [0x1D] = (.78, .75, .68), [0x1E] = (.45, .32, .18),
        [0x1F] = (.82, .78, .72), [0x20] = (.72, .62, .35), [0x21] = (.68, .58, .32),
        [0x22] = (.78, .70, .45), [0x23] = (.92, .92, .95), [0x24] = (.62, .52, .28),
        [0x25] = (.35, .28, .18), [0x30] = (.35, .55, .20), [0x31] = (.28, .45, .18),
        [0x32] = (.42, .60, .28), [0x33] = (.32, .48, .25), [0x34] = (.22, .15, .25),
        [0x50] = (.75, .78, .82)
    };

    internal sealed record Geometry(List<double[]> Vertices, List<int[]> Faces, List<double[]> Colors, List<int> Materials);

    internal static Geometry Read(string path, bool geoOnly, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        byte[] data = File.ReadAllBytes(path);
        var header = new Cursor(data);
        if (!header.Take(4).SequenceEqual("LVL0"u8)) throw new InvalidDataException(UiLanguage.Pick("不是 LVL0 地形文件", "Not an LVL0 terrain file"));
        int version = header.Count();
        int segments = geoOnly ? header.Count() : header.Take(4)[0];
        ReadOnlySpan<byte> lod = [], geo = [];
        for (int i = 0; i < segments; i++)
        {
            var name = header.Take(4);
            int offset = header.Count(), length = header.Count();
            if (name.SequenceEqual("LOD0"u8)) lod = data.AsSpan(offset, length);
            if (name.SequenceEqual("GEO0"u8)) geo = data.AsSpan(offset, length);
        }
        var result = new Geometry([], [], [], []);
        if (geoOnly || (version >= 57 && !lod.IsEmpty)) ReadGeo(geo, result, geoOnly, cancellation);
        if (geoOnly || lod.IsEmpty) return result;
        var reader = new Cursor(MeshParser.DecodeLz4(lod, LodCapacity, requireExactSize: false));
        int meshes = reader.Count();
        for (int i = 0; i < meshes; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            reader.Skip(reader.Count());
            reader.Skip(4);
            int submeshes = reader.Count();
            bool compressed = reader.Take(1)[0] != 0;
            for (int j = 0; j < submeshes; j++)
            {
                int uv = reader.Count(), indexBytes = reader.Count();
                reader.Skip(checked((compressed ? 12 : 12 * uv) + indexBytes));
            }
        }
        if (version < 57) ReadLegacyTerrain(ref reader, result, cancellation);
        SkipCloud(ref reader, version);
        int skirts = reader.Count(), stride = version >= 57 ? VertexStride : 40;
        for (int i = 0; i < skirts; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            int vertices = reader.Count();
            if (version >= 55)
            {
                var vertexData = reader.Take(reader.Count());
                int indices = reader.Count();
                var indexData = reader.Take(reader.Count());
                if (Decoder.Value is { } decoder)
                    AddIndexed(result, decoder.Decode(vertexData, vertices, stride, true),
                        decoder.Decode(indexData, indices, 2, false), stride);
            }
            else
            {
                var vertexData = reader.Take(checked(vertices * stride));
                var indexData = reader.Take(checked(reader.Count() * 2));
                AddIndexed(result, vertexData, indexData, stride);
            }
        }
        if (reader.Count() != 0)
        {
            int vertices = reader.Count(), indices = reader.Count();
            AddIndexed(result, reader.Take(checked(vertices * 16)), reader.Take(checked(indices * 2)), 16);
        }
        return result;
    }

    private static void ReadLegacyTerrain(ref Cursor reader, Geometry result, CancellationToken cancellation)
    {
        int count = reader.Count();
        for (int i = 0; i < count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            reader.Skip(29);
            int vertices = reader.Count(), indices = reader.Count();
            var vertexData = reader.Take(checked(vertices * VertexStride));
            reader.Skip(reader.Count());
            reader.Skip(40);
            reader.Skip(checked(reader.Count() * 8));
            int triangleEdges = reader.Count(), edges = reader.Count(), tessellatedIndices = reader.Count();
            reader.Skip(checked(4 * triangleEdges + 4 * edges + 2 * tessellatedIndices));
            AddIndexed(result, vertexData, reader.Take(checked(indices * 2)), VertexStride);
        }
    }

    private static void SkipCloud(ref Cursor reader, int version)
    {
        int start = reader.Position;
        if (reader.Count() == 0) return;
        reader.Skip(12);
        long width = Math.Abs((long)reader.Int()), height = Math.Abs((long)reader.Int()), depth = Math.Abs((long)reader.Int());
        if (version < 60)
        {
            long size = checked(width * height * depth * (version >= 55 ? 2 : 1));
            if (size > reader.Remaining) { reader.Position = start; return; }
            reader.Skip((int)size);
        }
        reader.Skip(checked(reader.Count() * 6));
        int distance = reader.Count(), ambientOne = reader.Count(), ambientTwo = reader.Count();
        int extra = version >= 60 ? reader.Count() : 0;
        reader.Skip(checked(distance + ambientOne + ambientTwo + extra + 12));
        if (version >= 57) return;
        if (version >= 55)
        {
            reader.Skip(12);
            int metadata = reader.Count(), vertices = reader.Count(), indices = reader.Count();
            reader.Skip(checked(metadata + vertices + indices + 1));
        }
        else
        {
            int vertices = reader.Count(), indices = reader.Count();
            reader.Skip(checked(vertices * 16 + indices * 2 + (version >= 54 ? 1 : 0)));
        }
    }

    private static void ReadGeo(ReadOnlySpan<byte> data, Geometry result, bool geoOnly, CancellationToken cancellation)
    {
        if (data.Length < 24) return;
        var reader = new Cursor(data);
        int indices = reader.Count(), vertices = reader.Count(), landPatches = reader.Count(), cloudPatches = reader.Count();
        reader.Skip(4);
        int compressed = vertices != 0 || !geoOnly ? reader.Count() : 0;
        var buffer = reader.Take(compressed);
        var indexData = reader.Take(indices);
        if (vertices == 0 || Decoder.Value is not { } decoder) return;
        byte[] vertexData = decoder.Decode(buffer, vertices, VertexStride, true);
        if (vertexData.Length == 0) return;
        int count = geoOnly ? landPatches : checked(landPatches + cloudPatches);
        var patches = new (int Index, int First, int Length, int Vertices)[count];
        for (int i = 0; i < patches.Length; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var patch = reader.Take(56);
            patches[i] = (checked((int)BinaryPrimitives.ReadUInt32LittleEndian(patch)),
                checked((int)BinaryPrimitives.ReadUInt32LittleEndian(patch[4..])),
                BinaryPrimitives.ReadUInt16LittleEndian(patch[12..]), patch[14]);
        }

        if (geoOnly)
        {
            for (int i = 0; i < vertices; i++) AddVertex(result, vertexData.AsSpan(i * VertexStride, VertexStride), false);
            foreach (var patch in patches)
            {
                var slice = indexData.Slice(patch.Index, patch.Length);
                for (int i = 0; i + 2 < slice.Length; i += 3)
                    result.Faces.Add([patch.First + slice[i], patch.First + slice[i + 1], patch.First + slice[i + 2]]);
            }
            return;
        }

        if (indices == 0) return;
        var map = new Dictionary<int, int>();
        foreach (var patch in patches)
            for (int i = patch.First; i < patch.First + patch.Vertices; i++)
                if (map.TryAdd(i, result.Vertices.Count))
                    AddVertex(result, vertexData.AsSpan(i * VertexStride, VertexStride), true);
        foreach (var patch in patches)
        {
            cancellation.ThrowIfCancellationRequested();
            if (patch.Index >= indexData.Length) continue;
            var slice = indexData.Slice(patch.Index, Math.Min(patch.Length, indexData.Length - patch.Index));
            for (int i = 0; i + 2 < slice.Length; i += 3)
                if (map.TryGetValue(patch.First + slice[i], out int a)
                    && map.TryGetValue(patch.First + slice[i + 1], out int b)
                    && map.TryGetValue(patch.First + slice[i + 2], out int c))
                    result.Faces.Add([a, c, b]);
        }
    }

    private static void AddIndexed(Geometry result, ReadOnlySpan<byte> vertices, ReadOnlySpan<byte> indices, int stride)
    {
        if (vertices.IsEmpty || indices.IsEmpty) return;
        int first = result.Vertices.Count;
        for (int i = 0; i < vertices.Length; i += stride) AddVertex(result, vertices.Slice(i, stride), true);
        for (int i = 0; i + 5 < indices.Length; i += 6)
            result.Faces.Add([first + BinaryPrimitives.ReadUInt16LittleEndian(indices[i..]),
                first + BinaryPrimitives.ReadUInt16LittleEndian(indices[(i + 4)..]),
                first + BinaryPrimitives.ReadUInt16LittleEndian(indices[(i + 2)..])]);
    }

    private static void AddVertex(Geometry result, ReadOnlySpan<byte> vertex, bool withMaterials)
    {
        result.Vertices.Add([-(double)BinaryPrimitives.ReadSingleLittleEndian(vertex),
            BinaryPrimitives.ReadSingleLittleEndian(vertex[4..]), -(double)BinaryPrimitives.ReadSingleLittleEndian(vertex[8..])]);
        if (!withMaterials) return;
        int total = 0, bestWeight = -1, material = -1;
        double r = 0, g = 0, b = 0;
        if (vertex.Length >= VertexStride)
            for (int i = 0; i < 4; i++)
            {
                byte id = vertex[16 + i];
                int weight = vertex[20 + i];
                if (weight > bestWeight) { material = id; bestWeight = weight; }
                var color = MaterialColors.GetValueOrDefault(id, DefaultColor);
                r += color.R * weight; g += color.G * weight; b += color.B * weight;
                total += weight;
            }
        var blended = total == 0 ? DefaultColor : (r / total, g / total, b / total);
        int brightness = vertex.Length < VertexStride ? 200 : Math.Max(vertex[24], Math.Max(vertex[25], vertex[26]));
        double ao = Math.Max(brightness / 255.0, .3);
        result.Colors.Add([blended.Item1 * ao, blended.Item2 * ao, blended.Item3 * ao]);
        result.Materials.Add(material);
    }

    private ref struct Cursor
    {
        private readonly ReadOnlySpan<byte> _data;
        internal Cursor(ReadOnlySpan<byte> data) => _data = data;
        internal int Position;
        internal int Remaining => _data.Length - Position;
        internal ReadOnlySpan<byte> Take(int count)
        {
            var slice = _data.Slice(Position, count);
            Position += count;
            return slice;
        }
        internal int Int() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
        internal int Count() => checked((int)BinaryPrimitives.ReadUInt32LittleEndian(Take(4)));
        internal void Skip(int count) => Take(count);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int DecodeBuffer([Out] byte[] destination, nuint count, nuint stride, byte[] source, nuint length);

    private sealed record Meshopt(DecodeBuffer Vertex, DecodeBuffer Index)
    {
        internal byte[] Decode(ReadOnlySpan<byte> source, int count, int stride, bool vertex)
        {
            if (count == 0 || source.IsEmpty) return [];
            var output = new byte[checked(count * stride)];
            return (vertex ? Vertex : Index)(output, (nuint)count, (nuint)stride, source.ToArray(), (nuint)source.Length) == 0
                ? output : [];
        }
    }

    private static Meshopt? LoadDecoder()
    {
        string name = OperatingSystem.IsWindows() ? "meshoptimizer.dll"
            : OperatingSystem.IsMacOS() ? "libmeshoptimizer.dylib" : "libmeshoptimizer.so";
        string path = Path.Combine(AppContext.BaseDirectory, "engine", "_meshopt", "lib", name);
        if (!NativeLibrary.TryLoad(path, out nint handle)) return null;
        if (NativeLibrary.TryGetExport(handle, "meshopt_decodeVertexBuffer", out nint vertex)
            && NativeLibrary.TryGetExport(handle, "meshopt_decodeIndexBuffer", out nint index))
            return new Meshopt(Marshal.GetDelegateForFunctionPointer<DecodeBuffer>(vertex),
                Marshal.GetDelegateForFunctionPointer<DecodeBuffer>(index));
        NativeLibrary.Free(handle);
        return null;
    }
}
