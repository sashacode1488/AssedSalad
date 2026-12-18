using System.Globalization;
using System.Numerics;
using System.Text;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using AssetSalad.Core.Models;

namespace AssetSalad.Core.Services;

public sealed class MeshPreviewData
{
    public string Name { get; init; } = string.Empty;
    public Vector3[] Vertices { get; init; } = Array.Empty<Vector3>();
    public int[] TriangleIndices { get; init; } = Array.Empty<int>();
    public int[] SubMeshTriangleStarts { get; init; } = Array.Empty<int>();
    public Vector2[]? Uv0 { get; init; }
    public int SubMeshCount { get; init; }
}

public readonly record struct BoneWeight4(
    int B0, int B1, int B2, int B3,
    float W0, float W1, float W2, float W3);

public sealed class SubMeshData
{
    public int[] TriangleIndices { get; init; } = Array.Empty<int>();
}

public sealed class MeshFullGeometry
{
    public string Name { get; init; } = string.Empty;
    public Vector3[] Vertices { get; init; } = Array.Empty<Vector3>();
    public Vector3[]? Normals { get; init; }
    public Vector2[]? Uv0 { get; init; }
    public List<SubMeshData> SubMeshes { get; } = new();
    public BoneWeight4[]? BoneWeights { get; init; }
    public Matrix4x4[] BindPoses { get; init; } = Array.Empty<Matrix4x4>();
}

