using System.Numerics;
using AssetsTools.NET;
using AssetSalad.Core.Models;

namespace AssetSalad.Core.Services;

public sealed class FbxExportResult
{
    public int NodesExported { get; set; }
    public int MeshesExported { get; set; }
    public int MaterialsExported { get; set; }
    public int TexturesExported { get; set; }
    public int BonesExported { get; set; }
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// Exports a Unity GameObject hierarchy (Transforms, Meshes, SkinnedMeshRenderers,
/// Bones, Materials, and Textures) to an FBX 7.4 Binary (.fbx) file.
/// </summary>
public static class FbxExportService
{
    private const string ObjSep = "\x00\x01";

    private sealed class SceneNode
    {
        public long TransformPathId { get; init; }
        public long GameObjectPathId { get; init; }
        public long ParentTransformPathId { get; set; }
        public string Name { get; set; } = string.Empty;
        public Vector3 LocalPos { get; set; }
        public Quaternion LocalRot { get; set; } = Quaternion.Identity;
        public Vector3 LocalScale { get; set; } = Vector3.One;
        public bool IsBone { get; set; }

        public long MeshPathId { get; set; }
        public List<long> MaterialPathIds { get; } = new();
        public List<long> BoneTransformPathIds { get; } = new();

        public long FbxModelId { get; set; }
        public long FbxNodeAttrId { get; set; }
        public Matrix4x4 WorldFbxMatrix { get; set; } = Matrix4x4.Identity;
    }

