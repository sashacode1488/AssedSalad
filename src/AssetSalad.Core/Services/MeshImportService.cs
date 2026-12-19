using System.Globalization;
using System.Numerics;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using AssetSalad.Core.Models;

namespace AssetSalad.Core.Services;

/// <summary>
/// Imports Wavefront .obj files back into Unity Mesh assets (single-stream Pos/Normal/UV0).
/// </summary>
public static class MeshImportService
{
    public static bool TryReplaceMeshFromObj(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long pathId,
        string objPath,
        out string? error)
    {
        error = null;
        if (!File.Exists(objPath))
        {
            error = "OBJ file not found.";
            return false;
        }

        var root = service.GetAssetBaseField(doc, pathId);
        if (root == null)
        {
            error = "Mesh has no TypeTree/ClassData schema.";
            return false;
        }

        var vertexData = root["m_VertexData"];
        if (vertexData.IsDummy)
        {
            error = "Mesh has no m_VertexData field.";
            return false;
        }

        try
        {
            if (!TryParseObj(objPath, out var positions, out var normals, out var uvs, out var indices, out error))
                return false;

            int vertCount = positions.Count;
            bool use32Bit = vertCount > 65535;
            const int stride = 32; // Position (12) + Normal (12) + UV0 (8)

            // Build interleaved vertex buffer (Stream 0)
            byte[] vData = new byte[vertCount * stride];
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);

            for (int i = 0; i < vertCount; i++)
            {
                int off = i * stride;
                var p = positions[i];
                var n = normals[i];
                var uv = uvs[i];

                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);

                WriteFloat(vData, off + 0, p.X);
                WriteFloat(vData, off + 4, p.Y);
                WriteFloat(vData, off + 8, p.Z);

                WriteFloat(vData, off + 12, n.X);
                WriteFloat(vData, off + 16, n.Y);
                WriteFloat(vData, off + 20, n.Z);

                WriteFloat(vData, off + 24, uv.X);
                WriteFloat(vData, off + 28, uv.Y);
            }

            // Build index buffer
            int indexSize = use32Bit ? 4 : 2;
            byte[] indexBytes = new byte[indices.Count * indexSize];
            for (int i = 0; i < indices.Count; i++)
            {
                int off = i * indexSize;
                if (use32Bit)
                    BitConverter.TryWriteBytes(indexBytes.AsSpan(off, 4), (uint)indices[i]);
                else
                    BitConverter.TryWriteBytes(indexBytes.AsSpan(off, 2), (ushort)indices[i]);
            }

            // Update m_VertexData
            vertexData["m_VertexCount"].AsInt = vertCount;
            var dataSizeField = vertexData["m_DataSize"];
            if (!dataSizeField.IsDummy)
                dataSizeField.AsByteArray = vData;
            else
            {
                error = "Unsupported m_VertexData layout (missing m_DataSize).";
                return false;
            }

            // Update m_Channels (reset all, configure Pos=0, Normal=1, UV0=4 or 3)
            var channelsArr = vertexData["m_Channels"]["Array"];
            if (!channelsArr.IsDummy && channelsArr.Children != null)
            {
                int uvSlot = channelsArr.Children.Count > 4 ? 4 : (channelsArr.Children.Count > 3 ? 3 : -1);
                for (int c = 0; c < channelsArr.Children.Count; c++)
                {
                    var ch = channelsArr.Children[c];
                    ch["stream"].AsByte = 0;
                    ch["offset"].AsByte = 0;
                    ch["format"].AsByte = 0;
                    ch["dimension"].AsByte = 0;
                }

                if (channelsArr.Children.Count > 0)
                {
                    var posCh = channelsArr.Children[0];
                    posCh["stream"].AsByte = 0;
                    posCh["offset"].AsByte = 0;
                    posCh["format"].AsByte = 0;
                    posCh["dimension"].AsByte = 3;
                }
                if (channelsArr.Children.Count > 1)
                {
                    var nrmCh = channelsArr.Children[1];
                    nrmCh["stream"].AsByte = 0;
                    nrmCh["offset"].AsByte = 12;
                    nrmCh["format"].AsByte = 0;
                    nrmCh["dimension"].AsByte = 3;
                }
                if (uvSlot >= 0)
                {
                    var uvCh = channelsArr.Children[uvSlot];
                    uvCh["stream"].AsByte = 0;
                    uvCh["offset"].AsByte = 24;
                    uvCh["format"].AsByte = 0;
                    uvCh["dimension"].AsByte = 2;
                }
            }