/// <summary>
/// Exports Unity Mesh assets to standard Wavefront .obj files and provides preview geometry.
/// </summary>
public static class MeshExportService
{
    public static bool TryExtractPreviewData(
        OpenAssetsDocument doc,
        AssetTypeValueField meshField,
        out MeshPreviewData? previewData,
        out string? error)
    {
        previewData = null;
        error = null;

        try
        {
            string meshName = meshField["m_Name"].IsDummy ? "Mesh" : (meshField["m_Name"].AsString ?? "Mesh");
            var vertexData = meshField["m_VertexData"];
            if (vertexData.IsDummy)
            {
                error = "Mesh has no m_VertexData.";
                return false;
            }

            int vertexCount = vertexData["m_VertexCount"].AsInt;
            if (vertexCount <= 0)
            {
                error = "Mesh has 0 vertices.";
                return false;
            }

            byte[] vData = GetVertexDataBytes(doc, meshField, vertexData);
            if (vData.Length == 0)
            {
                error = "Mesh vertex buffer is empty.";
                return false;
            }

            var channels = ReadChannels(vertexData);
            if (channels.Count == 0 || channels[0].dimension < 3)
            {
                error = "Mesh has no valid position channel.";
                return false;
            }

            ComputeStreamLayout(channels, vertexCount, out int[] streamStrides, out int[] streamBaseOffsets);
            var posCh = channels[0];
            var verts = new Vector3[vertexCount];
            for (int i = 0; i < vertexCount; i++)
            {
                int off = streamBaseOffsets[posCh.stream] + i * streamStrides[posCh.stream] + posCh.offset;
                verts[i] = new Vector3(
                    -ReadComponent(vData, off, 0, posCh.format),
                    ReadComponent(vData, off, 1, posCh.format),
                    ReadComponent(vData, off, 2, posCh.format));
            }

            var indexBufField = meshField["m_IndexBuffer"]["Array"];
            byte[] indexBytes = indexBufField.IsDummy ? Array.Empty<byte>() : (indexBufField.AsByteArray ?? Array.Empty<byte>());
            if (indexBytes.Length == 0)
            {
                error = "Mesh index buffer is empty.";
                return false;
            }

            bool is32Bit = !meshField["m_IndexFormat"].IsDummy && meshField["m_IndexFormat"].AsInt == 1;
            int indexSize = is32Bit ? 4 : 2;
            var triIndices = new List<int>();
            var subMeshStarts = new List<int>();
            int subMeshCount = 0;

            var subMeshes = meshField["m_SubMeshes"]["Array"];
            if (!subMeshes.IsDummy && subMeshes.Children != null && subMeshes.Children.Count > 0)
            {
                subMeshCount = subMeshes.Children.Count;
                foreach (var sm in subMeshes.Children)
                {
                    subMeshStarts.Add(triIndices.Count);
                    int firstByte = sm["firstByte"].AsInt;
                    int indexCount = sm["indexCount"].AsInt;
                    int topology = sm["topology"].IsDummy ? 0 : sm["topology"].AsInt;
                    int baseVertex = sm["baseVertex"].IsDummy ? 0 : sm["baseVertex"].AsInt;
                    if (topology != 0) continue;

                    for (int t = 0; t + 2 < indexCount; t += 3)
                    {
                        int i0 = ReadIndex(indexBytes, firstByte + t * indexSize, is32Bit) + baseVertex;
                        int i1 = ReadIndex(indexBytes, firstByte + (t + 1) * indexSize, is32Bit) + baseVertex;
                        int i2 = ReadIndex(indexBytes, firstByte + (t + 2) * indexSize, is32Bit) + baseVertex;
                        if ((uint)i0 < (uint)vertexCount && (uint)i1 < (uint)vertexCount && (uint)i2 < (uint)vertexCount)
                        {
                            triIndices.Add(i0);
                            triIndices.Add(i2);
                            triIndices.Add(i1);
                        }
                    }
                }
            }
            else
            {
                subMeshCount = 1;
                subMeshStarts.Add(0);
                int totalIndices = indexBytes.Length / indexSize;
                for (int t = 0; t + 2 < totalIndices; t += 3)
                {
                    int i0 = ReadIndex(indexBytes, t * indexSize, is32Bit);
                    int i1 = ReadIndex(indexBytes, (t + 1) * indexSize, is32Bit);
                    int i2 = ReadIndex(indexBytes, (t + 2) * indexSize, is32Bit);
                    if ((uint)i0 < (uint)vertexCount && (uint)i1 < (uint)vertexCount && (uint)i2 < (uint)vertexCount)
                    {
                        triIndices.Add(i0);
                        triIndices.Add(i2);
                        triIndices.Add(i1);
                    }
                }
            }

            Vector2[]? uv0 = ExtractUv0(channels, streamStrides, streamBaseOffsets, vData, vertexCount);

            previewData = new MeshPreviewData
            {
                Name = meshName,
                Vertices = verts,
                TriangleIndices = triIndices.ToArray(),
                SubMeshTriangleStarts = subMeshStarts.ToArray(),
                Uv0 = uv0,
                SubMeshCount = subMeshCount
            };
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static List<(byte stream, byte offset, byte format, byte dimension)> ReadChannels(AssetTypeValueField vertexData)
    {
        var channelsField = vertexData["m_Channels"]["Array"];
        var channels = new List<(byte stream, byte offset, byte format, byte dimension)>();
        if (!channelsField.IsDummy && channelsField.Children != null)
        {
            foreach (var ch in channelsField.Children)
            {
                channels.Add((
                    ch["stream"].AsByte,
                    ch["offset"].AsByte,
                    ch["format"].AsByte,
                    (byte)(ch["dimension"].AsByte & 0xF)
                ));
            }
        }
        return channels;
    }

    private static void ComputeStreamLayout(
        List<(byte stream, byte offset, byte format, byte dimension)> channels,
        int vertexCount,
        out int[] streamStrides,
        out int[] streamBaseOffsets)
    {
        int maxStream = channels.Max(c => c.stream);
        streamStrides = new int[maxStream + 1];
        foreach (var ch in channels)
        {
            if (ch.dimension == 0) continue;
            int end = ch.offset + ch.dimension * GetFormatSize(ch.format);
            if (end > streamStrides[ch.stream])
                streamStrides[ch.stream] = end;
        }

        streamBaseOffsets = new int[maxStream + 1];
        int running = 0;
        for (int s = 0; s <= maxStream; s++)
        {
            streamBaseOffsets[s] = running;
            running += streamStrides[s] * vertexCount;
            if ((running & 3) != 0)
                running = (running + 3) & ~3;
        }
    }

    public static bool TryExportObj(
        OpenAssetsDocument doc,
        AssetTypeValueField meshField,
        out string objContent,
        out string? error)
    {
        objContent = string.Empty;
        error = null;

        try
        {
            string meshName = meshField["m_Name"].IsDummy ? "Mesh" : (meshField["m_Name"].AsString ?? "Mesh");
            var vertexData = meshField["m_VertexData"];
            if (vertexData.IsDummy)
            {
                error = "Mesh has no m_VertexData.";
                return false;
            }

            int vertexCount = vertexData["m_VertexCount"].AsInt;
            if (vertexCount <= 0)
            {
                error = "Mesh has 0 vertices.";
                return false;
            }

            byte[] vData = GetVertexDataBytes(doc, meshField, vertexData);
            if (vData.Length == 0)
            {
                error = "Mesh vertex buffer is empty.";
                return false;
            }

            var channelsField = vertexData["m_Channels"]["Array"];
            var channels = new List<(byte stream, byte offset, byte format, byte dimension)>();
            if (!channelsField.IsDummy && channelsField.Children != null)
            {
                foreach (var ch in channelsField.Children)
                {
                    channels.Add((
                        ch["stream"].AsByte,
                        ch["offset"].AsByte,
                        ch["format"].AsByte,
                        (byte)(ch["dimension"].AsByte & 0xF)
                    ));
                }
            }

            if (channels.Count == 0)
            {
                error = "Mesh has no vertex channels.";
                return false;
            }

            // Compute stream strides and offsets
            int maxStream = channels.Max(c => c.stream);
            int[] streamStrides = new int[maxStream + 1];
            foreach (var ch in channels)
            {
                if (ch.dimension == 0) continue;
                int end = ch.offset + ch.dimension * GetFormatSize(ch.format);
                if (end > streamStrides[ch.stream])
                    streamStrides[ch.stream] = end;
            }

            int[] streamBaseOffsets = new int[maxStream + 1];
            int running = 0;
            for (int s = 0; s <= maxStream; s++)
            {
                streamBaseOffsets[s] = running;
                running += streamStrides[s] * vertexCount;
                // Align to 4 bytes between streams
                if ((running & 3) != 0)
                    running = (running + 3) & ~3;
            }

            var posCh = channels[0]; // Channel 0 = Position
            if (posCh.dimension < 3)
            {
                error = "Mesh position channel has fewer than 3 components.";
                return false;
            }

            var sb = new StringBuilder();
            sb.AppendLine($"# Exported by AssetSalad");
            sb.AppendLine($"o {meshName}");

            for (int i = 0; i < vertexCount; i++)
            {
                int off = streamBaseOffsets[posCh.stream] + i * streamStrides[posCh.stream] + posCh.offset;
                float x = ReadComponent(vData, off, 0, posCh.format);
                float y = ReadComponent(vData, off, 1, posCh.format);
                float z = ReadComponent(vData, off, 2, posCh.format);
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "v {0:G9} {1:G9} {2:G9}", -x, y, z));
            }

            // Normals (channel 1)
            bool hasNormals = channels.Count > 1 && channels[1].dimension >= 3 && streamStrides[channels[1].stream] > 0;
            if (hasNormals)
            {
                var nCh = channels[1];
                for (int i = 0; i < vertexCount; i++)
                {
                    int off = streamBaseOffsets[nCh.stream] + i * streamStrides[nCh.stream] + nCh.offset;
                    float nx = ReadComponent(vData, off, 0, nCh.format);
                    float ny = ReadComponent(vData, off, 1, nCh.format);
                    float nz = ReadComponent(vData, off, 2, nCh.format);
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "vn {0:G9} {1:G9} {2:G9}", -nx, ny, nz));
                }
            }