    public static bool ExportGameObjectToFbx(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long gameObjectPathId,
        string outputFbxPath,
        out FbxExportResult result,
        out string? error)
    {
        result = new FbxExportResult();
        error = null;

        try
        {
            long rootTransformId = FindTransformForGameObject(service, doc, gameObjectPathId);
            if (rootTransformId == 0)
            {
                error = $"GameObject #{gameObjectPathId} has no Transform/RectTransform component.";
                return false;
            }

            var nodesByTransform = new Dictionary<long, SceneNode>();
            var orderedNodes = new List<SceneNode>();
            CollectHierarchyRecursive(service, doc, rootTransformId, parentTransformId: 0, nodesByTransform, orderedNodes);

            // Ensure every bone referenced by SkinnedMeshRenderers exists in nodesByTransform (walking up m_Father if outside root)
            var extraBoneIds = orderedNodes.SelectMany(n => n.BoneTransformPathIds).Distinct().ToList();
            foreach (long boneTrId in extraBoneIds)
            {
                EnsureBoneAndAncestors(service, doc, boneTrId, rootTransformId, nodesByTransform, orderedNodes);
            }

            if (orderedNodes.Count == 0)
            {
                error = "No scene nodes found to export.";
                return false;
            }

            // Assign unique FBX IDs
            long nextId = 1_000_001L;
            long NextId() => nextId++;

            foreach (var node in orderedNodes)
            {
                node.FbxModelId = NextId();
                if (node.IsBone)
                    node.FbxNodeAttrId = NextId();
            }

            // Compute world transforms for Cluster.Transform calculation
            ComputeWorldFbxMatrices(orderedNodes, nodesByTransform);

            string outputDir = Path.GetDirectoryName(Path.GetFullPath(outputFbxPath)) ?? ".";
            Directory.CreateDirectory(outputDir);
            string texOutputDir = Path.Combine(outputDir, "Textures");

            var objectsNode = new FbxNode("Objects") { ForceSentinel = true };
            var connectionsNode = new FbxNode("Connections") { ForceSentinel = true };

            // Track shared FBX assets across nodes (materials & textures)
            var fbxMaterialIds = new Dictionary<long, long>();
            var fbxTextureMap = new Dictionary<long, (long TexId, long VideoId, string RelPath, string AbsPath)>();

            int geomCount = 0;
            int matCount = 0;
            int texCount = 0;
            int videoCount = 0;
            int attrCount = 0;
            int deformerCount = 0;

            // 1. Emit Model & Bone NodeAttribute nodes + Hierarchy connections
            foreach (var node in orderedNodes)
            {
                bool hasMesh = node.MeshPathId != 0;
                string subType = node.IsBone ? "LimbNode" : (hasMesh ? "Mesh" : "Null");

                var modelNode = objectsNode.Child("Model", node.FbxModelId, $"{node.Name}{ObjSep}Model", subType);
                modelNode.Child("Version", 232);

                Vector3 posFbx = new(-node.LocalPos.X, node.LocalPos.Y, node.LocalPos.Z);
                Vector3 rotDeg = QuaternionUnityToFbxEulerDegrees(node.LocalRot);
                Vector3 sclFbx = node.LocalScale;

                modelNode.AddP70("RotationActive", "bool", "", "", 1);
                modelNode.AddP70("InheritType", "enum", "", "", 1);
                modelNode.AddP70("ScalingMax", "Vector3D", "Vector", "", 0.0, 0.0, 0.0);
                modelNode.AddP70("DefaultAttributeIndex", "int", "Integer", "", 0);
                modelNode.AddP70("Lcl Translation", "Lcl Translation", "", "A", (double)posFbx.X, (double)posFbx.Y, (double)posFbx.Z);
                modelNode.AddP70("Lcl Rotation", "Lcl Rotation", "", "A", (double)rotDeg.X, (double)rotDeg.Y, (double)rotDeg.Z);
                modelNode.AddP70("Lcl Scaling", "Lcl Scaling", "", "A", (double)sclFbx.X, (double)sclFbx.Y, (double)sclFbx.Z);
                modelNode.Child("Shading", true);
                modelNode.Child("Culling", "CullingOff");

                long parentFbxId = node.ParentTransformPathId != 0 && nodesByTransform.TryGetValue(node.ParentTransformPathId, out var pNode)
                    ? pNode.FbxModelId
                    : 0L;
                connectionsNode.Child("C", "OO", node.FbxModelId, parentFbxId);
                result.NodesExported++;

                if (node.IsBone)
                {
                    var attrNode = objectsNode.Child("NodeAttribute", node.FbxNodeAttrId, $"{ObjSep}NodeAttribute", "LimbNode");
                    attrNode.AddP70("TypeFlags", "KString", "", "", "Skeleton");
                    connectionsNode.Child("C", "OO", node.FbxNodeAttrId, node.FbxModelId);
                    attrCount++;
                    result.BonesExported++;
                }
            }

            // 2. Emit Geometry, Materials, Textures, and Skin Deformers
            foreach (var node in orderedNodes)
            {
                if (node.MeshPathId == 0)
                    continue;

                var meshField = service.GetAssetBaseField(doc, node.MeshPathId);
                string? meshErr = null;
                if (meshField == null || !MeshExportService.TryExtractFullGeometry(doc, meshField, out var geom, out meshErr) || geom == null)
                {
                    result.Warnings.Add($"Mesh #{node.MeshPathId} on '{node.Name}': {meshErr ?? "cannot read"}");
                    continue;
                }

                long geomId = NextId();
                var geomNode = BuildGeometryNode(geomId, geom);
                objectsNode.AddChild(geomNode);
                connectionsNode.Child("C", "OO", geomId, node.FbxModelId);
                geomCount++;
                result.MeshesExported++;

                // Materials
                for (int mIdx = 0; mIdx < node.MaterialPathIds.Count; mIdx++)
                {
                    long matPathId = node.MaterialPathIds[mIdx];
                    if (matPathId == 0) continue;

                    if (!fbxMaterialIds.TryGetValue(matPathId, out long matFbxId))
                    {
                        matFbxId = EmitMaterialAndTextures(
                            service,
                            doc,
                            matPathId,
                            texOutputDir,
                            objectsNode,
                            connectionsNode,
                            fbxTextureMap,
                            NextId,
                            ref matCount,
                            ref texCount,
                            ref videoCount);
                        fbxMaterialIds[matPathId] = matFbxId;
                    }

                    connectionsNode.Child("C", "OO", matFbxId, node.FbxModelId);
                }

                // Skinning (SkinnedMeshRenderer)
                if (node.BoneTransformPathIds.Count > 0 && geom.BoneWeights != null && geom.BoneWeights.Length == geom.Vertices.Length)
                {
                    EmitSkinDeformer(
                        geomId,
                        node,
                        geom,
                        nodesByTransform,
                        objectsNode,
                        connectionsNode,
                        NextId,
                        ref deformerCount);
                }
            }

            result.MaterialsExported = matCount;
            result.TexturesExported = texCount;

            // Build top-level FBX 7.4 document
            var rootNodes = new List<FbxNode>
            {
                BuildHeaderExtension(),
                BuildGlobalSettings(),
                BuildDocuments(),
                new FbxNode("References") { ForceSentinel = true },
                BuildDefinitions(orderedNodes.Count, geomCount, matCount, texCount, videoCount, attrCount, deformerCount),
                objectsNode,
                connectionsNode,
                BuildTakes()
            };

            byte[] fbxBytes = FbxBinaryWriter.Write(rootNodes);
            File.WriteAllBytes(outputFbxPath, fbxBytes);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static FbxNode BuildGeometryNode(long geomId, MeshFullGeometry geom)
    {
        var geomNode = new FbxNode("Geometry", geomId, $"{geom.Name}{ObjSep}Geometry", "Mesh");
        geomNode.Child("GeometryVersion", 124);

        double[] verts = new double[geom.Vertices.Length * 3];
        for (int i = 0; i < geom.Vertices.Length; i++)
        {
            verts[i * 3 + 0] = SanitizeDouble(geom.Vertices[i].X);
            verts[i * 3 + 1] = SanitizeDouble(geom.Vertices[i].Y);
            verts[i * 3 + 2] = SanitizeDouble(geom.Vertices[i].Z);
        }
        geomNode.Child("Vertices", verts);

        int totalTris = geom.SubMeshes.Sum(sm => sm.TriangleIndices.Length / 3);
        int[] polyIndices = new int[totalTris * 3];
        int[] matPerPoly = new int[totalTris];

        int pCursor = 0;
        int triCursor = 0;
        for (int smIdx = 0; smIdx < geom.SubMeshes.Count; smIdx++)
        {
            var indices = geom.SubMeshes[smIdx].TriangleIndices;
            for (int t = 0; t + 2 < indices.Length; t += 3)
            {
                polyIndices[pCursor++] = indices[t];
                polyIndices[pCursor++] = indices[t + 1];
                polyIndices[pCursor++] = ~indices[t + 2]; // FBX end-of-polygon marker
                matPerPoly[triCursor++] = smIdx;
            }
        }
        geomNode.Child("PolygonVertexIndex", polyIndices);

        var layer0 = new FbxNode("Layer", 0);
        layer0.Child("Version", 100);

        // Normals (ByPolygonVertex / Direct)
        if (geom.Normals != null && geom.Normals.Length == geom.Vertices.Length && totalTris > 0)
        {
            double[] normalData = new double[totalTris * 3 * 3];
            int nCur = 0;
            foreach (var sm in geom.SubMeshes)
            {
                foreach (int idx in sm.TriangleIndices)
                {
                    var n = geom.Normals[idx];
                    normalData[nCur++] = SanitizeDouble(n.X);
                    normalData[nCur++] = SanitizeDouble(n.Y);
                    normalData[nCur++] = SanitizeDouble(n.Z);
                }
            }

            var leNormal = geomNode.Child("LayerElementNormal", 0);
            leNormal.Child("Version", 101);
            leNormal.Child("Name", "");
            leNormal.Child("MappingInformationType", "ByPolygonVertex");
            leNormal.Child("ReferenceInformationType", "Direct");
            leNormal.Child("Normals", normalData);

            var leRef = layer0.Child("LayerElement");
            leRef.Child("Type", "LayerElementNormal");
            leRef.Child("TypedIndex", 0);
        }

        // UVs (ByPolygonVertex / Direct)
        if (geom.Uv0 != null && geom.Uv0.Length == geom.Vertices.Length && totalTris > 0)
        {
            double[] uvData = new double[totalTris * 3 * 2];
            int uvCur = 0;
            foreach (var sm in geom.SubMeshes)
            {
                foreach (int idx in sm.TriangleIndices)
                {
                    var uv = geom.Uv0[idx];
                    uvData[uvCur++] = SanitizeDouble(uv.X);
                    uvData[uvCur++] = SanitizeDouble(uv.Y);
                }
            }

            var leUv = geomNode.Child("LayerElementUV", 0);
            leUv.Child("Version", 101);
            leUv.Child("Name", "UVMap");
            leUv.Child("MappingInformationType", "ByPolygonVertex");
            leUv.Child("ReferenceInformationType", "Direct");
            leUv.Child("UV", uvData);

            var leRef = layer0.Child("LayerElement");
            leRef.Child("Type", "LayerElementUV");
            leRef.Child("TypedIndex", 0);
        }

        // Materials per polygon
        if (totalTris > 0)
        {
            var leMat = geomNode.Child("LayerElementMaterial", 0);
            leMat.Child("Version", 101);
            leMat.Child("Name", "");
            leMat.Child("MappingInformationType", "ByPolygon");
            leMat.Child("ReferenceInformationType", "IndexToDirect");
            leMat.Child("Materials", matPerPoly);

            var leRef = layer0.Child("LayerElement");
            leRef.Child("Type", "LayerElementMaterial");
            leRef.Child("TypedIndex", 0);
        }

        geomNode.AddChild(layer0);
        return geomNode;
    }

    private static long EmitMaterialAndTextures(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long matPathId,
        string texOutputDir,
        FbxNode objectsNode,
        FbxNode connectionsNode,
        Dictionary<long, (long TexId, long VideoId, string RelPath, string AbsPath)> fbxTextureMap,
        Func<long> nextId,
        ref int matCount,
        ref int texCount,
        ref int videoCount)
    {
        long matFbxId = nextId();
        matCount++;

        AssetObjectService.TryReadMaterial(service, doc, matPathId, out var matInfo);
        string matName = matInfo?.Name ?? $"Material_{matPathId}";

        var matNode = objectsNode.Child("Material", matFbxId, $"{matName}{ObjSep}Material", "");
        matNode.Child("Version", 102);
        matNode.Child("ShadingModel", "phong");
        matNode.Child("MultiLayer", 0);

        var diffuse = matInfo?.Colors.FirstOrDefault(c => c.Name == "_Color");
        double dr = diffuse != null ? SanitizeDouble(diffuse.R) : 0.8;
        double dg = diffuse != null ? SanitizeDouble(diffuse.G) : 0.8;
        double db = diffuse != null ? SanitizeDouble(diffuse.B) : 0.8;
        matNode.AddP70("DiffuseColor", "Color", "", "A", dr, dg, db);
        matNode.AddP70("AmbientColor", "Color", "", "A", 0.2, 0.2, 0.2);
        matNode.AddP70("SpecularColor", "Color", "", "A", 0.2, 0.2, 0.2);
        matNode.AddP70("ShininessExponent", "Number", "", "A", 20.0);

        if (matInfo != null)
        {
            foreach (var slot in matInfo.Textures)
            {
                if (slot.PathId == 0)
                    continue;

                OpenAssetsDocument? texDoc = doc;
                if (slot.FileId != 0 && !service.TryResolveExternalDocument(doc, slot.FileId, out texDoc))
                    continue;
                if (texDoc == null)
                    continue;

                string? fbxProp = slot.SlotName switch
                {
                    "_MainTex" or "_Albedo" or "_BaseMap" or "_BaseColorMap" or "_ColorMap" or "_Diffuse" or "_Texture" => "DiffuseColor",
                    "_BumpMap" or "_NormalMap" => "NormalMap",
                    "_EmissionMap" => "EmissiveColor",
                    _ => null
                };
                if (fbxProp == null)
                    continue;

                long texCacheKey = ((long)slot.FileId << 48) ^ slot.PathId;
                if (!fbxTextureMap.TryGetValue(texCacheKey, out var texEntry))
                {
                    if (!service.TryDecodeTexturePng(texDoc, slot.PathId, out byte[] png, out _, out _, out _))
                        continue;

                    Directory.CreateDirectory(texOutputDir);
                    string rawName = texDoc.Entries.FirstOrDefault(e => e.PathId == slot.PathId)?.Name ?? $"Texture_{slot.PathId}";
                    string idSuffix = slot.FileId == 0 ? $"{slot.PathId}" : $"f{slot.FileId}_{slot.PathId}";
                    string fileName = $"{SanitizeFileName(rawName)}_{idSuffix}.png";
                    string absPath = Path.Combine(texOutputDir, fileName);
                    File.WriteAllBytes(absPath, png);

                    string relPath = $"Textures/{fileName}";
                    long texId = nextId();
                    long vidId = nextId();
                    texCount++;
                    videoCount++;

                    var vidNode = objectsNode.Child("Video", vidId, $"{rawName}{ObjSep}Video", "Clip");
                    vidNode.Child("Type", "Clip");
                    vidNode.AddP70("Path", "KString", "XRefUrl", "", absPath);
                    vidNode.Child("UseMipMap", 0);
                    vidNode.Child("Filename", absPath);
                    vidNode.Child("RelativeFilename", relPath);
                    vidNode.Child("Content", png);

                    var texNode = objectsNode.Child("Texture", texId, $"{rawName}{ObjSep}Texture", "");
                    texNode.Child("Type", "TextureVideoClip");
                    texNode.Child("Version", 202);
                    texNode.Child("TextureName", $"{rawName}{ObjSep}Texture");
                    texNode.Child("Media", $"{rawName}{ObjSep}Video");
                    texNode.Child("FileName", absPath);
                    texNode.Child("RelativeFilename", relPath);
                    texNode.Child("ModelUVTranslation", 0.0, 0.0);
                    texNode.Child("ModelUVScaling", 1.0, 1.0);
                    texNode.Child("Texture_Alpha_Source", "None");
                    texNode.Child("Cropping", 0, 0, 0, 0);

                    connectionsNode.Child("C", "OO", vidId, texId);

                    texEntry = (texId, vidId, relPath, absPath);
                    fbxTextureMap[texCacheKey] = texEntry;
                }

                connectionsNode.Child("C", "OP", texEntry.TexId, matFbxId, fbxProp);
            }
        }

        return matFbxId;
    }

    private static void EmitSkinDeformer(
        long geomId,
        SceneNode meshNode,
        MeshFullGeometry geom,
        Dictionary<long, SceneNode> nodesByTransform,
        FbxNode objectsNode,
        FbxNode connectionsNode,
        Func<long> nextId,
        ref int deformerCount)
    {
        var weights = geom.BoneWeights!;
        int boneCount = meshNode.BoneTransformPathIds.Count;
        var boneVertLists = new List<int>[boneCount];
        var boneWeightLists = new List<double>[boneCount];
        for (int b = 0; b < boneCount; b++)
        {
            boneVertLists[b] = new List<int>();
            boneWeightLists[b] = new List<double>();
        }

        for (int v = 0; v < weights.Length; v++)
        {
            var bw = weights[v];
            AddInfluence(bw.B0, bw.W0, v, boneCount, boneVertLists, boneWeightLists);
            AddInfluence(bw.B1, bw.W1, v, boneCount, boneVertLists, boneWeightLists);
            AddInfluence(bw.B2, bw.W2, v, boneCount, boneVertLists, boneWeightLists);
            AddInfluence(bw.B3, bw.W3, v, boneCount, boneVertLists, boneWeightLists);
        }

        long skinId = nextId();
        deformerCount++;
        var skinNode = objectsNode.Child("Deformer", skinId, $"{geom.Name}_Skin{ObjSep}Deformer", "Skin");
        skinNode.Child("Version", 101);
        skinNode.Child("Link_DeformAcuracy", 50.0);
        connectionsNode.Child("C", "OO", skinId, geomId);

        double[] meshTransformDoubles = MatrixRowVectorToFbxDoubles(meshNode.WorldFbxMatrix);

        for (int b = 0; b < boneCount; b++)
        {
            long boneTrId = meshNode.BoneTransformPathIds[b];
            if (boneTrId == 0 || !nodesByTransform.TryGetValue(boneTrId, out var boneNode))
                continue;

            long clusterId = nextId();
            deformerCount++;
            var clusterNode = objectsNode.Child("Deformer", clusterId, $"{boneNode.Name}{ObjSep}SubDeformer", "Cluster");
            clusterNode.Child("Version", 100);
            clusterNode.Child("UserData", "", "");

            if (boneVertLists[b].Count > 0)
            {
                clusterNode.Child("Indexes", boneVertLists[b].ToArray());
                clusterNode.Child("Weights", boneWeightLists[b].ToArray());
            }

            clusterNode.Child("Transform", meshTransformDoubles);

            Matrix4x4 boneWorldFbx = boneNode.WorldFbxMatrix;
            if (b < geom.BindPoses.Length)
            {
                // Unity BindPose is inverse global matrix in column-vector order
                if (Matrix4x4.Invert(geom.BindPoses[b], out Matrix4x4 unityBoneGlobalCol))
                {
                    // Convert column-vector Unity matrix to row-vector FBX matrix with X mirrored
                    boneWorldFbx = UnityColMatrixToFbxRowMatrix(unityBoneGlobalCol);
                }
            }
            clusterNode.Child("TransformLink", MatrixRowVectorToFbxDoubles(boneWorldFbx));

            connectionsNode.Child("C", "OO", clusterId, skinId);
            connectionsNode.Child("C", "OO", boneNode.FbxModelId, clusterId);
        }
    }

    private static void AddInfluence(
        int boneIdx,
        float weight,
        int vertIdx,
        int boneCount,
        List<int>[] vertLists,
        List<double>[] weightLists)
    {
        if (weight <= 1e-6f || (uint)boneIdx >= (uint)boneCount)
            return;
        vertLists[boneIdx].Add(vertIdx);
        weightLists[boneIdx].Add(SanitizeDouble(weight));
    }

    private static long FindTransformForGameObject(AssetsFileService service, OpenAssetsDocument doc, long goPathId)
    {
        if (!AssetObjectService.TryReadGameObject(service, doc, goPathId, out var goInfo) || goInfo == null)
            return 0;

        foreach (var comp in goInfo.Components)
        {
            if (comp.FileId == 0 &&
                (string.Equals(comp.TypeName, "Transform", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(comp.TypeName, "RectTransform", StringComparison.OrdinalIgnoreCase)))
            {
                return comp.PathId;
            }
        }
        return 0;
    }

    private static void CollectHierarchyRecursive(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long transformPathId,
        long parentTransformId,
        Dictionary<long, SceneNode> map,
        List<SceneNode> ordered)
    {
        if (transformPathId == 0 || map.ContainsKey(transformPathId))
            return;

        var trField = service.GetAssetBaseField(doc, transformPathId);
        if (trField == null)
            return;

        var node = CreateSceneNodeFromTransform(service, doc, transformPathId, parentTransformId, trField);
        map[transformPathId] = node;
        ordered.Add(node);

        var childrenArr = trField["m_Children"]["Array"];
        if (!childrenArr.IsDummy && childrenArr.Children != null)
        {
            foreach (var childPtr in childrenArr.Children)
            {
                if (childPtr["m_FileID"].AsInt != 0) continue;
                long childTrId = childPtr["m_PathID"].AsLong;
                CollectHierarchyRecursive(service, doc, childTrId, transformPathId, map, ordered);
            }
        }
    }

    private static void EnsureBoneAndAncestors(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long boneTrId,
        long rootTransformId,
        Dictionary<long, SceneNode> map,
        List<SceneNode> ordered)
    {
        if (boneTrId == 0)
            return;

        if (map.TryGetValue(boneTrId, out var existing))
        {
            existing.IsBone = true;
            return;
        }

        // Walk up m_Father until we hit rootTransformId, an already-known node, or 0
        var chain = new Stack<(long trId, long fatherId, AssetTypeValueField trField)>();
        long cur = boneTrId;
        var visited = new HashSet<long>();
        while (cur != 0 && !map.ContainsKey(cur) && visited.Add(cur))
        {
            var trField = service.GetAssetBaseField(doc, cur);
            if (trField == null) break;
            long fatherId = trField["m_Father"].IsDummy || trField["m_Father"]["m_FileID"].AsInt != 0
                ? 0
                : trField["m_Father"]["m_PathID"].AsLong;
            chain.Push((cur, fatherId, trField));
            if (cur == rootTransformId) break;
            cur = fatherId;
        }

        while (chain.Count > 0)
        {
            var (trId, fatherId, trField) = chain.Pop();
            long parentInMap = map.ContainsKey(fatherId) ? fatherId : 0;
            var node = CreateSceneNodeFromTransform(service, doc, trId, parentInMap, trField);
            node.IsBone = true;
            map[trId] = node;
            ordered.Add(node);
        }
    }

    private static SceneNode CreateSceneNodeFromTransform(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long transformPathId,
        long parentTransformId,
        AssetTypeValueField trField)
    {
        long goId = trField["m_GameObject"].IsDummy || trField["m_GameObject"]["m_FileID"].AsInt != 0
            ? 0
            : trField["m_GameObject"]["m_PathID"].AsLong;

        var posF = trField["m_LocalPosition"];
        var rotF = trField["m_LocalRotation"];
        var sclF = trField["m_LocalScale"];

        var node = new SceneNode
        {
            TransformPathId = transformPathId,
            GameObjectPathId = goId,
            ParentTransformPathId = parentTransformId,
            Name = $"Node_{transformPathId}",
            LocalPos = posF.IsDummy ? Vector3.Zero : new Vector3(posF["x"].AsFloat, posF["y"].AsFloat, posF["z"].AsFloat),
            LocalRot = rotF.IsDummy ? Quaternion.Identity : new Quaternion(rotF["x"].AsFloat, rotF["y"].AsFloat, rotF["z"].AsFloat, rotF["w"].AsFloat),
            LocalScale = sclF.IsDummy ? Vector3.One : new Vector3(sclF["x"].AsFloat, sclF["y"].AsFloat, sclF["z"].AsFloat)
        };

        if (goId != 0 && AssetObjectService.TryReadGameObject(service, doc, goId, out var goInfo) && goInfo != null)
        {
            node.Name = string.IsNullOrWhiteSpace(goInfo.Name) ? node.Name : goInfo.Name;

            long meshFilterMeshId = 0;
            long meshRendererId = 0;
            long skinnedRendererId = 0;

            foreach (var comp in goInfo.Components)
            {
                if (comp.FileId != 0) continue;
                if (string.Equals(comp.TypeName, "MeshFilter", StringComparison.OrdinalIgnoreCase))
                {
                    var mf = service.GetAssetBaseField(doc, comp.PathId);
                    if (mf != null && !mf["m_Mesh"].IsDummy && mf["m_Mesh"]["m_FileID"].AsInt == 0)
                        meshFilterMeshId = mf["m_Mesh"]["m_PathID"].AsLong;
                }
                else if (string.Equals(comp.TypeName, "MeshRenderer", StringComparison.OrdinalIgnoreCase))
                {
                    meshRendererId = comp.PathId;
                }
                else if (string.Equals(comp.TypeName, "SkinnedMeshRenderer", StringComparison.OrdinalIgnoreCase))
                {
                    skinnedRendererId = comp.PathId;
                }
            }

            if (skinnedRendererId != 0)
            {
                var smr = service.GetAssetBaseField(doc, skinnedRendererId);
                if (smr != null)
                {
                    if (!smr["m_Mesh"].IsDummy && smr["m_Mesh"]["m_FileID"].AsInt == 0)
                        node.MeshPathId = smr["m_Mesh"]["m_PathID"].AsLong;

                    ReadMaterialList(smr, node.MaterialPathIds);

                    var bonesArr = smr["m_Bones"]["Array"];
                    if (!bonesArr.IsDummy && bonesArr.Children != null)
                    {
                        foreach (var bPtr in bonesArr.Children)
                        {
                            long bId = bPtr["m_FileID"].AsInt == 0 ? bPtr["m_PathID"].AsLong : 0;
                            node.BoneTransformPathIds.Add(bId);
                        }
                    }
                }
            }
            else if (meshFilterMeshId != 0)
            {
                node.MeshPathId = meshFilterMeshId;
                if (meshRendererId != 0)
                {
                    var mr = service.GetAssetBaseField(doc, meshRendererId);
                    if (mr != null)
                        ReadMaterialList(mr, node.MaterialPathIds);
                }
            }
        }

        return node;
    }

    private static void ReadMaterialList(AssetTypeValueField rendererField, List<long> target)
    {
        var matsArr = rendererField["m_Materials"]["Array"];
        if (matsArr.IsDummy || matsArr.Children == null)
            return;

        foreach (var mPtr in matsArr.Children)
        {
            long matId = mPtr["m_FileID"].AsInt == 0 ? mPtr["m_PathID"].AsLong : 0;
            target.Add(matId);
        }
    }

    private static void ComputeWorldFbxMatrices(List<SceneNode> orderedNodes, Dictionary<long, SceneNode> map)
    {
        foreach (var node in orderedNodes)
        {
            var qRh = ConvertUnityQuaternionToFbx(node.LocalRot);
            var local = Matrix4x4.CreateScale(node.LocalScale) *
                        Matrix4x4.CreateFromQuaternion(qRh) *
                        Matrix4x4.CreateTranslation(-node.LocalPos.X, node.LocalPos.Y, node.LocalPos.Z);

            if (node.ParentTransformPathId != 0 && map.TryGetValue(node.ParentTransformPathId, out var parent))
                node.WorldFbxMatrix = local * parent.WorldFbxMatrix;
            else
                node.WorldFbxMatrix = local;
        }
    }

    private static Quaternion ConvertUnityQuaternionToFbx(Quaternion q)
    {
        float lenSq = q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W;
        if (lenSq < 1e-10f || float.IsNaN(lenSq))
            return Quaternion.Identity;
        return Quaternion.Normalize(new Quaternion(q.X, -q.Y, -q.Z, q.W));
    }

    private static Vector3 QuaternionUnityToFbxEulerDegrees(Quaternion q)
    {
        var qRh = ConvertUnityQuaternionToFbx(q);
        var m = Matrix4x4.CreateFromQuaternion(qRh);

        float sy = Math.Clamp(-m.M13, -1f, 1f);
        float ry = MathF.Asin(sy);
        float cy = MathF.Cos(ry);

        float rx, rz;
        if (MathF.Abs(cy) > 1e-5f)
        {
            rx = MathF.Atan2(m.M23, m.M33);
            rz = MathF.Atan2(m.M12, m.M11);
        }
        else
        {
            rx = MathF.Atan2(-m.M32, m.M22);
            rz = 0f;
        }

        const float radToDeg = 180f / MathF.PI;
        return new Vector3(
            (float)SanitizeDouble(rx * radToDeg),
            (float)SanitizeDouble(ry * radToDeg),
            (float)SanitizeDouble(rz * radToDeg));
    }

    private static Matrix4x4 UnityColMatrixToFbxRowMatrix(Matrix4x4 unityCol)
    {
        // Transpose to row-vector convention and apply X-mirror conjugation S * M * S (flips M12, M13, M21, M31, M41)
        return new Matrix4x4(
            unityCol.M11, -unityCol.M21, -unityCol.M31, 0f,
            -unityCol.M12, unityCol.M22, unityCol.M32, 0f,
            -unityCol.M13, unityCol.M23, unityCol.M33, 0f,
            -unityCol.M14, unityCol.M24, unityCol.M34, 1f);
    }

    private static double[] MatrixRowVectorToFbxDoubles(Matrix4x4 m) => new[]
    {
        SanitizeDouble(m.M11), SanitizeDouble(m.M12), SanitizeDouble(m.M13), SanitizeDouble(m.M14),
        SanitizeDouble(m.M21), SanitizeDouble(m.M22), SanitizeDouble(m.M23), SanitizeDouble(m.M24),
        SanitizeDouble(m.M31), SanitizeDouble(m.M32), SanitizeDouble(m.M33), SanitizeDouble(m.M34),
        SanitizeDouble(m.M41), SanitizeDouble(m.M42), SanitizeDouble(m.M43), SanitizeDouble(m.M44)
    };

    private static double SanitizeDouble(float val) => float.IsFinite(val) ? val : 0.0;

    private static string SanitizeFileName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "asset" : name;
    }

    private static FbxNode BuildHeaderExtension()
    {
        var ext = new FbxNode("FBXHeaderExtension");
        ext.Child("FBXHeaderVersion", 1003);
        ext.Child("FBXVersion", 7400);
        ext.Child("EncryptionType", 0);
        var ts = ext.Child("CreationTimeStamp");
        ts.Child("Version", 1000);
        ts.Child("Year", 2026);
        ts.Child("Month", 12);
        ts.Child("Day", 17);
        ts.Child("Hour", 0);
        ts.Child("Minute", 0);
        ts.Child("Second", 0);
        ts.Child("Millisecond", 0);
        ext.Child("Creator", "AssetSalad FBX Exporter");
        return ext;
    }

    private static FbxNode BuildGlobalSettings()
    {
        var gs = new FbxNode("GlobalSettings");
        gs.Child("Version", 1000);
        gs.AddP70("UpAxis", "int", "Integer", "", 1);
        gs.AddP70("UpAxisSign", "int", "Integer", "", 1);
        gs.AddP70("FrontAxis", "int", "Integer", "", 2);
        gs.AddP70("FrontAxisSign", "int", "Integer", "", 1);
        gs.AddP70("CoordAxis", "int", "Integer", "", 0);
        gs.AddP70("CoordAxisSign", "int", "Integer", "", 1);
        gs.AddP70("OriginalUpAxis", "int", "Integer", "", 1);
        gs.AddP70("OriginalUpAxisSign", "int", "Integer", "", 1);
        gs.AddP70("UnitScaleFactor", "double", "Number", "", 100.0);
        gs.AddP70("OriginalUnitScaleFactor", "double", "Number", "", 100.0);
        return gs;
    }

    private static FbxNode BuildDocuments()
    {
        var docs = new FbxNode("Documents");
        docs.Child("Count", 1);
        var doc = docs.Child("Document", 100L, "", "Scene");
        doc.AddP70("SourceObject", "object", "", "");
        doc.AddP70("ActiveAnimStackName", "KString", "", "", "");
        doc.Child("RootNode", 0L);
        return docs;
    }

    private static FbxNode BuildDefinitions(
        int modelCount,
        int geomCount,
        int matCount,
        int texCount,
        int videoCount,
        int attrCount,
        int deformerCount)
    {
        var defs = new FbxNode("Definitions");
        defs.Child("Version", 100);
        int total = 1 + modelCount + geomCount + matCount + texCount + videoCount + attrCount + deformerCount;
        defs.Child("Count", total);

        AddObjectType(defs, "GlobalSettings", 1);
        if (modelCount > 0) AddObjectType(defs, "Model", modelCount);
        if (geomCount > 0) AddObjectType(defs, "Geometry", geomCount);
        if (matCount > 0) AddObjectType(defs, "Material", matCount);
        if (texCount > 0) AddObjectType(defs, "Texture", texCount);
        if (videoCount > 0) AddObjectType(defs, "Video", videoCount);
        if (attrCount > 0) AddObjectType(defs, "NodeAttribute", attrCount);
        if (deformerCount > 0) AddObjectType(defs, "Deformer", deformerCount);

        return defs;
    }

    private static void AddObjectType(FbxNode defs, string typeName, int count)
    {
        var ot = defs.Child("ObjectType", typeName);
        ot.Child("Count", count);
    }

    private static FbxNode BuildTakes()
    {
        var takes = new FbxNode("Takes");
        takes.Child("Current", "");
        return takes;
    }
}
