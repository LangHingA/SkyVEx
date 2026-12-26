using System.Buffers.Binary;
using System.Text;

namespace SkyVEx.Desktop;

// Original Python mesh parser and C# adaptation: LANGHINGA (SkyVEx, MIT).
internal static class MeshParser
{
    internal const string BackendName = "mesh_parser_csharp";
    private const int MaxPayloadBytes = 512 * 1024 * 1024;

    internal readonly record struct Vertex(double X, double Y, double Z);
    internal readonly record struct Uv(double U, double V);
    internal readonly record struct Triangle(int A, int B, int C);
    internal readonly record struct BoneWeight(int BoneIndex, double Weight);
    internal sealed record Bone(string Name, long ParentIndex, float[] InverseBindMatrix);
    internal sealed record Model(Vertex[] Vertices, Uv[] Uvs, Triangle[] Faces,
        int Version, bool Animated, BoneWeight[][] BoneWeights, Bone[]? Skeleton);

    internal static Model Read(string path, bool includeRig = false)
    {
        var data = File.ReadAllBytes(path).AsSpan();
        if (data.Length < 0x58) throw new InvalidDataException(UiLanguage.Pick("模型文件头不完整", "Incomplete model header"));
        int version = I32(data, 0);
        if (version is < 0x17 or > 0x20) throw new InvalidDataException(UiLanguage.Pick($"不支持的模型格式版本：0x{version:X}", $"Unsupported model version: 0x{version:X}"));
        return version < 0x1e ? ReadLegacy(data, version) : ReadModern(data, version, includeRig);
    }

    private static Model ReadLegacy(ReadOnlySpan<byte> raw, int version)
    {
        int vertexCountOffset = 0x66, indexCountOffset = 0x6a, vertexStart = 0x92;
        if (version <= 0x19)
        {
            int flag = raw[..Math.Min(raw.Length, 256)].IndexOf((byte)1);
            if (flag < 0) throw new InvalidDataException(UiLanguage.Pick("未找到旧版模型顶点计数", "Legacy vertex count not found"));
            vertexCountOffset = flag + 45;
            indexCountOffset = 0x75;
            vertexStart = 0x9d;
        }

        int count = Count(raw, vertexCountOffset), indexCount = Count(raw, indexCountOffset);
        var positions = raw.Slice(vertexStart, checked(count * 16));
        var vertices = ReadVertices(positions, count);
        int uvStart = checked(vertexStart + count * 20);
        var uvs = new Uv[count];
        for (int i = 0; i < count; i++)
        {
            int offset = checked(uvStart + i * 16);
            if (offset > raw.Length - 8) break;
            uvs[i] = new Uv(F32(raw, offset), F32(raw, offset + 4));
        }
        int indexStart = checked(uvStart + count * 16);
        int faceCount = Math.Min(indexCount / 3, Math.Max(0, raw.Length - indexStart) / 12);
        var faces = faceCount == 0 ? [] : ReadFaces(raw.Slice(indexStart, faceCount * 12), faceCount, true);
        return new(vertices, uvs, faces, version, false, [], null);
    }