            // UV0 (channel 3 in Unity 2018+, or channel 4)
            int uvChannelIdx = channels.Count > 4 && channels[4].dimension >= 2 ? 4
                             : (channels.Count > 3 && channels[3].dimension >= 2 ? 3 : -1);
            bool hasUv = uvChannelIdx >= 0 && streamStrides[channels[uvChannelIdx].stream] > 0;
            if (hasUv)
            {
                var uvCh = channels[uvChannelIdx];
                for (int i = 0; i < vertexCount; i++)
                {
                    int off = streamBaseOffsets[uvCh.stream] + i * streamStrides[uvCh.stream] + uvCh.offset;
                    float u = ReadComponent(vData, off, 0, uvCh.format);
                    float v = ReadComponent(vData, off, 1, uvCh.format);
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "vt {0:G9} {1:G9}", u, v));
                }
            }

            // Indices
            var indexBufField = meshField["m_IndexBuffer"]["Array"];
            byte[] indexBytes = indexBufField.IsDummy ? Array.Empty<byte>() : (indexBufField.AsByteArray ?? Array.Empty<byte>());
            if (indexBytes.Length == 0)
            {
                error = "Mesh index buffer is empty.";
                return false;
            }

            bool is32Bit = !meshField["m_IndexFormat"].IsDummy && meshField["m_IndexFormat"].AsInt == 1;
            int indexSize = is32Bit ? 4 : 2;

            var subMeshes = meshField["m_SubMeshes"]["Array"];
            if (!subMeshes.IsDummy && subMeshes.Children != null && subMeshes.Children.Count > 0)
            {
                int subIdx = 0;
                foreach (var sm in subMeshes.Children)
                {
                    sb.AppendLine($"g submesh_{subIdx++}");
                    int firstByte = sm["firstByte"].AsInt;
                    int indexCount = sm["indexCount"].AsInt;
                    int topology = sm["topology"].IsDummy ? 0 : sm["topology"].AsInt;
                    int baseVertex = sm["baseVertex"].IsDummy ? 0 : sm["baseVertex"].AsInt;

                    if (topology != 0)
                        continue; // Only triangle list (topology 0)

                    for (int t = 0; t + 2 < indexCount; t += 3)
                    {
                        int i0 = ReadIndex(indexBytes, firstByte + t * indexSize, is32Bit) + baseVertex + 1;
                        int i1 = ReadIndex(indexBytes, firstByte + (t + 1) * indexSize, is32Bit) + baseVertex + 1;
                        int i2 = ReadIndex(indexBytes, firstByte + (t + 2) * indexSize, is32Bit) + baseVertex + 1;

                        // Flip winding for -x handedness conversion
                        sb.AppendLine(FormatFace(i0, i2, i1, hasUv, hasNormals));
                    }
                }
            }
            else
            {
                int totalIndices = indexBytes.Length / indexSize;
                for (int t = 0; t + 2 < totalIndices; t += 3)
                {
                    int i0 = ReadIndex(indexBytes, t * indexSize, is32Bit) + 1;
                    int i1 = ReadIndex(indexBytes, (t + 1) * indexSize, is32Bit) + 1;
                    int i2 = ReadIndex(indexBytes, (t + 2) * indexSize, is32Bit) + 1;
                    sb.AppendLine(FormatFace(i0, i2, i1, hasUv, hasNormals));
                }
            }

            objContent = sb.ToString();
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static byte[] GetVertexDataBytes(OpenAssetsDocument doc, AssetTypeValueField meshField, AssetTypeValueField vertexData)
    {
        var dataSizeField = vertexData["m_DataSize"];
        if (!dataSizeField.IsDummy && dataSizeField.AsByteArray is { Length: > 0 } inlineBytes)
            return inlineBytes;

        var streamData = meshField["m_StreamData"];
        if (!streamData.IsDummy)
        {
            string sourcePath = streamData["path"].AsString ?? string.Empty;
            ulong offset = streamData["offset"].AsULong;
            uint size = streamData["size"].AsUInt;
            if (!string.IsNullOrEmpty(sourcePath) && size > 0)
            {
                string? dir = Path.GetDirectoryName(doc.FilePath);
                string resPath = Path.Combine(dir ?? string.Empty, Path.GetFileName(sourcePath));
                if (File.Exists(resPath))
                {
                    using var fs = File.OpenRead(resPath);
                    fs.Seek((long)offset, SeekOrigin.Begin);
                    byte[] buf = new byte[size];
                    int read = fs.Read(buf, 0, (int)size);
                    if (read == size)
                        return buf;
                }
            }
        }

        return Array.Empty<byte>();
    }

    private static int GetFormatSize(byte format) => format switch
    {
        0 => 4, // Float
        1 => 2, // Float16
        2 => 1, // UNorm8
        3 => 1, // SNorm8
        4 => 2, // UNorm16
        5 => 2, // SNorm16
        6 => 1, // UInt8
        7 => 1, // SInt8
        8 => 2, // UInt16
        9 => 2, // SInt16
        10 => 4, // UInt32
        11 => 4, // SInt32
        _ => 4
    };

    private static float ReadComponent(byte[] data, int baseOffset, int compIndex, byte format)
    {
        int size = GetFormatSize(format);
        int off = baseOffset + compIndex * size;
        if (off < 0 || off + size > data.Length)
            return 0f;

        return format switch
        {
            0 => BitConverter.ToSingle(data, off),
            1 => (float)BitConverter.ToHalf(data, off),
            2 => data[off] / 255f,
            3 => (sbyte)data[off] / 127f,
            4 => BitConverter.ToUInt16(data, off) / 65535f,
            5 => BitConverter.ToInt16(data, off) / 32767f,
            _ => BitConverter.ToSingle(data, off)
        };
    }

    private static int ReadIndex(byte[] data, int offset, bool is32Bit)
    {
        if (offset < 0 || offset + (is32Bit ? 4 : 2) > data.Length)
            return 0;
        return is32Bit ? (int)BitConverter.ToUInt32(data, offset) : BitConverter.ToUInt16(data, offset);
    }

    public static bool TryExtractFullGeometry(
        OpenAssetsDocument doc,
        AssetTypeValueField meshField,
        out MeshFullGeometry? geometry,
        out string? error)
    {
        geometry = null;
        error = null;

        try
        {
            string meshName = meshField["m_Name"].IsDummy ? "Mesh" : (meshField["m_Name"].AsString ?? "Mesh");
            var vertexData = meshField["m_VertexData"];
            if (vertexData.IsDummy)
            {
                error = "Mesh has no m_VertexData.";
                return false;
            }

            int vertexCount = vertexData["m_VertexCount"].AsInt;
            if (vertexCount <= 0)
            {
                error = "Mesh has 0 vertices.";
                return false;
            }

            byte[] vData = GetVertexDataBytes(doc, meshField, vertexData);
            if (vData.Length == 0)
            {
                error = "Mesh vertex buffer is empty.";
                return false;
            }

            var channels = ReadChannels(vertexData);
            if (channels.Count == 0 || channels[0].dimension < 3)
            {
                error = "Mesh has no valid position channel.";
                return false;
            }

            ComputeStreamLayout(channels, vertexCount, out int[] streamStrides, out int[] streamBaseOffsets);

            var posCh = channels[0];
            var vertices = new Vector3[vertexCount];
            for (int i = 0; i < vertexCount; i++)
            {
                int off = streamBaseOffsets[posCh.stream] + i * streamStrides[posCh.stream] + posCh.offset;
                vertices[i] = new Vector3(
                    -ReadComponent(vData, off, 0, posCh.format),
                    ReadComponent(vData, off, 1, posCh.format),
                    ReadComponent(vData, off, 2, posCh.format));
            }

            Vector3[]? normals = null;
            if (channels.Count > 1 && channels[1].dimension >= 3 && streamStrides[channels[1].stream] > 0)
            {
                var nCh = channels[1];
                normals = new Vector3[vertexCount];
                for (int i = 0; i < vertexCount; i++)
                {
                    int off = streamBaseOffsets[nCh.stream] + i * streamStrides[nCh.stream] + nCh.offset;
                    normals[i] = new Vector3(
                        -ReadComponent(vData, off, 0, nCh.format),
                        ReadComponent(vData, off, 1, nCh.format),
                        ReadComponent(vData, off, 2, nCh.format));
                }
            }

            Vector2[]? uv0 = ExtractUv0(channels, streamStrides, streamBaseOffsets, vData, vertexCount);

            // Bone weights (channels 12 & 13 in Unity 2018.2+, or legacy m_Skin)
            BoneWeight4[]? boneWeights = null;
            if (channels.Count > 13 &&
                channels[12].dimension >= 4 && streamStrides[channels[12].stream] > 0 &&
                channels[13].dimension >= 4 && streamStrides[channels[13].stream] > 0)
            {
                var wCh = channels[12];
                var bCh = channels[13];
                boneWeights = new BoneWeight4[vertexCount];
                for (int i = 0; i < vertexCount; i++)
                {
                    int wOff = streamBaseOffsets[wCh.stream] + i * streamStrides[wCh.stream] + wCh.offset;
                    int bOff = streamBaseOffsets[bCh.stream] + i * streamStrides[bCh.stream] + bCh.offset;
                    boneWeights[i] = new BoneWeight4(
                        ReadIntComponent(vData, bOff, 0, bCh.format),
                        ReadIntComponent(vData, bOff, 1, bCh.format),
                        ReadIntComponent(vData, bOff, 2, bCh.format),
                        ReadIntComponent(vData, bOff, 3, bCh.format),
                        ReadComponent(vData, wOff, 0, wCh.format),
                        ReadComponent(vData, wOff, 1, wCh.format),
                        ReadComponent(vData, wOff, 2, wCh.format),
                        ReadComponent(vData, wOff, 3, wCh.format));
                }
            }
            else if (!meshField["m_Skin"].IsDummy)
            {
                var skinArr = meshField["m_Skin"]["Array"];
                if (!skinArr.IsDummy && skinArr.Children != null && skinArr.Children.Count == vertexCount)
                {
                    boneWeights = new BoneWeight4[vertexCount];
                    for (int i = 0; i < vertexCount; i++)
                    {
                        var sw = skinArr.Children[i];
                        boneWeights[i] = new BoneWeight4(
                            sw["boneIndex[0]"].AsInt,
                            sw["boneIndex[1]"].AsInt,
                            sw["boneIndex[2]"].AsInt,
                            sw["boneIndex[3]"].AsInt,
                            sw["weight[0]"].AsFloat,
                            sw["weight[1]"].AsFloat,
                            sw["weight[2]"].AsFloat,
                            sw["weight[3]"].AsFloat);
                    }
                }
            }

            // BindPoses
            var bindPoseList = new List<Matrix4x4>();
            if (!meshField["m_BindPose"].IsDummy)
            {
                var bpArr = meshField["m_BindPose"]["Array"];
                if (!bpArr.IsDummy && bpArr.Children != null)
                {
                    foreach (var bp in bpArr.Children)
                    {
                        bindPoseList.Add(new Matrix4x4(
                            bp["e00"].AsFloat, bp["e01"].AsFloat, bp["e02"].AsFloat, bp["e03"].AsFloat,
                            bp["e10"].AsFloat, bp["e11"].AsFloat, bp["e12"].AsFloat, bp["e13"].AsFloat,
                            bp["e20"].AsFloat, bp["e21"].AsFloat, bp["e22"].AsFloat, bp["e23"].AsFloat,
                            bp["e30"].AsFloat, bp["e31"].AsFloat, bp["e32"].AsFloat, bp["e33"].AsFloat));
                    }
                }
            }

            // Indices / SubMeshes
            var indexBufField = meshField["m_IndexBuffer"]["Array"];
            byte[] indexBytes = indexBufField.IsDummy ? Array.Empty<byte>() : (indexBufField.AsByteArray ?? Array.Empty<byte>());
            if (indexBytes.Length == 0)
            {
                error = "Mesh index buffer is empty.";
                return false;
            }

            bool is32Bit = !meshField["m_IndexFormat"].IsDummy && meshField["m_IndexFormat"].AsInt == 1;
            int indexSize = is32Bit ? 4 : 2;

            var result = new MeshFullGeometry
            {
                Name = meshName,
                Vertices = vertices,
                Normals = normals,
                Uv0 = uv0,
                BoneWeights = boneWeights,
                BindPoses = bindPoseList.ToArray()
            };

            var subMeshes = meshField["m_SubMeshes"]["Array"];
            if (!subMeshes.IsDummy && subMeshes.Children != null && subMeshes.Children.Count > 0)
            {
                foreach (var sm in subMeshes.Children)
                {
                    int firstByte = sm["firstByte"].AsInt;
                    int indexCount = sm["indexCount"].AsInt;
                    int topology = sm["topology"].IsDummy ? 0 : sm["topology"].AsInt;
                    int baseVertex = sm["baseVertex"].IsDummy ? 0 : sm["baseVertex"].AsInt;
                    if (topology != 0)
                    {
                        result.SubMeshes.Add(new SubMeshData());
                        continue;
                    }

                    var tris = new List<int>(indexCount);
                    for (int t = 0; t + 2 < indexCount; t += 3)
                    {
                        int i0 = ReadIndex(indexBytes, firstByte + t * indexSize, is32Bit) + baseVertex;
                        int i1 = ReadIndex(indexBytes, firstByte + (t + 1) * indexSize, is32Bit) + baseVertex;
                        int i2 = ReadIndex(indexBytes, firstByte + (t + 2) * indexSize, is32Bit) + baseVertex;
                        if ((uint)i0 < (uint)vertexCount && (uint)i1 < (uint)vertexCount && (uint)i2 < (uint)vertexCount)
                        {
                            tris.Add(i0);
                            tris.Add(i2);
                            tris.Add(i1);
                        }
                    }
                    result.SubMeshes.Add(new SubMeshData { TriangleIndices = tris.ToArray() });
                }
            }
            else
            {
                int totalIndices = indexBytes.Length / indexSize;
                var tris = new List<int>(totalIndices);
                for (int t = 0; t + 2 < totalIndices; t += 3)
                {
                    int i0 = ReadIndex(indexBytes, t * indexSize, is32Bit);
                    int i1 = ReadIndex(indexBytes, (t + 1) * indexSize, is32Bit);
                    int i2 = ReadIndex(indexBytes, (t + 2) * indexSize, is32Bit);
                    if ((uint)i0 < (uint)vertexCount && (uint)i1 < (uint)vertexCount && (uint)i2 < (uint)vertexCount)
                    {
                        tris.Add(i0);
                        tris.Add(i2);
                        tris.Add(i1);
                    }
                }
                result.SubMeshes.Add(new SubMeshData { TriangleIndices = tris.ToArray() });
            }

            geometry = result;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static int ReadIntComponent(byte[] data, int baseOffset, int compIndex, byte format)
    {
        int size = GetFormatSize(format);
        int off = baseOffset + compIndex * size;
        if (off < 0 || off + size > data.Length)
            return 0;

        return format switch
        {
            6 => data[off],
            7 => (sbyte)data[off],
            8 => BitConverter.ToUInt16(data, off),
            9 => BitConverter.ToInt16(data, off),
            10 => (int)BitConverter.ToUInt32(data, off),
            11 => BitConverter.ToInt32(data, off),
            _ => (int)BitConverter.ToUInt32(data, off)
        };
    }

    private static Vector2[]? ExtractUv0(
        List<(byte stream, byte offset, byte format, byte dimension)> channels,
        int[] streamStrides,
        int[] streamBaseOffsets,
        byte[] vData,
        int vertexCount)
    {
        int uvChannelIdx = channels.Count > 4 && channels[4].dimension >= 2 ? 4
                         : (channels.Count > 3 && channels[3].dimension >= 2 ? 3 : -1);
        if (uvChannelIdx < 0 || streamStrides[channels[uvChannelIdx].stream] <= 0)
            return null;

        var uvCh = channels[uvChannelIdx];
        var uv0 = new Vector2[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            int off = streamBaseOffsets[uvCh.stream] + i * streamStrides[uvCh.stream] + uvCh.offset;
            uv0[i] = new Vector2(
                ReadComponent(vData, off, 0, uvCh.format),
                ReadComponent(vData, off, 1, uvCh.format));
        }
        return uv0;
    }

    private static string FormatFace(int a, int b, int c, bool hasUv, bool hasNormals)
    {
        if (hasUv && hasNormals)
            return $"f {a}/{a}/{a} {b}/{b}/{b} {c}/{c}/{c}";
        if (hasUv)
            return $"f {a}/{a} {b}/{b} {c}/{c}";
        if (hasNormals)
            return $"f {a}//{a} {b}//{b} {c}//{c}";
        return $"f {a} {b} {c}";
    }
}