            // Update m_IndexFormat & m_IndexBuffer
            if (!root["m_IndexFormat"].IsDummy)
                root["m_IndexFormat"].AsInt = use32Bit ? 1 : 0;

            var indexBufField = root["m_IndexBuffer"]["Array"];
            if (indexBufField.IsDummy)
            {
                error = "Mesh has no m_IndexBuffer.";
                return false;
            }
            indexBufField.AsByteArray = indexBytes;

            // Update m_SubMeshes to a single submesh covering all indices
            var center = (min + max) * 0.5f;
            var extent = (max - min) * 0.5f;
            var subMeshesArr = root["m_SubMeshes"]["Array"];
            if (!subMeshesArr.IsDummy && subMeshesArr.Children != null)
            {
                if (subMeshesArr.Children.Count == 0)
                {
                    var newSm = ValueBuilder.DefaultValueFieldFromArrayTemplate(subMeshesArr);
                    if (newSm != null)
                        subMeshesArr.Children.Add(newSm);
                }
                if (subMeshesArr.Children.Count > 0)
                {
                    var sm = subMeshesArr.Children[0];
                    while (subMeshesArr.Children.Count > 1)
                        subMeshesArr.Children.RemoveAt(subMeshesArr.Children.Count - 1);
                    if (subMeshesArr.Value != null)
                        subMeshesArr.Value.AsArray = new AssetTypeArrayInfo { size = subMeshesArr.Children.Count };

                    if (!sm["firstByte"].IsDummy) sm["firstByte"].AsUInt = 0;
                    if (!sm["indexCount"].IsDummy) sm["indexCount"].AsUInt = (uint)indices.Count;
                    if (!sm["topology"].IsDummy) sm["topology"].AsInt = 0;
                    if (!sm["baseVertex"].IsDummy) sm["baseVertex"].AsUInt = 0;
                    if (!sm["firstVertex"].IsDummy) sm["firstVertex"].AsUInt = 0;
                    if (!sm["vertexCount"].IsDummy) sm["vertexCount"].AsUInt = (uint)vertCount;
                    WriteAABB(sm["localAABB"], center, extent);
                }
            }

            WriteAABB(root["m_LocalAABB"], center, extent);

            // Clear m_StreamData so Unity uses the embedded vertex buffer
            var streamData = root["m_StreamData"];
            if (!streamData.IsDummy)
            {
                if (!streamData["offset"].IsDummy) streamData["offset"].AsULong = 0;
                if (!streamData["size"].IsDummy) streamData["size"].AsUInt = 0;
                if (!streamData["path"].IsDummy) streamData["path"].AsString = string.Empty;
            }