    private static Model ReadModern(ReadOnlySpan<byte> raw, int version, bool includeRig)
    {
        bool animated = raw[0x48] != 0;
        int header = version == 0x20 ? checked(0x4e + Count(raw, 0x4a) * 112) : 0x4a;
        bool compressed = I32(raw, header) != 0;
        int storedSize = I32(raw, header + 4), decodedSize = I32(raw, header + 8);
        if (storedSize <= 0 || decodedSize <= 0 || decodedSize > MaxPayloadBytes)
            throw new InvalidDataException(UiLanguage.Pick("模型压缩块大小无效", "Invalid compressed mesh block size"));
        var stored = raw.Slice(header + 12, storedSize);
        ReadOnlySpan<byte> data = compressed ? DecodeLz4(stored, decodedSize) : stored;

        int count = Count(data, 116), indexCount = Count(data, 120);
        bool index32 = U32(data, 124) != 0;
        int indexSize = index32 ? 4 : 2;
        int facesCount = indexCount / 3;
        bool hasNormals = data[148] != 0, hasSecondaryIndices = data[149] != 0;
        bool quantizedPositions = U32(data, 151) != 0, quantizedUvs = U32(data, 155) != 0;
        int cursor = 179;
        Vertex[] vertices = quantizedPositions ? [] : ReadVertices(Take(data, ref cursor, checked(count * 16)), count);
        if (hasNormals) cursor = checked(cursor + count * 4);
        Uv[] uvs = [];
        if (!quantizedUvs)
        {
            var coordinates = Take(data, ref cursor, checked(count * 16));
            uvs = new Uv[count];
            for (int i = 0, offset = 0; i < count; i++, offset += 16)
                uvs[i] = new Uv((double)BinaryPrimitives.ReadHalfLittleEndian(coordinates[offset..]),
                    (double)BinaryPrimitives.ReadHalfLittleEndian(coordinates[(offset + 2)..]));
        }
        BoneWeight[][] weights = [];
        if (animated)
        {
            var weightBytes = Take(data, ref cursor, checked(count * 8));
            if (includeRig) weights = ReadWeights(weightBytes, count);
        }

        var faces = ReadFaces(Take(data, ref cursor, checked(facesCount * 3 * indexSize)), facesCount, index32);
        if (hasSecondaryIndices) cursor = checked(cursor + indexCount * indexSize);
        if (U32(data, 128) > 0) cursor = checked(cursor + count * indexSize);
        if (U32(data, 132) > 0) cursor = checked(cursor + count * indexSize);
        cursor = checked(cursor + Count(data, 136) * indexSize + Count(data, 140) * 4
            + Count(data, 144) * (index32 ? 8 : 4) + facesCount * 4);

        if (quantizedPositions)
        {
            double minX = F32(data, 28), minY = F32(data, 32), minZ = F32(data, 36);
            double scaleX = F32(data, 40) - minX, scaleY = F32(data, 44) - minY, scaleZ = F32(data, 48) - minZ;
            var packedPositions = Take(data, ref cursor, checked(count * 4));
            vertices = new Vertex[count];
            for (int i = 0; i < count; i++)
            {
                uint packed = U32(packedPositions, i * 4);
                vertices[i] = new Vertex(
                    minX + ((packed >> 20) & 1023) / 1023d * scaleX,
                    minY + ((packed >> 10) & 1023) / 1023d * scaleY,
                    minZ + (packed & 1023) / 1023d * scaleZ);
            }
            cursor = checked(cursor + count);
        }
        if (quantizedUvs)
        {
            double minU = F32(data, 52), minV = F32(data, 56);
            double scaleU = F32(data, 84) - minU, scaleV = F32(data, 88) - minV;
            var packedUvs = Take(data, ref cursor, checked(count * 4));
            uvs = new Uv[count];
            for (int i = 0, p = 0; i < count; i++, p += 4)
                uvs[i] = new Uv(minU + ((packedUvs[p] << 8) | packedUvs[p + 2]) / 65535d * scaleU,
                    minV + ((packedUvs[p + 1] << 8) | packedUvs[p + 3]) / 65535d * scaleV);
        }
        var skeleton = animated && includeRig ? ReadSkeleton(raw[(header + 12 + storedSize)..]) : null;
        return new(vertices, uvs, faces, version, animated, weights, skeleton);
    }

    private static Vertex[] ReadVertices(ReadOnlySpan<byte> positions, int count)
    {
        var vertices = new Vertex[count];
        for (int i = 0, offset = 0; i < count; i++, offset += 16)
            vertices[i] = new Vertex(F32(positions, offset), F32(positions, offset + 4), F32(positions, offset + 8));
        return vertices;
    }

