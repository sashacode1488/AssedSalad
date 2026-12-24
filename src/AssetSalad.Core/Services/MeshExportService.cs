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
    public Vector3[]? Normals { get; init; }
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
                if (TryDecodeCompressedMesh(meshField, out var compressedNoVd, out _))
                {
                    previewData = ToPreviewData(compressedNoVd!);
                    return true;
                }
                error = "Mesh has no m_VertexData.";
                return false;
            }

            int vertexCount = vertexData["m_VertexCount"].AsInt;
            if (vertexCount <= 0)
            {
                if (TryDecodeCompressedMesh(meshField, out var compressed, out _))
                {
                    previewData = ToPreviewData(compressed!);
                    return true;
                }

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

            ComputeStreamLayout(channels, vertexCount, vData.Length, out int[] streamStrides, out int[] streamBaseOffsets);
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

            var indexBufContainer = meshField["m_IndexBuffer"];
            var indexBufField = indexBufContainer.IsDummy ? AssetTypeValueField.DUMMY_FIELD : indexBufContainer["Array"];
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

            var subMeshesContainer = meshField["m_SubMeshes"];
            var subMeshes = subMeshesContainer.IsDummy ? AssetTypeValueField.DUMMY_FIELD : subMeshesContainer["Array"];
            if (!subMeshes.IsDummy && subMeshes.Children != null && subMeshes.Children.Count > 0)
            {
                subMeshCount = subMeshes.Children.Count;
                foreach (var sm in subMeshes.Children)
                {
                    subMeshStarts.Add(triIndices.Count);
                    int firstByte = sm["firstByte"].IsDummy ? 0 : sm["firstByte"].AsInt;
                    int indexCount = sm["indexCount"].IsDummy ? 0 : sm["indexCount"].AsInt;
                    int topology = sm["topology"].IsDummy
                        ? (!sm["isTriStrip"].IsDummy && sm["isTriStrip"].AsUInt != 0 ? 2 : 0)
                        : sm["topology"].AsInt;
                    int baseVertex = sm["baseVertex"].IsDummy ? 0 : sm["baseVertex"].AsInt;
                    AppendSubMeshTriangles(indexBytes, firstByte, indexCount, indexSize, is32Bit, baseVertex, vertexCount, topology, triIndices, flipWinding: true);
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
            Vector3[]? normals = ExtractNormals(channels, streamStrides, streamBaseOffsets, vData, vertexCount);

            previewData = new MeshPreviewData
            {
                Name = meshName,
                Vertices = verts,
                Normals = normals,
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
        var channels = new List<(byte stream, byte offset, byte format, byte dimension)>();
        var channelsContainer = vertexData["m_Channels"];
        if (!channelsContainer.IsDummy)
        {
            var channelsField = channelsContainer["Array"];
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
                return channels;
            }
        }

        // Legacy Unity 3.5.x m_Streams[4] layout (channelMask bitmask).
        var streamFields = new List<AssetTypeValueField>();
        var streamsArr = vertexData["m_Streams"];
        if (!streamsArr.IsDummy && !streamsArr["Array"].IsDummy && streamsArr["Array"].Children != null)
        {
            streamFields.AddRange(streamsArr["Array"].Children);
        }
        else
        {
            for (int i = 0; i < 4; i++)
            {
                var sf = vertexData[$"m_Streams[{i}]"];
                if (sf.IsDummy)
                    sf = vertexData[$"m_Streams_{i}_"];
                if (!sf.IsDummy)
                    streamFields.Add(sf);
            }
        }

        if (streamFields.Count == 0)
            return channels;

        // 6 standard channels: 0=Pos(f3), 1=Normal(f3), 2=Color(u8x4), 3=UV0(f2), 4=UV1(f2), 5=Tangent(f4)
        var result = new (byte stream, byte offset, byte format, byte dimension)[6];
        byte[] sizes = { 12, 12, 4, 8, 8, 16 };
        byte[] formats = { 0, 0, 2, 0, 0, 0 }; // 0=Float32, 2=UNorm8
        byte[] dims = { 3, 3, 4, 2, 2, 4 };

        for (byte s = 0; s < streamFields.Count; s++)
        {
            var sf = streamFields[s];
            uint mask = sf["channelMask"].IsDummy ? 0 : sf["channelMask"].AsUInt;
            if (mask == 0) continue;

            byte offset = 0;
            for (int bit = 0; bit < 6; bit++)
            {
                if ((mask & (1u << bit)) != 0)
                {
                    result[bit] = (s, offset, formats[bit], dims[bit]);
                    offset += sizes[bit];
                }
            }
        }

        channels.AddRange(result);
        return channels;
    }

    private static void ComputeStreamLayout(
        List<(byte stream, byte offset, byte format, byte dimension)> channels,
        int vertexCount,
        int dataLength,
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

        // Unity 2017+ aligns multi-stream vertex buffers to 16 bytes; older Unity uses 4 bytes.
        // Try 16-byte alignment first and fall back to 4-byte alignment if the buffer is shorter.
        streamBaseOffsets = ComputeOffsetsWithAlignment(streamStrides, vertexCount, alignment: 16);
        int needed = maxStream >= 0 ? streamBaseOffsets[maxStream] + streamStrides[maxStream] * vertexCount : 0;
        if (maxStream > 0 && needed > dataLength)
            streamBaseOffsets = ComputeOffsetsWithAlignment(streamStrides, vertexCount, alignment: 4);
    }

    private static int[] ComputeOffsetsWithAlignment(int[] streamStrides, int vertexCount, int alignment)
    {
        var offsets = new int[streamStrides.Length];
        int mask = alignment - 1;
        int running = 0;
        for (int s = 0; s < streamStrides.Length; s++)
        {
            offsets[s] = running;
            int streamSize = streamStrides[s] * vertexCount;
            if (streamSize > 0)
            {
                running += streamSize;
                if ((running & mask) != 0)
                    running = (running + mask) & ~mask;
            }
        }
        return offsets;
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
                if (TryDecodeCompressedMesh(meshField, out var compressedNoVd, out _))
                {
                    objContent = BuildObjFromGeometry(compressedNoVd!);
                    return true;
                }
                error = "Mesh has no m_VertexData.";
                return false;
            }

            int vertexCount = vertexData["m_VertexCount"].AsInt;
            if (vertexCount <= 0)
            {
                if (TryDecodeCompressedMesh(meshField, out var compressed, out _))
                {
                    objContent = BuildObjFromGeometry(compressed!);
                    return true;
                }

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

            if (channels.Count == 0)
            {
                error = "Mesh has no vertex channels.";
                return false;
            }

            // Compute stream strides and offsets (16-byte aligned with 4-byte fallback for legacy Unity)
            ComputeStreamLayout(channels, vertexCount, vData.Length, out int[] streamStrides, out int[] streamBaseOffsets);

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

            // Unity 2018+ has 14 channels (0=Pos, 1=Normal, 2=Tangent, 3=Color, 4=UV0, 5=UV1).
            // Unity 3.5-2017.x has < 14 channels (0=Pos, 1=Normal, 2=Color, 3=UV0, 4=UV1).
            int uvChannelIdx = ResolveUv0ChannelIndex(channels);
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
            var indexBufContainer = meshField["m_IndexBuffer"];
            var indexBufField = indexBufContainer.IsDummy ? AssetTypeValueField.DUMMY_FIELD : indexBufContainer["Array"];
            byte[] indexBytes = indexBufField.IsDummy ? Array.Empty<byte>() : (indexBufField.AsByteArray ?? Array.Empty<byte>());
            if (indexBytes.Length == 0)
            {
                error = "Mesh index buffer is empty.";
                return false;
            }

            bool is32Bit = !meshField["m_IndexFormat"].IsDummy && meshField["m_IndexFormat"].AsInt == 1;
            int indexSize = is32Bit ? 4 : 2;

            var subMeshesContainer = meshField["m_SubMeshes"];
            var subMeshes = subMeshesContainer.IsDummy ? AssetTypeValueField.DUMMY_FIELD : subMeshesContainer["Array"];
            if (!subMeshes.IsDummy && subMeshes.Children != null && subMeshes.Children.Count > 0)
            {
                int subIdx = 0;
                foreach (var sm in subMeshes.Children)
                {
                    sb.AppendLine($"g submesh_{subIdx++}");
                    int firstByte = sm["firstByte"].IsDummy ? 0 : sm["firstByte"].AsInt;
                    int indexCount = sm["indexCount"].IsDummy ? 0 : sm["indexCount"].AsInt;
                    int topology = sm["topology"].IsDummy
                        ? (!sm["isTriStrip"].IsDummy && sm["isTriStrip"].AsUInt != 0 ? 2 : 0)
                        : sm["topology"].AsInt;
                    int baseVertex = sm["baseVertex"].IsDummy ? 0 : sm["baseVertex"].AsInt;

                    var tris = new List<int>();
                    AppendSubMeshTriangles(indexBytes, firstByte, indexCount, indexSize, is32Bit, baseVertex, vertexCount, topology, tris, flipWinding: true);
                    for (int t = 0; t + 2 < tris.Count; t += 3)
                        sb.AppendLine(FormatFace(tris[t] + 1, tris[t + 1] + 1, tris[t + 2] + 1, hasUv, hasNormals));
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
                string fileName = Path.GetFileName(sourcePath);

                // First check inside the parent Unity3D bundle (e.g. data.unity3d / .bundle).
                if (doc.BundleInstance?.file is { BlockAndDirInfo.DirectoryInfos: { } dirInfos, DataReader: { } bundleReader } &&
                    bundleReader.BaseStream is { CanRead: true, CanSeek: true })
                {
                    foreach (var dirInfo in dirInfos)
                    {
                        if (!string.Equals(Path.GetFileName(dirInfo.Name), fileName, StringComparison.OrdinalIgnoreCase))
                            continue;

                        long readPos = dirInfo.Offset + (long)offset;
                        if (offset + size <= (ulong)dirInfo.DecompressedSize &&
                            readPos >= 0 && readPos + size <= bundleReader.BaseStream.Length)
                        {
                            lock (bundleReader)
                            {
                                long savedPos = bundleReader.Position;
                                try
                                {
                                    bundleReader.Position = readPos;
                                    byte[] buf = bundleReader.ReadBytes((int)size);
                                    if (buf.Length == size)
                                        return buf;
                                }
                                finally
                                {
                                    bundleReader.Position = savedPos;
                                }
                            }
                        }
                        break;
                    }
                }

                // Fallback: external .resS sibling file on disk.
                string? dir = Path.GetDirectoryName(doc.FilePath);
                string resPath = Path.Combine(dir ?? string.Empty, fileName);
                if (File.Exists(resPath))
                {
                    using var fs = new FileStream(resPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    if ((long)offset + size <= fs.Length)
                    {
                        fs.Seek((long)offset, SeekOrigin.Begin);
                        byte[] buf = new byte[size];
                        fs.ReadExactly(buf);
                        return buf;
                    }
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

    private static void AppendSubMeshTriangles(
        byte[] indexBytes,
        int firstByte,
        int indexCount,
        int indexSize,
        bool is32Bit,
        int baseVertex,
        int vertexCount,
        int topology,
        List<int> outTris,
        bool flipWinding)
    {
        if (topology == 0)
        {
            for (int t = 0; t + 2 < indexCount; t += 3)
            {
                int i0 = ReadIndex(indexBytes, firstByte + t * indexSize, is32Bit) + baseVertex;
                int i1 = ReadIndex(indexBytes, firstByte + (t + 1) * indexSize, is32Bit) + baseVertex;
                int i2 = ReadIndex(indexBytes, firstByte + (t + 2) * indexSize, is32Bit) + baseVertex;
                if ((uint)i0 < (uint)vertexCount && (uint)i1 < (uint)vertexCount && (uint)i2 < (uint)vertexCount)
                {
                    outTris.Add(i0);
                    outTris.Add(flipWinding ? i2 : i1);
                    outTris.Add(flipWinding ? i1 : i2);
                }
            }
        }
        else if (topology == 2) // TriangleStrip (common in Unity 3.5 / mobile builds)
        {
            for (int t = 0; t + 2 < indexCount; t++)
            {
                int a = ReadIndex(indexBytes, firstByte + t * indexSize, is32Bit) + baseVertex;
                int b = ReadIndex(indexBytes, firstByte + (t + 1) * indexSize, is32Bit) + baseVertex;
                int c = ReadIndex(indexBytes, firstByte + (t + 2) * indexSize, is32Bit) + baseVertex;
                if (a == b || b == c || a == c)
                    continue;
                if ((uint)a >= (uint)vertexCount || (uint)b >= (uint)vertexCount || (uint)c >= (uint)vertexCount)
                    continue;

                bool odd = (t & 1) == 1;
                int i0 = a;
                int i1 = odd ? c : b;
                int i2 = odd ? b : c;
                outTris.Add(i0);
                outTris.Add(flipWinding ? i2 : i1);
                outTris.Add(flipWinding ? i1 : i2);
            }
        }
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
                if (TryDecodeCompressedMesh(meshField, out geometry, out _))
                    return true;
                error = "Mesh has no m_VertexData.";
                return false;
            }

            int vertexCount = vertexData["m_VertexCount"].AsInt;
            if (vertexCount <= 0)
            {
                if (TryDecodeCompressedMesh(meshField, out geometry, out _))
                    return true;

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

            ComputeStreamLayout(channels, vertexCount, vData.Length, out int[] streamStrides, out int[] streamBaseOffsets);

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
            var indexBufContainer = meshField["m_IndexBuffer"];
            var indexBufField = indexBufContainer.IsDummy ? AssetTypeValueField.DUMMY_FIELD : indexBufContainer["Array"];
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

            var subMeshesContainer = meshField["m_SubMeshes"];
            var subMeshes = subMeshesContainer.IsDummy ? AssetTypeValueField.DUMMY_FIELD : subMeshesContainer["Array"];
            if (!subMeshes.IsDummy && subMeshes.Children != null && subMeshes.Children.Count > 0)
            {
                foreach (var sm in subMeshes.Children)
                {
                    int firstByte = sm["firstByte"].IsDummy ? 0 : sm["firstByte"].AsInt;
                    int indexCount = sm["indexCount"].IsDummy ? 0 : sm["indexCount"].AsInt;
                    int topology = sm["topology"].IsDummy
                        ? (!sm["isTriStrip"].IsDummy && sm["isTriStrip"].AsUInt != 0 ? 2 : 0)
                        : sm["topology"].AsInt;
                    int baseVertex = sm["baseVertex"].IsDummy ? 0 : sm["baseVertex"].AsInt;
                    var tris = new List<int>(indexCount);
                    AppendSubMeshTriangles(indexBytes, firstByte, indexCount, indexSize, is32Bit, baseVertex, vertexCount, topology, tris, flipWinding: true);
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

    private static int ResolveUv0ChannelIndex(List<(byte stream, byte offset, byte format, byte dimension)> channels)
    {
        if (channels.Count >= 14)
        {
            if (channels[4].dimension >= 2) return 4;
            return -1;
        }
        // Legacy Unity 3.5-2017.x layout: channel 3 is UV0, channel 4 is UV1 (lightmap).
        if (channels.Count > 3 && channels[3].dimension >= 2) return 3;
        if (channels.Count > 4 && channels[4].dimension >= 2) return 4;
        return -1;
    }

    private static Vector3[]? ExtractNormals(
        List<(byte stream, byte offset, byte format, byte dimension)> channels,
        int[] streamStrides,
        int[] streamBaseOffsets,
        byte[] vData,
        int vertexCount)
    {
        if (channels.Count <= 1 || channels[1].dimension < 3 || streamStrides[channels[1].stream] <= 0)
            return null;

        var nCh = channels[1];
        var normals = new Vector3[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            int off = streamBaseOffsets[nCh.stream] + i * streamStrides[nCh.stream] + nCh.offset;
            var n = new Vector3(
                -ReadComponent(vData, off, 0, nCh.format),
                ReadComponent(vData, off, 1, nCh.format),
                ReadComponent(vData, off, 2, nCh.format));
            float lenSq = n.LengthSquared();
            normals[i] = lenSq > 1e-10f ? n / MathF.Sqrt(lenSq) : Vector3.UnitY;
        }
        return normals;
    }

    private static Vector2[]? ExtractUv0(
        List<(byte stream, byte offset, byte format, byte dimension)> channels,
        int[] streamStrides,
        int[] streamBaseOffsets,
        byte[] vData,
        int vertexCount)
    {
        int uvChannelIdx = ResolveUv0ChannelIndex(channels);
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

    private static MeshPreviewData ToPreviewData(MeshFullGeometry geometry)
    {
        var allTris = new List<int>();
        var starts = new List<int>();
        foreach (var sm in geometry.SubMeshes)
        {
            starts.Add(allTris.Count);
            allTris.AddRange(sm.TriangleIndices);
        }

        return new MeshPreviewData
        {
            Name = geometry.Name,
            Vertices = geometry.Vertices,
            Normals = geometry.Normals,
            TriangleIndices = allTris.ToArray(),
            SubMeshTriangleStarts = starts.ToArray(),
            Uv0 = geometry.Uv0,
            SubMeshCount = Math.Max(1, geometry.SubMeshes.Count)
        };
    }

    private static string BuildObjFromGeometry(MeshFullGeometry geometry)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Exported by AssetSalad");
        sb.AppendLine($"o {geometry.Name}");

        foreach (var v in geometry.Vertices)
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "v {0:G9} {1:G9} {2:G9}", v.X, v.Y, v.Z));

        bool hasNormals = geometry.Normals != null && geometry.Normals.Length == geometry.Vertices.Length;
        if (hasNormals)
        {
            foreach (var n in geometry.Normals!)
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "vn {0:G9} {1:G9} {2:G9}", n.X, n.Y, n.Z));
        }

        bool hasUv = geometry.Uv0 != null && geometry.Uv0.Length == geometry.Vertices.Length;
        if (hasUv)
        {
            foreach (var uv in geometry.Uv0!)
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "vt {0:G9} {1:G9}", uv.X, uv.Y));
        }

        for (int s = 0; s < geometry.SubMeshes.Count; s++)
        {
            sb.AppendLine($"g submesh_{s}");
            var tris = geometry.SubMeshes[s].TriangleIndices;
            for (int t = 0; t + 2 < tris.Length; t += 3)
                sb.AppendLine(FormatFace(tris[t] + 1, tris[t + 1] + 1, tris[t + 2] + 1, hasUv, hasNormals));
        }

        return sb.ToString();
    }

    private static bool TryDecodeCompressedMesh(
        AssetTypeValueField meshField,
        out MeshFullGeometry? geometry,
        out string? error)
    {
        geometry = null;
        error = null;

        var compressed = meshField["m_CompressedMesh"];
        if (compressed.IsDummy)
        {
            error = "Mesh has no m_CompressedMesh.";
            return false;
        }

        float[] rawVerts = UnpackFloats(compressed["m_Vertices"]);
        int vertexCount = rawVerts.Length / 3;
        if (vertexCount <= 0)
        {
            error = "Compressed mesh has 0 vertices.";
            return false;
        }

        var vertices = new Vector3[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            vertices[i] = new Vector3(
                -rawVerts[i * 3],
                rawVerts[i * 3 + 1],
                rawVerts[i * 3 + 2]);
        }

        // Normals (x, y packed + sign bit for z)
        Vector3[]? normals = null;
        float[] rawNormals = UnpackFloats(compressed["m_Normals"]);
        int[] normalSigns = UnpackInts(compressed["m_NormalSigns"]);
        if (rawNormals.Length >= vertexCount * 2)
        {
            normals = new Vector3[vertexCount];
            for (int i = 0; i < vertexCount; i++)
            {
                float nx = rawNormals[i * 2];
                float ny = rawNormals[i * 2 + 1];
                float zSq = 1f - nx * nx - ny * ny;
                float nz = zSq > 0f ? MathF.Sqrt(zSq) : 0f;
                if (i < normalSigns.Length && normalSigns[i] == 0)
                    nz = -nz;
                normals[i] = new Vector3(-nx, ny, nz);
            }
        }

        // UV0
        Vector2[]? uv0 = null;
        float[] rawUvs = UnpackFloats(compressed["m_UV"]);
        if (rawUvs.Length >= vertexCount * 2)
        {
            int uv0Dim = 2;
            var uvInfoField = compressed["m_UVInfo"];
            if (!uvInfoField.IsDummy && uvInfoField.AsUInt != 0)
            {
                uint info0 = uvInfoField.AsUInt & 0xFu;
                if ((info0 & 0x4u) != 0)
                    uv0Dim = (int)(info0 & 0x3u) + 1;
            }

            if (uv0Dim >= 2 && rawUvs.Length >= vertexCount * uv0Dim)
            {
                uv0 = new Vector2[vertexCount];
                for (int i = 0; i < vertexCount; i++)
                {
                    uv0[i] = new Vector2(rawUvs[i * uv0Dim], rawUvs[i * uv0Dim + 1]);
                }
            }
        }

        // Bone weights (optional)
        BoneWeight4[]? boneWeights = null;
        int[] rawWeights = UnpackInts(compressed["m_Weights"]);
        int[] rawBoneIndices = UnpackInts(compressed["m_BoneIndices"]);
        if (rawWeights.Length > 0 && rawBoneIndices.Length == rawWeights.Length)
        {
            boneWeights = new BoneWeight4[vertexCount];
            int wPos = 0;
            for (int v = 0; v < vertexCount && wPos < rawWeights.Length; v++)
            {
                int[] bIdx = new int[4];
                float[] wVal = new float[4];
                int sum = 0;
                for (int j = 0; j < 4 && wPos < rawWeights.Length; j++)
                {
                    int w = rawWeights[wPos];
                    wVal[j] = w / 31f;
                    bIdx[j] = rawBoneIndices[wPos];
                    sum += w;
                    wPos++;
                    if (sum >= 31)
                        break;
                }
                boneWeights[v] = new BoneWeight4(bIdx[0], bIdx[1], bIdx[2], bIdx[3], wVal[0], wVal[1], wVal[2], wVal[3]);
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

        // Triangles: prefer unpacked m_Triangles if present, otherwise m_IndexBuffer
        int[]? allIndices = null;
        int[] compressedTris = UnpackInts(compressed["m_Triangles"]);
        bool is32Bit = !meshField["m_IndexFormat"].IsDummy && meshField["m_IndexFormat"].AsInt == 1;
        int indexSize = is32Bit ? 4 : 2;

        if (compressedTris.Length > 0)
        {
            allIndices = compressedTris;
        }
        else
        {
            var indexBufField = meshField["m_IndexBuffer"]["Array"];
            byte[] indexBytes = indexBufField.IsDummy ? Array.Empty<byte>() : (indexBufField.AsByteArray ?? Array.Empty<byte>());
            if (indexBytes.Length >= indexSize * 3)
            {
                int count = indexBytes.Length / indexSize;
                allIndices = new int[count];
                for (int i = 0; i < count; i++)
                    allIndices[i] = ReadIndex(indexBytes, i * indexSize, is32Bit);
            }
        }

        if (allIndices == null || allIndices.Length < 3)
        {
            error = "Compressed mesh has no triangle indices.";
            return false;
        }

        string meshName = meshField["m_Name"].IsDummy ? "Mesh" : (meshField["m_Name"].AsString ?? "Mesh");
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

                int firstIndex = firstByte / indexSize;
                var tris = new List<int>(indexCount);
                for (int t = 0; t + 2 < indexCount && firstIndex + t + 2 < allIndices.Length; t += 3)
                {
                    int i0 = allIndices[firstIndex + t] + baseVertex;
                    int i1 = allIndices[firstIndex + t + 1] + baseVertex;
                    int i2 = allIndices[firstIndex + t + 2] + baseVertex;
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
            var tris = new List<int>(allIndices.Length);
            for (int t = 0; t + 2 < allIndices.Length; t += 3)
            {
                int i0 = allIndices[t];
                int i1 = allIndices[t + 1];
                int i2 = allIndices[t + 2];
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

    private static float[] UnpackFloats(AssetTypeValueField field)
    {
        if (field.IsDummy) return Array.Empty<float>();
        uint numItems = field["m_NumItems"].AsUInt;
        byte bitSize = field["m_BitSize"].AsByte;
        if (numItems == 0 || bitSize == 0) return Array.Empty<float>();

        byte[] data = field["m_Data"]["Array"].IsDummy
            ? Array.Empty<byte>()
            : (field["m_Data"]["Array"].AsByteArray ?? Array.Empty<byte>());
        if (data.Length == 0) return Array.Empty<float>();

        float range = field["m_Range"].AsFloat;
        float start = field["m_Start"].AsFloat;
        double maxVal = (1UL << bitSize) - 1UL;
        if (maxVal <= 0) return Array.Empty<float>();
        double scale = range / maxVal;

        var result = new float[numItems];
        int bitPos = 0;
        int bytePos = 0;
        for (int i = 0; i < numItems; i++)
        {
            uint val = 0;
            int bits = 0;
            while (bits < bitSize)
            {
                if (bytePos >= data.Length) break;
                int bitsInByte = Math.Min(bitSize - bits, 8 - bitPos);
                uint mask = (uint)((1 << bitsInByte) - 1);
                val |= (uint)((data[bytePos] >> bitPos) & mask) << bits;
                bits += bitsInByte;
                bitPos += bitsInByte;
                if (bitPos == 8)
                {
                    bitPos = 0;
                    bytePos++;
                }
            }
            result[i] = (float)(val * scale + start);
        }
        return result;
    }

    private static int[] UnpackInts(AssetTypeValueField field)
    {
        if (field.IsDummy) return Array.Empty<int>();
        uint numItems = field["m_NumItems"].AsUInt;
        byte bitSize = field["m_BitSize"].AsByte;
        if (numItems == 0 || bitSize == 0) return Array.Empty<int>();

        byte[] data = field["m_Data"]["Array"].IsDummy
            ? Array.Empty<byte>()
            : (field["m_Data"]["Array"].AsByteArray ?? Array.Empty<byte>());
        if (data.Length == 0) return Array.Empty<int>();

        var result = new int[numItems];
        int bitPos = 0;
        int bytePos = 0;
        for (int i = 0; i < numItems; i++)
        {
            uint val = 0;
            int bits = 0;
            while (bits < bitSize)
            {
                if (bytePos >= data.Length) break;
                int bitsInByte = Math.Min(bitSize - bits, 8 - bitPos);
                uint mask = (uint)((1 << bitsInByte) - 1);
                val |= (uint)((data[bytePos] >> bitPos) & mask) << bits;
                bits += bitsInByte;
                bitPos += bitsInByte;
                if (bitPos == 8)
                {
                    bitPos = 0;
                    bytePos++;
                }
            }
            result[i] = (int)val;
        }
        return result;
    }
}