            service.CommitBaseField(doc, pathId, root);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static bool TryParseObj(
        string objPath,
        out List<Vector3> outPositions,
        out List<Vector3> outNormals,
        out List<Vector2> outUvs,
        out List<int> outIndices,
        out string? error)
    {
        outPositions = new List<Vector3>();
        outNormals = new List<Vector3>();
        outUvs = new List<Vector2>();
        outIndices = new List<int>();
        error = null;

        var rawPos = new List<Vector3>();
        var rawUvs = new List<Vector2>();
        var rawNrm = new List<Vector3>();
        var vertCache = new Dictionary<(int V, int Vt, int Vn), int>();
        bool hasAnyNormal = false;

        foreach (string rawLine in File.ReadLines(objPath))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#')
                continue;

            int commentIdx = line.IndexOf('#');
            if (commentIdx >= 0)
                line = line[..commentIdx].Trim();

            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
                continue;

            switch (parts[0])
            {
                case "v" when parts.Length >= 4:
                    rawPos.Add(new Vector3(
                        -ParseFloat(parts[1]), // Mirror X back to Unity left-handed space
                        ParseFloat(parts[2]),
                        ParseFloat(parts[3])));
                    break;

                case "vt" when parts.Length >= 3:
                    rawUvs.Add(new Vector2(
                        ParseFloat(parts[1]),
                        ParseFloat(parts[2])));
                    break;

                case "vn" when parts.Length >= 4:
                    hasAnyNormal = true;
                    rawNrm.Add(Vector3.Normalize(new Vector3(
                        -ParseFloat(parts[1]),
                        ParseFloat(parts[2]),
                        ParseFloat(parts[3]))));
                    break;

                case "f" when parts.Length >= 4:
                {
                    var faceIdx = new int[parts.Length - 1];
                    for (int i = 1; i < parts.Length; i++)
                    {
                        var tokens = parts[i].Split('/');
                        int vIdx = ResolveObjIndex(tokens[0], rawPos.Count);
                        int vtIdx = tokens.Length > 1 && tokens[1].Length > 0 ? ResolveObjIndex(tokens[1], rawUvs.Count) : -1;
                        int vnIdx = tokens.Length > 2 && tokens[2].Length > 0 ? ResolveObjIndex(tokens[2], rawNrm.Count) : -1;

                        var key = (vIdx, vtIdx, vnIdx);
                        if (!vertCache.TryGetValue(key, out int finalIdx))
                        {
                            finalIdx = outPositions.Count;
                            vertCache[key] = finalIdx;
                            outPositions.Add((uint)vIdx < (uint)rawPos.Count ? rawPos[vIdx] : Vector3.Zero);
                            outUvs.Add((uint)vtIdx < (uint)rawUvs.Count ? rawUvs[vtIdx] : Vector2.Zero);
                            outNormals.Add((uint)vnIdx < (uint)rawNrm.Count ? rawNrm[vnIdx] : Vector3.UnitY);
                        }
                        faceIdx[i - 1] = finalIdx;
                    }

                    // Fan-triangulate polygon and swap winding (0, i+1, i) to match MeshExportService
                    for (int i = 1; i + 1 < faceIdx.Length; i++)
                    {
                        outIndices.Add(faceIdx[0]);
                        outIndices.Add(faceIdx[i + 1]);
                        outIndices.Add(faceIdx[i]);
                    }
                    break;
                }
            }
        }

        if (outPositions.Count == 0 || outIndices.Count < 3)
        {
            error = "OBJ file contains no valid mesh geometry (positions/faces).";
            return false;
        }

        if (!hasAnyNormal)
        {
            // Compute smooth vertex normals from faces
            var accum = new Vector3[outPositions.Count];
            for (int t = 0; t + 2 < outIndices.Count; t += 3)
            {
                int i0 = outIndices[t];
                int i1 = outIndices[t + 1];
                int i2 = outIndices[t + 2];
                var n = Vector3.Cross(outPositions[i1] - outPositions[i0], outPositions[i2] - outPositions[i0]);
                accum[i0] += n;
                accum[i1] += n;
                accum[i2] += n;
            }
            for (int i = 0; i < accum.Length; i++)
            {
                float len = accum[i].Length();
                outNormals[i] = len > 1e-6f ? accum[i] / len : Vector3.UnitY;
            }
        }

        return true;
    }

    private static int ResolveObjIndex(string token, int count)
    {
        if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx))
            return -1;
        return idx < 0 ? count + idx : idx - 1;
    }

    private static float ParseFloat(string s)
        => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : 0f;

    private static void WriteFloat(byte[] buffer, int offset, float value)
        => BitConverter.TryWriteBytes(buffer.AsSpan(offset, 4), value);

    private static void WriteAABB(AssetTypeValueField aabb, Vector3 center, Vector3 extent)
    {
        if (aabb.IsDummy) return;
        var c = aabb["m_Center"];
        if (!c.IsDummy)
        {
            c["x"].AsFloat = center.X;
            c["y"].AsFloat = center.Y;
            c["z"].AsFloat = center.Z;
        }
        var e = aabb["m_Extent"];
        if (!e.IsDummy)
        {
            e["x"].AsFloat = extent.X;
            e["y"].AsFloat = extent.Y;
            e["z"].AsFloat = extent.Z;
        }
    }
}