    private static Triangle[] ReadFaces(ReadOnlySpan<byte> indices, int count, bool index32)
    {
        var faces = new Triangle[count];
        if (index32)
            for (int i = 0, p = 0; i < count; i++, p += 12)
                faces[i] = new Triangle(I32(indices, p), I32(indices, p + 4), I32(indices, p + 8));
        else
            for (int i = 0, p = 0; i < count; i++, p += 6)
                faces[i] = new Triangle(U16(indices, p), U16(indices, p + 2), U16(indices, p + 4));
        return faces;
    }

    private static BoneWeight[][] ReadWeights(ReadOnlySpan<byte> bytes, int count)
    {
        var weights = new BoneWeight[count][];
        for (int i = 0, offset = 0; i < count; i++, offset += 8)
        {
            var entries = new List<BoneWeight>(4);
            for (int j = 0; j < 4; j++)
                if (bytes[offset + j] > 0 && bytes[offset + j + 4] > 0)
                    entries.Add(new BoneWeight(bytes[offset + j] - 1, bytes[offset + j + 4] / 255d));
            weights[i] = entries.ToArray();
        }
        return weights;
    }

    private static Bone[]? ReadSkeleton(ReadOnlySpan<byte> data)
    {
        if (data.Length < 85) return null;
        uint count = U32(data, 68);
        if (count > 1000 || data.Length < 85 + count * 132) return null;
        var bones = new Bone[count];
        for (int i = 0, offset = 85; i < bones.Length; i++, offset += 132)
        {
            var name = data.Slice(offset, 64);
            int end = name.IndexOf((byte)0);
            var matrix = new float[16];
            for (int j = 0; j < matrix.Length; j++) matrix[j] = F32(data, offset + 64 + j * 4);
            bones[i] = new Bone(Encoding.GetEncoding("us-ascii", EncoderFallback.ReplacementFallback,
                new DecoderReplacementFallback("\uFFFD")).GetString(end >= 0 ? name[..end] : name),
                (long)U32(data, offset + 128) - 1, matrix);
        }
        return bones;
    }

    internal static byte[] DecodeLz4(ReadOnlySpan<byte> source, int outputSize, bool requireExactSize = true)
    {
        var output = GC.AllocateUninitializedArray<byte>(outputSize);
        int input = 0, written = 0;
        while (input < source.Length)
        {
            byte token = source[input++];
            int literals = ReadLz4Length(source, ref input, token >> 4);
            Take(source, ref input, literals).CopyTo(output.AsSpan(written));
            written += literals;
            if (input == source.Length) break;

            int offset = U16(source, input);
            input += 2;
            if (offset == 0 || offset > written) throw new InvalidDataException(UiLanguage.Pick("LZ4 回溯偏移无效", "Invalid LZ4 back reference"));
            int length = checked(ReadLz4Length(source, ref input, token & 15) + 4);
            var target = output.AsSpan(written, length);
            int prefix = Math.Min(offset, length);
            output.AsSpan(written - offset, prefix).CopyTo(target);
            for (int copied = prefix; copied < length;)
            {
                int chunk = Math.Min(copied, length - copied);
                target[..chunk].CopyTo(target.Slice(copied, chunk));
                copied += chunk;
            }
            written += length;
        }
        if (written != outputSize)
        {
            if (requireExactSize) throw new InvalidDataException(UiLanguage.Pick("LZ4 解压大小不匹配", "LZ4 output size mismatch"));
            Array.Resize(ref output, written);
        }
        return output;
    }

    private static int ReadLz4Length(ReadOnlySpan<byte> source, ref int offset, int length)
    {
        if (length != 15) return length;
        byte extra;
        do { extra = source[offset++]; length = checked(length + extra); } while (extra == 255);
        return length;
    }

    private static ReadOnlySpan<byte> Take(ReadOnlySpan<byte> data, ref int offset, int length)
    {
        var block = data.Slice(offset, length);
        offset += length;
        return block;
    }

    private static int Count(ReadOnlySpan<byte> data, int offset) => checked((int)U32(data, offset));
    private static float F32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadSingleLittleEndian(data[offset..]);
    private static uint U32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);
    private static int I32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
    private static ushort U16(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
}
