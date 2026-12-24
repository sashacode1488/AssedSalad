using System.Buffers.Binary;
using System.Numerics;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using AssetsTools.NET.Texture;
using AssetSalad.Core.Models;
using StbImageSharp;

namespace AssetSalad.Core.Services;

public sealed class SceneTextureData
{
    public required byte[] BgraBytes { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
}

public sealed class SceneMaterialInfo
{
    public string Key { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public OpenAssetsDocument? SourceDoc { get; init; }
    public long MaterialPathId { get; init; }
    public Vector4 Color { get; init; } = Vector4.One;
    public Vector2 UvScale { get; init; } = Vector2.One;
    public Vector2 UvOffset { get; init; } = Vector2.Zero;
    public string? TextureKey { get; set; }
    public OpenAssetsDocument? TextureDoc { get; set; }
    public long TexturePathId { get; set; }
    public string TextureLabel { get; set; } = "none";
}

public sealed record SceneMeshChoice(string Label, bool IsBuiltInCube, OpenAssetsDocument? Doc, long PathId, string MeshName);
public sealed record SceneMaterialChoice(string Label, OpenAssetsDocument Doc, long PathId, string MaterialName, string TextureSummary);
public sealed record SceneTextureChoice(string Label, OpenAssetsDocument Doc, long PathId, string TextureName);

public sealed class SceneRenderObject
{
    public required OpenAssetsDocument SourceDoc { get; init; }
    public required long GameObjectPathId { get; init; }
    public required long TransformPathId { get; init; }
    public long ParentTransformPathId { get; set; }
    public string ParentTransformDocKey { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsActiveSelf { get; set; } = true;
    public bool IsActiveInHierarchy { get; set; } = true;
    public bool IsRendererEnabled { get; set; } = true;
    public bool IsStaticBatched { get; set; }
    public bool IsSprite { get; set; }
    public string? MeshKey { get; set; }
    public OpenAssetsDocument? MeshDoc { get; set; }
    public long MeshPathId { get; set; }
    public string MeshName { get; set; } = string.Empty;
    public int FirstSubMesh { get; set; }
    public int SubMeshCount { get; set; }
    public int[]? SubsetIndices { get; set; }
    public Vector3 LocalPosition { get; set; }
    public Quaternion LocalRotation { get; set; } = Quaternion.Identity;
    public Vector3 LocalScale { get; set; } = Vector3.One;
    public Vector3 InitialLocalPosition { get; init; }
    public Quaternion InitialLocalRotation { get; init; } = Quaternion.Identity;
    public Vector3 InitialLocalScale { get; init; } = Vector3.One;
    public Matrix4x4 ParentWorldUnity { get; set; } = Matrix4x4.Identity;
    public Matrix4x4 WorldUnity { get; set; } = Matrix4x4.Identity;
    public Matrix4x4 InitialTransformWorldGl { get; set; } = Matrix4x4.Identity;
    public Matrix4x4 InitialRenderWorldGl { get; set; } = Matrix4x4.Identity;
    public Matrix4x4 WorldMatrix { get; set; } = Matrix4x4.Identity;
    public Vector3 TransformPosition { get; set; }
    public List<string?> SubMeshMaterialKeys { get; } = new();
    public List<AttachedComponentInfo> AttachedComponents { get; } = new();
    public bool HasCollider => AttachedComponents.Any(c =>
        c.TypeName.Contains("Collider", StringComparison.OrdinalIgnoreCase));
    public bool HasRigidbody => AttachedComponents.Any(c =>
        string.Equals(c.TypeName, "Rigidbody", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(c.TypeName, "Rigidbody2D", StringComparison.OrdinalIgnoreCase));
    public List<SceneRenderObject> Children { get; } = new();
    public Vector3 BoundsMin { get; set; }
    public Vector3 BoundsMax { get; set; }
    public int ActiveTriangleCount { get; set; }
    public bool HasMesh => MeshKey != null;
    public bool IsVisible { get; set; } = true;
    public bool IsActive => IsActiveInHierarchy;
}

public sealed class SaladSceneData
{
    public List<SceneRenderObject> Objects { get; } = new();
    public Dictionary<string, MeshPreviewData> Meshes { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, SceneMaterialInfo> Materials { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, SceneTextureData> Textures { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Vector3 BoundsMin { get; set; } = -Vector3.One;
    public Vector3 BoundsMax { get; set; } = Vector3.One;
    public Vector3 Center => (BoundsMin + BoundsMax) * 0.5f;
    public float Radius { get; set; } = 5f;
    public Vector3 FocusBoundsMin { get; set; } = -Vector3.One;
    public Vector3 FocusBoundsMax { get; set; } = Vector3.One;
    public Vector3 FocusCenter => (FocusBoundsMin + FocusBoundsMax) * 0.5f;
    public float FocusRadius { get; set; } = 5f;
    public int RenderableCount { get; set; }
    public int VisibleRenderableCount { get; set; }
    public int TotalTriangles { get; set; }
    public int StaticBatchedCount { get; set; }
    public int InactiveOrDisabledCount { get; set; }
    public int DecodedTextureCount { get; set; }
    public int FailedTextureCount { get; set; }
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// Builds a renderable 3D scene graph (transforms, hierarchy activity, static batching,
/// meshes, materials, textures, sprites) from one or more open Unity documents.
/// </summary>
public static class SceneViewerService
{
    private static readonly Matrix4x4 UnityToRightHanded = Matrix4x4.CreateScale(-1f, 1f, 1f);

    public static string GetDocKey(OpenAssetsDocument doc)
        => string.IsNullOrEmpty(doc.BundleEntryName) ? doc.FilePath : $"{doc.FilePath}::{doc.BundleEntryName}";

    /// <summary>
    /// Returns the ordered submesh indices belonging to this object inside its mesh.
    /// </summary>
    public static int[] GetActiveSubMeshIndices(SceneRenderObject obj, int meshSubMeshCount)
        => GetActiveSubMeshIndicesForSpec(meshSubMeshCount, obj.FirstSubMesh, obj.SubMeshCount, obj.SubsetIndices);

    public static bool IsSceneDocument(OpenAssetsDocument doc)
    {
        string docName = Path.GetFileName(string.IsNullOrEmpty(doc.BundleEntryName) ? doc.FilePath : doc.BundleEntryName);
        return docName.StartsWith("level", StringComparison.OrdinalIgnoreCase)
            || string.Equals(docName, "mainData", StringComparison.OrdinalIgnoreCase)
            || docName.EndsWith(".unity", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Reads BuildSettings (ClassID 141) from globalgamemanagers / mainData (either already open
    /// or adjacent on disk) and maps "level0", "level1", ... to their real scene names.
    /// </summary>
    public static Dictionary<int, string> ResolveBuildSceneNames(
        AssetsFileService service,
        IReadOnlyList<OpenAssetsDocument> docs)
    {
        var names = new Dictionary<int, string>();
        if (docs.Count == 0)
            return names;

        // 1. Check already-open documents first (globalgamemanagers, mainData, or bundle entries).
        foreach (var d in docs)
        {
            if (TryReadBuildSettingsFromDoc(service, d, names))
                return names;
        }

        // 2. Probe sibling globalgamemanagers / mainData on disk (non-bundle files) without adding them as UI tabs.
        var checkedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in docs)
        {
            if (d.BundleInstance != null)
                continue;
            string? dir = Path.GetDirectoryName(d.FilePath);
            if (string.IsNullOrEmpty(dir) || !checkedDirs.Add(dir))
                continue;

            foreach (string candidateName in new[] { "globalgamemanagers", "mainData" })
            {
                string candidatePath = Path.Combine(dir, candidateName);
                if (!File.Exists(candidatePath))
                    continue;
                try
                {
                    var alreadyLoaded = service.GetAllLoadedDocuments().FirstOrDefault(x =>
                        string.Equals(x.FilePath, candidatePath, StringComparison.OrdinalIgnoreCase));
                    var probeDoc = alreadyLoaded ?? service.OpenAssetsFile(candidatePath);
                    if (TryReadBuildSettingsFromDoc(service, probeDoc, names))
                        return names;
                }
                catch
                {
                    // Ignore unreadable sibling manager files.
                }
            }
        }

        return names;
    }

    private static bool TryReadBuildSettingsFromDoc(
        AssetsFileService service,
        OpenAssetsDocument doc,
        Dictionary<int, string> outNames)
    {
        var bsEntry = doc.Entries.FirstOrDefault(e =>
            !e.IsRemoved &&
            (e.TypeId == 141 || string.Equals(e.TypeName, "BuildSettings", StringComparison.OrdinalIgnoreCase)));
        if (bsEntry == null)
            return false;

        var bs = service.GetAssetBaseField(doc, bsEntry.PathId);
        if (bs == null)
            return false;

        var scenesArr = bs["scenes"].IsDummy ? AssetTypeValueField.DUMMY_FIELD : bs["scenes"]["Array"];
        if (scenesArr.IsDummy || scenesArr.Children == null || scenesArr.Children.Count == 0)
            return false;

        for (int i = 0; i < scenesArr.Children.Count; i++)
        {
            string raw = scenesArr.Children[i].AsString ?? string.Empty;
            if (string.IsNullOrWhiteSpace(raw))
                continue;
            string sceneName = Path.GetFileNameWithoutExtension(raw.Replace('\\', '/'));
            if (!string.IsNullOrWhiteSpace(sceneName))
                outNames[i] = sceneName;
        }
        return outNames.Count > 0;
    }

    /// <summary>
    /// Identifies root GameObject PathIDs (Transform/RectTransform m_Father == 0, plus ClassID 1001 Prefab roots).
    /// Uses a fast binary slice reader for Format >= 14 Transforms so 300k+ asset files scan in milliseconds.
    /// </summary>
    public static HashSet<long> FindRootGameObjectIds(
        AssetsFileService service,
        OpenAssetsDocument doc,
        out bool isPrefabContainer)
    {
        isPrefabContainer = !IsSceneDocument(doc);
        var rootGoIds = new HashSet<long>();
        var validGoIds = new HashSet<long>();
        foreach (var entry in doc.Entries)
        {
            if (!entry.IsRemoved && string.Equals(entry.TypeName, "GameObject", StringComparison.OrdinalIgnoreCase))
                validGoIds.Add(entry.PathId);
        }

        if (validGoIds.Count == 0)
            return rootGoIds;

        var file = doc.Instance.file;
        uint formatVer = file.Header.Version;
        Span<byte> goHeader = stackalloc byte[12];
        Span<byte> childCountBuf = stackalloc byte[4];
        Span<byte> fatherBuf = stackalloc byte[12];

        foreach (var entry in doc.Entries)
        {
            if (entry.IsRemoved)
                continue;

            bool isTransform = entry.TypeId == 4 || string.Equals(entry.TypeName, "Transform", StringComparison.OrdinalIgnoreCase);
            bool isRectTransform = entry.TypeId == 224 || string.Equals(entry.TypeName, "RectTransform", StringComparison.OrdinalIgnoreCase);
            bool isPrefab = entry.TypeId == 1001
                || string.Equals(entry.TypeName, "Prefab", StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry.TypeName, "PrefabInstance", StringComparison.OrdinalIgnoreCase);

            if (isTransform && !entry.IsModified && formatVer >= 14)
            {
                AssetFileInfo? info;
                lock (service.SyncRoot)
                    info = file.GetAssetInfo(entry.PathId);

                if (info != null && info.ByteSize >= 68 &&
                    service.TryReadAssetSlice(doc, entry.PathId, 0, goHeader) &&
                    service.TryReadAssetSlice(doc, entry.PathId, 52, childCountBuf))
                {
                    int childCount = BinaryPrimitives.ReadInt32LittleEndian(childCountBuf);
                    if (childCount >= 0 && 68L + (long)childCount * 12L == info.ByteSize &&
                        service.TryReadAssetSlice(doc, entry.PathId, 56 + childCount * 12, fatherBuf))
                    {
                        int goFileId = BinaryPrimitives.ReadInt32LittleEndian(goHeader[..4]);
                        long goPathId = BinaryPrimitives.ReadInt64LittleEndian(goHeader.Slice(4, 8));
                        int faFileId = BinaryPrimitives.ReadInt32LittleEndian(fatherBuf[..4]);
                        long faPathId = BinaryPrimitives.ReadInt64LittleEndian(fatherBuf.Slice(4, 8));

                        if (goFileId == 0 && goPathId != 0 && faFileId == 0 && faPathId == 0 && validGoIds.Contains(goPathId))
                            rootGoIds.Add(goPathId);
                        continue;
                    }
                }
            }

            if (isTransform || isRectTransform)
            {
                var tr = service.GetAssetBaseField(doc, entry.PathId);
                if (tr == null) continue;
                var goPtr = tr["m_GameObject"];
                var faPtr = tr["m_Father"];
                if (goPtr.IsDummy || faPtr.IsDummy) continue;
                int goFileId = goPtr["m_FileID"].IsDummy ? 0 : goPtr["m_FileID"].AsInt;
                long goPathId = goPtr["m_PathID"].IsDummy ? 0 : goPtr["m_PathID"].AsLong;
                int faFileId = faPtr["m_FileID"].IsDummy ? 0 : faPtr["m_FileID"].AsInt;
                long faPathId = faPtr["m_PathID"].IsDummy ? 0 : faPtr["m_PathID"].AsLong;
                if (goFileId == 0 && goPathId != 0 && faFileId == 0 && faPathId == 0 && validGoIds.Contains(goPathId))
                    rootGoIds.Add(goPathId);
            }
            else if (isPrefab)
            {
                var pf = service.GetAssetBaseField(doc, entry.PathId);
                var rootPtr = pf?["m_RootGameObject"];
                if (rootPtr != null && !rootPtr.IsDummy)
                {
                    int rFileId = rootPtr["m_FileID"].IsDummy ? 0 : rootPtr["m_FileID"].AsInt;
                    long rPathId = rootPtr["m_PathID"].IsDummy ? 0 : rootPtr["m_PathID"].AsLong;
                    if (rFileId == 0 && rPathId != 0 && validGoIds.Contains(rPathId))
                        rootGoIds.Add(rPathId);
                }
            }
        }

        return rootGoIds;
    }

    public static HashSet<long> CollectHierarchyGameObjectIds(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long rootGoPathId)
    {
        var result = new HashSet<long>();
        var entryMap = new Dictionary<long, AssetEntry>(doc.Entries.Count);
        foreach (var e in doc.Entries)
        {
            if (!e.IsRemoved)
                entryMap[e.PathId] = e;
        }

        var stack = new Stack<long>();
        stack.Push(rootGoPathId);
        while (stack.Count > 0)
        {
            long goId = stack.Pop();
            if (goId == 0 || !result.Add(goId))
                continue;

            var goField = service.GetAssetBaseField(doc, goId);
            if (goField == null)
                continue;

            long trId = 0;
            var compArr = goField["m_Component"].IsDummy ? AssetTypeValueField.DUMMY_FIELD : goField["m_Component"]["Array"];
            if (!compArr.IsDummy && compArr.Children != null)
            {
                foreach (var item in compArr.Children)
                {
                    var pptr = item["component"];
                    if (pptr.IsDummy) pptr = item["second"];
                    if (pptr.IsDummy) continue;
                    int fId = pptr["m_FileID"].IsDummy ? 0 : pptr["m_FileID"].AsInt;
                    long cId = pptr["m_PathID"].IsDummy ? 0 : pptr["m_PathID"].AsLong;
                    if (fId != 0 || cId == 0 || !entryMap.TryGetValue(cId, out var ce))
                        continue;
                    if (string.Equals(ce.TypeName, "Transform", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(ce.TypeName, "RectTransform", StringComparison.OrdinalIgnoreCase))
                    {
                        trId = cId;
                        break;
                    }
                }
            }

            if (trId == 0)
                continue;

            var trField = service.GetAssetBaseField(doc, trId);
            var chArr = trField != null && !trField["m_Children"].IsDummy ? trField["m_Children"]["Array"] : AssetTypeValueField.DUMMY_FIELD;
            if (chArr.IsDummy || chArr.Children == null)
                continue;

            foreach (var chPtr in chArr.Children)
            {
                int cf = chPtr["m_FileID"].IsDummy ? 0 : chPtr["m_FileID"].AsInt;
                long childTrId = chPtr["m_PathID"].IsDummy ? 0 : chPtr["m_PathID"].AsLong;
                if (cf != 0 || childTrId == 0)
                    continue;
                var childTr = service.GetAssetBaseField(doc, childTrId);
                var childGoPtr = childTr?["m_GameObject"];
                if (childGoPtr != null && !childGoPtr.IsDummy &&
                    (childGoPtr["m_FileID"].IsDummy || childGoPtr["m_FileID"].AsInt == 0))
                {
                    long childGoId = childGoPtr["m_PathID"].AsLong;
                    if (childGoId != 0 && !result.Contains(childGoId))
                        stack.Push(childGoId);
                }
            }
        }

        return result;
    }

    public static SaladSceneData BuildPrefabScene(
        AssetsFileService service,
        OpenAssetsDocument rootDoc,
        long rootGoPathId,
        IReadOnlyList<OpenAssetsDocument>? openDocs = null,
        int maxTextureDimension = 1024,
        IProgress<(int Current, int Total, string Status)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        service.PreloadReferencedExternals(rootDoc);
        var docsList = new List<OpenAssetsDocument>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddDoc(OpenAssetsDocument d)
        {
            if (seenKeys.Add(GetDocKey(d)))
                docsList.Add(d);
        }

        AddDoc(rootDoc);
        if (openDocs != null)
        {
            foreach (var d in openDocs)
                AddDoc(d);
        }
        foreach (var d in service.GetAllLoadedDocuments())
            AddDoc(d);

        var allowedIds = CollectHierarchyGameObjectIds(service, rootDoc, rootGoPathId);
        var scene = BuildSceneCore(
            service,
            docsList,
            progress,
            cancellationToken,
            targetSceneDoc: rootDoc,
            maxTextureDimension,
            allowedGoIds: allowedIds,
            forceRootGoId: rootGoPathId);

        // If a stored prefab root is inactive in its template, keep isolated preview objects visible.
        if (scene.VisibleRenderableCount == 0 && scene.RenderableCount > 0)
        {
            Vector3 pMin = new(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 pMax = new(float.MinValue, float.MinValue, float.MinValue);
            bool any = false;
            int visCount = 0;
            int tris = 0;
            foreach (var obj in scene.Objects)
            {
                obj.IsVisible = true;
                if (obj.HasMesh)
                {
                    visCount++;
                    tris += obj.ActiveTriangleCount;
                    if (IsFiniteVec(obj.BoundsMin) && IsFiniteVec(obj.BoundsMax))
                    {
                        pMin = Vector3.Min(pMin, obj.BoundsMin);
                        pMax = Vector3.Max(pMax, obj.BoundsMax);
                        any = true;
                    }
                }
            }
            scene.VisibleRenderableCount = visCount;
            scene.TotalTriangles = tris;
            scene.InactiveOrDisabledCount = 0;
            if (any)
            {
                scene.BoundsMin = pMin;
                scene.BoundsMax = pMax;
                scene.FocusBoundsMin = pMin;
                scene.FocusBoundsMax = pMax;
                float r = Math.Max(0.5f, (pMax - pMin).Length() * 0.5f);
                scene.Radius = r;
                scene.FocusRadius = r;
            }
        }

        return scene;
    }

    public static SaladSceneData BuildScene(
        AssetsFileService service,
        IReadOnlyList<OpenAssetsDocument> docs,
        IProgress<(int Current, int Total, string Status)>? progress = null,
        CancellationToken cancellationToken = default,
        OpenAssetsDocument? targetSceneDoc = null,
        int maxTextureDimension = 1024)
        => BuildSceneCore(service, docs, progress, cancellationToken, targetSceneDoc, maxTextureDimension, allowedGoIds: null, forceRootGoId: 0);

    private static SaladSceneData BuildSceneCore(
        AssetsFileService service,
        IReadOnlyList<OpenAssetsDocument> docs,
        IProgress<(int Current, int Total, string Status)>? progress,
        CancellationToken cancellationToken,
        OpenAssetsDocument? targetSceneDoc,
        int maxTextureDimension,
        HashSet<long>? allowedGoIds,
        long forceRootGoId)
    {
        var scene = new SaladSceneData();
        if (docs.Count == 0)
            return scene;

        var openDocsByName = new Dictionary<string, OpenAssetsDocument>(StringComparer.OrdinalIgnoreCase);
        var entryMaps = new Dictionary<OpenAssetsDocument, Dictionary<long, AssetEntry>>();

        Dictionary<long, AssetEntry> GetEntryMap(OpenAssetsDocument d)
        {
            if (!entryMaps.TryGetValue(d, out var map))
            {
                map = new Dictionary<long, AssetEntry>(d.Entries.Count);
                foreach (var e in d.Entries)
                    map[e.PathId] = e;
                entryMaps[d] = map;
            }
            return map;
        }

        foreach (var d in docs)
        {
            string name = Path.GetFileName(string.IsNullOrEmpty(d.BundleEntryName) ? d.FilePath : d.BundleEntryName);
            openDocsByName.TryAdd(name, d);
            GetEntryMap(d);
        }

        var gameObjectEntries = new List<(OpenAssetsDocument Doc, AssetEntry Entry)>();
        var sceneSourceDocs = targetSceneDoc != null ? (IReadOnlyList<OpenAssetsDocument>)new[] { targetSceneDoc } : docs;
        foreach (var doc in sceneSourceDocs)
        {
            foreach (var entry in doc.Entries)
            {
                if (!entry.IsRemoved &&
                    string.Equals(entry.TypeName, "GameObject", StringComparison.OrdinalIgnoreCase) &&
                    (allowedGoIds == null || allowedGoIds.Contains(entry.PathId)))
                {
                    gameObjectEntries.Add((doc, entry));
                }
            }
        }

        int total = gameObjectEntries.Count;
        var transformLocalCache = new Dictionary<string, LocalTransformInfo>(StringComparer.OrdinalIgnoreCase);
        var transformWorldCache = new Dictionary<string, (Matrix4x4 WorldUnity, bool ActiveInHierarchy)>(StringComparer.OrdinalIgnoreCase);
        var goActiveCache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var materialCache = scene.Materials;
        var meshCache = scene.Meshes;
        var pendingTextures = new Dictionary<string, (OpenAssetsDocument Doc, long PathId, List<SceneMaterialInfo> Materials)>(StringComparer.OrdinalIgnoreCase);
        var failedSprites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var spriteMetaCache = new Dictionary<string, (string Name, float Rx, float Ry, float Rw, float Rh, float Ppu, float PivotX, float PivotY, OpenAssetsDocument TexDoc, long TexPathId)>(StringComparer.OrdinalIgnoreCase);
        var spriteAtlasCache = new Dictionary<string, (byte[]? Bgra, int W, int H)>(StringComparer.OrdinalIgnoreCase);

        bool GetGoActive(OpenAssetsDocument d, long goPathId)
        {
            if (forceRootGoId != 0 && ReferenceEquals(d, targetSceneDoc) && goPathId == forceRootGoId)
                return true;
            string goKey = $"{GetDocKey(d)}#{goPathId}";
            if (goActiveCache.TryGetValue(goKey, out bool cached))
                return cached;

            bool act = true;
            var field = service.GetAssetBaseField(d, goPathId);
            if (field != null)
                act = ReadBoolLike(field["m_IsActive"], defaultValue: true);
            goActiveCache[goKey] = act;
            return act;
        }

        int reportStep = total > 400 ? 30 : (total > 80 ? 10 : 1);
        var visibleBoundsSamples = new List<(Vector3 Center, Vector3 Min, Vector3 Max)>();

        Vector3 sceneMin = new(float.MaxValue, float.MaxValue, float.MaxValue);
        Vector3 sceneMax = new(float.MinValue, float.MinValue, float.MinValue);
        bool hasAnyBounds = false;

        for (int idx = 0; idx < gameObjectEntries.Count; idx++)
        {
            if (cancellationToken.IsCancellationRequested)
                break;

            var (doc, entry) = gameObjectEntries[idx];
            if (progress != null && (idx == 0 || idx == total - 1 || idx % reportStep == 0))
                progress.Report((idx + 1, total, $"Reading scene objects ({idx + 1}/{total})..."));

            var goField = service.GetAssetBaseField(doc, entry.PathId);
            if (goField == null)
                continue;

            string goName = !goField["m_Name"].IsDummy && !string.IsNullOrWhiteSpace(goField["m_Name"].AsString)
                ? goField["m_Name"].AsString!
                : entry.Name;

            bool isActiveSelf = ReadBoolLike(goField["m_IsActive"], defaultValue: true);
            goActiveCache[$"{GetDocKey(doc)}#{entry.PathId}"] = (forceRootGoId != 0 && ReferenceEquals(doc, targetSceneDoc) && entry.PathId == forceRootGoId) || isActiveSelf;

            var compField = goField["m_Component"];
            var compArray = compField.IsDummy ? AssetTypeValueField.DUMMY_FIELD : compField["Array"];
            if (compArray.IsDummy || compArray.Children == null)
                continue;

            long transformId = 0;
            AssetTypeValueField? meshFilterField = null;
            AssetTypeValueField? meshRendererField = null;
            AssetTypeValueField? skinnedRendererField = null;
            AssetTypeValueField? spriteRendererField = null;
            List<AttachedComponentInfo>? attachedPhysics = null;

            foreach (var item in compArray.Children)
            {
                var pptr = item["component"];
                if (pptr.IsDummy)
                    pptr = item["second"]; // Unity 3.5 ComponentPair
                if (pptr.IsDummy)
                    continue;

                int fileId = pptr["m_FileID"].IsDummy ? 0 : pptr["m_FileID"].AsInt;
                long compId = pptr["m_PathID"].IsDummy ? 0 : pptr["m_PathID"].AsLong;
                if (compId == 0)
                    continue;

                var compDoc = ResolveDoc(service, doc, fileId, openDocsByName);
                if (compDoc == null)
                    continue;

                if (!GetEntryMap(compDoc).TryGetValue(compId, out var compEntry))
                    continue;

                string ct = compEntry.TypeName;
                if (transformId == 0 &&
                    (string.Equals(ct, "Transform", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(ct, "RectTransform", StringComparison.OrdinalIgnoreCase)))
                {
                    if (ReferenceEquals(compDoc, doc))
                        transformId = compId;
                }
                else if (meshFilterField == null && string.Equals(ct, "MeshFilter", StringComparison.OrdinalIgnoreCase))
                {
                    meshFilterField = service.GetAssetBaseField(compDoc, compId);
                }
                else if (meshRendererField == null && string.Equals(ct, "MeshRenderer", StringComparison.OrdinalIgnoreCase))
                {
                    meshRendererField = service.GetAssetBaseField(compDoc, compId);
                }
                else if (skinnedRendererField == null && string.Equals(ct, "SkinnedMeshRenderer", StringComparison.OrdinalIgnoreCase))
                {
                    skinnedRendererField = service.GetAssetBaseField(compDoc, compId);
                }
                else if (spriteRendererField == null && string.Equals(ct, "SpriteRenderer", StringComparison.OrdinalIgnoreCase))
                {
                    spriteRendererField = service.GetAssetBaseField(compDoc, compId);
                }
                else if (ComponentEditService.IsEssentialTypeName(ct))
                {
                    attachedPhysics ??= new List<AttachedComponentInfo>();
                    attachedPhysics.Add(ComponentEditService.ReadSingleComponentInfo(service, compDoc, compId, fileId, compEntry));
                }
            }

            if (transformId == 0)
                continue;

            var (worldUnity, activeInHierarchy, parentDoc, parentId) = ComputeWorldMatrixAndActivity(
                service,
                doc,
                transformId,
                openDocsByName,
                GetGoActive,
                transformLocalCache,
                transformWorldCache);

            Matrix4x4 transformWorldGl = UnityToRightHanded * worldUnity * UnityToRightHanded;
            Vector3 transformPos = transformWorldGl.Translation;

            string? meshKey = null;
            OpenAssetsDocument? meshDocResolved = null;
            long meshPathIdResolved = 0;
            string meshNameResolved = string.Empty;
            bool isRendererEnabled = true;
            bool isStaticBatched = false;
            bool isSprite = false;
            int firstSubMesh = 0;
            int subMeshCount = 0;
            int[]? subsetIndices = null;
            Matrix4x4 renderWorldGl = transformWorldGl;
            var subMeshMatKeys = new List<string?>();

            AssetTypeValueField? activeRenderer = null;
            AssetTypeValueField? meshPPtr = null;

            if (meshFilterField != null && meshRendererField != null)
            {
                activeRenderer = meshRendererField;
                meshPPtr = meshFilterField["m_Mesh"];
            }
            else if (skinnedRendererField != null)
            {
                activeRenderer = skinnedRendererField;
                meshPPtr = skinnedRendererField["m_Mesh"];
            }

            if (activeRenderer != null && meshPPtr != null && !meshPPtr.IsDummy)
            {
                isRendererEnabled = ReadBoolLike(activeRenderer["m_Enabled"], defaultValue: true);

                // Detect Unity static batching (modern m_StaticBatchInfo or legacy m_SubsetIndices).
                var batchInfo = activeRenderer["m_StaticBatchInfo"];
                if (!batchInfo.IsDummy && !batchInfo["subMeshCount"].IsDummy && batchInfo["subMeshCount"].AsInt > 0)
                {
                    isStaticBatched = true;
                    firstSubMesh = batchInfo["firstSubMesh"].IsDummy ? 0 : batchInfo["firstSubMesh"].AsInt;
                    subMeshCount = batchInfo["subMeshCount"].AsInt;
                }
                else
                {
                    var subsetField = activeRenderer["m_SubsetIndices"];
                    var subsetArr = subsetField.IsDummy ? AssetTypeValueField.DUMMY_FIELD : subsetField["Array"];
                    if (!subsetArr.IsDummy && subsetArr.Children != null && subsetArr.Children.Count > 0)
                    {
                        isStaticBatched = true;
                        subsetIndices = new int[subsetArr.Children.Count];
                        for (int si = 0; si < subsetArr.Children.Count; si++)
                            subsetIndices[si] = (int)subsetArr.Children[si].AsUInt;
                    }
                }

                if (isStaticBatched)
                {
                    renderWorldGl = Matrix4x4.Identity;
                    var batchRootPtr = activeRenderer["m_StaticBatchRoot"];
                    if (!batchRootPtr.IsDummy)
                    {
                        int brFileId = batchRootPtr["m_FileID"].IsDummy ? 0 : batchRootPtr["m_FileID"].AsInt;
                        long brPathId = batchRootPtr["m_PathID"].IsDummy ? 0 : batchRootPtr["m_PathID"].AsLong;
                        if (brPathId != 0)
                        {
                            var brDoc = ResolveDoc(service, doc, brFileId, openDocsByName);
                            if (brDoc != null)
                            {
                                var (brWorldUnity, _, _, _) = ComputeWorldMatrixAndActivity(
                                    service, brDoc, brPathId, openDocsByName, GetGoActive, transformLocalCache, transformWorldCache);
                                renderWorldGl = UnityToRightHanded * brWorldUnity * UnityToRightHanded;
                            }
                        }
                    }
                }

                int mFileId = meshPPtr["m_FileID"].IsDummy ? 0 : meshPPtr["m_FileID"].AsInt;
                long mPathId = meshPPtr["m_PathID"].IsDummy ? 0 : meshPPtr["m_PathID"].AsLong;
                if (mPathId != 0)
                {
                    var meshDoc = ResolveDoc(service, doc, mFileId, openDocsByName);
                    if (meshDoc != null)
                    {
                        string key = $"{GetDocKey(meshDoc)}#{mPathId}";
                        if (!meshCache.TryGetValue(key, out var meshData))
                        {
                            var mf = service.GetAssetBaseField(meshDoc, mPathId);
                            if (mf != null && MeshExportService.TryExtractPreviewData(meshDoc, mf, out meshData, out _))
                                meshCache[key] = meshData!;
                        }
                        if (meshCache.TryGetValue(key, out var foundMesh))
                        {
                            meshKey = key;
                            meshDocResolved = meshDoc;
                            meshPathIdResolved = mPathId;
                            meshNameResolved = foundMesh.Name;
                        }
                    }
                }

                if (meshKey != null)
                {
                    var matsField = activeRenderer["m_Materials"];
                    var matsArr = matsField.IsDummy ? AssetTypeValueField.DUMMY_FIELD : matsField["Array"];
                    if (!matsArr.IsDummy && matsArr.Children != null)
                    {
                        foreach (var matPtr in matsArr.Children)
                        {
                            int matFileId = matPtr["m_FileID"].IsDummy ? 0 : matPtr["m_FileID"].AsInt;
                            long matPathId = matPtr["m_PathID"].IsDummy ? 0 : matPtr["m_PathID"].AsLong;
                            if (matPathId == 0)
                            {
                                subMeshMatKeys.Add(null);
                                continue;
                            }

                            var matDoc = ResolveDoc(service, doc, matFileId, openDocsByName);
                            if (matDoc == null)
                            {
                                subMeshMatKeys.Add(null);
                                continue;
                            }

                            string matKey = $"{GetDocKey(matDoc)}#{matPathId}";
                            if (!materialCache.ContainsKey(matKey))
                            {
                                var matInfo = ReadMaterialInfoDeferred(
                                    service, matDoc, matPathId, matKey, openDocsByName, GetEntryMap, pendingTextures);
                                materialCache[matKey] = matInfo;
                            }
                            subMeshMatKeys.Add(matKey);
                        }
                    }
                }
            }
            else if (spriteRendererField != null)
            {
                isRendererEnabled = ReadBoolLike(spriteRendererField["m_Enabled"], defaultValue: true);
                var spPtr = spriteRendererField["m_Sprite"];
                if (!spPtr.IsDummy)
                {
                    int spFileId = spPtr["m_FileID"].IsDummy ? 0 : spPtr["m_FileID"].AsInt;
                    long spPathId = spPtr["m_PathID"].IsDummy ? 0 : spPtr["m_PathID"].AsLong;
                    if (spPathId != 0)
                    {
                        var spDoc = ResolveDoc(service, doc, spFileId, openDocsByName);
                        if (spDoc != null && BuildSpriteQuad(service, spDoc, spPathId, spriteRendererField, scene, openDocsByName, failedSprites, spriteMetaCache, spriteAtlasCache, out string spMeshKey, out string spMatKey, out string spName))
                        {
                            isSprite = true;
                            meshKey = spMeshKey;
                            meshDocResolved = spDoc;
                            meshPathIdResolved = spPathId;
                            meshNameResolved = spName;
                            subMeshMatKeys.Add(spMatKey);
                        }
                    }
                }
            }

            Vector3 objMin = transformPos;
            Vector3 objMax = transformPos;
            int activeTriCount = 0;
            bool isVisible = activeInHierarchy && isRendererEnabled;

            if (meshKey != null && meshCache.TryGetValue(meshKey, out var preview))
            {
                int subLen = Math.Max(1, preview.SubMeshTriangleStarts.Length);
                var activeSubIndices = GetActiveSubMeshIndicesForSpec(subLen, firstSubMesh, subMeshCount, subsetIndices);
                ComputeActiveSubMeshBounds(preview, activeSubIndices, renderWorldGl, out objMin, out objMax, out activeTriCount);

                scene.RenderableCount++;
                if (isStaticBatched)
                    scene.StaticBatchedCount++;

                if (isVisible)
                {
                    scene.VisibleRenderableCount++;
                    scene.TotalTriangles += activeTriCount;

                    if (IsFiniteVec(objMin) && IsFiniteVec(objMax))
                    {
                        sceneMin = Vector3.Min(sceneMin, objMin);
                        sceneMax = Vector3.Max(sceneMax, objMax);
                        hasAnyBounds = true;
                        visibleBoundsSamples.Add(((objMin + objMax) * 0.5f, objMin, objMax));
                    }
                }
                else
                {
                    scene.InactiveOrDisabledCount++;
                }
            }

            string trKey = $"{GetDocKey(doc)}#{transformId}";
            transformLocalCache.TryGetValue(trKey, out var selfLocal);
            Matrix4x4 parentWorldUnity = Matrix4x4.Identity;
            if (parentDoc != null && parentId != 0)
            {
                string pKey = $"{GetDocKey(parentDoc)}#{parentId}";
                if (transformWorldCache.TryGetValue(pKey, out var pw))
                    parentWorldUnity = pw.WorldUnity;
            }

            var renderObj = new SceneRenderObject
            {
                SourceDoc = doc,
                GameObjectPathId = entry.PathId,
                TransformPathId = transformId,
                ParentTransformPathId = parentId,
                ParentTransformDocKey = parentDoc != null ? GetDocKey(parentDoc) : string.Empty,
                Name = goName,
                IsActiveSelf = isActiveSelf,
                IsActiveInHierarchy = activeInHierarchy,
                IsRendererEnabled = isRendererEnabled,
                IsStaticBatched = isStaticBatched,
                IsSprite = isSprite,
                MeshKey = meshKey,
                MeshDoc = meshDocResolved,
                MeshPathId = meshPathIdResolved,
                MeshName = meshNameResolved,
                FirstSubMesh = firstSubMesh,
                SubMeshCount = subMeshCount,
                SubsetIndices = subsetIndices,
                LocalPosition = selfLocal.Pos,
                LocalRotation = selfLocal.Rot,
                LocalScale = selfLocal.Scale,
                InitialLocalPosition = selfLocal.Pos,
                InitialLocalRotation = selfLocal.Rot,
                InitialLocalScale = selfLocal.Scale,
                ParentWorldUnity = parentWorldUnity,
                WorldUnity = worldUnity,
                InitialTransformWorldGl = transformWorldGl,
                InitialRenderWorldGl = renderWorldGl,
                WorldMatrix = renderWorldGl,
                TransformPosition = transformPos,
                BoundsMin = objMin,
                BoundsMax = objMax,
                ActiveTriangleCount = activeTriCount,
                IsVisible = isVisible
            };
            renderObj.SubMeshMaterialKeys.AddRange(subMeshMatKeys);
            if (attachedPhysics != null)
                renderObj.AttachedComponents.AddRange(attachedPhysics);
            scene.Objects.Add(renderObj);
        }

        // Link parent-child hierarchy references for fast live transform propagation.
        var byTransformKey = new Dictionary<string, SceneRenderObject>(scene.Objects.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var obj in scene.Objects)
            byTransformKey[$"{GetDocKey(obj.SourceDoc)}#{obj.TransformPathId}"] = obj;
        foreach (var obj in scene.Objects)
        {
            if (obj.ParentTransformPathId != 0 && !string.IsNullOrEmpty(obj.ParentTransformDocKey))
            {
                string pKey = $"{obj.ParentTransformDocKey}#{obj.ParentTransformPathId}";
                if (byTransformKey.TryGetValue(pKey, out var parentObj) && !ReferenceEquals(parentObj, obj))
                    parentObj.Children.Add(obj);
            }
        }

        // Phase 2: Fast direct BGRA32 texture decoding (releases _managerLock before pixel decompression).
        int texTotal = pendingTextures.Count;
        int texIdx = 0;
        foreach (var (texKey, req) in pendingTextures)
        {
            if (cancellationToken.IsCancellationRequested)
                break;

            texIdx++;
            if (progress != null && (texIdx == 1 || texIdx == texTotal || texIdx % 8 == 0))
                progress.Report((texIdx, texTotal, $"Decoding textures ({texIdx}/{texTotal})..."));

            if (service.TryDecodeTextureBgra32(req.Doc, req.PathId, maxTextureDimension, out byte[] bgra, out int tw, out int th, out _))
            {
                scene.Textures[texKey] = new SceneTextureData { BgraBytes = bgra, Width = tw, Height = th };
                scene.DecodedTextureCount++;

                string label = GetEntryMap(req.Doc).TryGetValue(req.PathId, out var texEntry)
                    ? $"{texEntry.Name} ({req.Doc.FileName}#{req.PathId})"
                    : $"{req.Doc.FileName}#{req.PathId}";

                foreach (var m in req.Materials)
                {
                    m.TextureKey = texKey;
                    m.TextureDoc = req.Doc;
                    m.TexturePathId = req.PathId;
                    m.TextureLabel = label;
                }
            }
            else
            {
                scene.FailedTextureCount++;
                string label = $"DECODE_FAILED ({req.Doc.FileName}#{req.PathId})";
                foreach (var m in req.Materials)
                {
                    m.TextureDoc = req.Doc;
                    m.TexturePathId = req.PathId;
                    m.TextureLabel = label;
                }
            }
        }

        if (hasAnyBounds)
        {
            scene.BoundsMin = sceneMin;
            scene.BoundsMax = sceneMax;
            scene.Radius = Math.Max(1f, (sceneMax - sceneMin).Length() * 0.5f);
            ComputeFocusBounds(visibleBoundsSamples, sceneMin, sceneMax, out var fMin, out var fMax);
            scene.FocusBoundsMin = fMin;
            scene.FocusBoundsMax = fMax;
            scene.FocusRadius = Math.Max(1f, (fMax - fMin).Length() * 0.5f);
        }

        return scene;
    }

    private static bool BuildSpriteQuad(
        AssetsFileService service,
        OpenAssetsDocument spDoc,
        long spPathId,
        AssetTypeValueField spriteRendererField,
        SaladSceneData scene,
        Dictionary<string, OpenAssetsDocument> openDocsByName,
        HashSet<string> failedSprites,
        Dictionary<string, (string Name, float Rx, float Ry, float Rw, float Rh, float Ppu, float PivotX, float PivotY, OpenAssetsDocument TexDoc, long TexPathId)> spriteMetaCache,
        Dictionary<string, (byte[]? Bgra, int W, int H)> spriteAtlasCache,
        out string meshKey,
        out string matKey,
        out string spriteName)
    {
        meshKey = string.Empty;
        matKey = string.Empty;
        spriteName = "Sprite";

        string baseKey = $"SPRITE::{GetDocKey(spDoc)}#{spPathId}";
        if (failedSprites.Contains(baseKey))
            return false;

        try
        {
            if (!spriteMetaCache.TryGetValue(baseKey, out var meta))
            {
                var root = service.GetAssetBaseField(spDoc, spPathId);
                if (root == null)
                {
                    failedSprites.Add(baseKey);
                    return false;
                }

                string sName = root["m_Name"].IsDummy ? $"Sprite #{spPathId}" : (root["m_Name"].AsString ?? $"Sprite #{spPathId}");
                float ppuVal = root["m_PixelsToUnits"].IsDummy ? 100f : root["m_PixelsToUnits"].AsFloat;
                var rectField = root["m_Rect"];
                var rd = root["m_RD"];
                var rdRect = rd.IsDummy ? AssetTypeValueField.DUMMY_FIELD : rd["textureRect"];

                float rx = 0, ry = 0, rw = 0, rh = 0;
                if (!rdRect.IsDummy && rdRect["width"].AsFloat > 0 && rdRect["height"].AsFloat > 0)
                {
                    rx = rdRect["x"].AsFloat;
                    ry = rdRect["y"].AsFloat;
                    rw = rdRect["width"].AsFloat;
                    rh = rdRect["height"].AsFloat;
                }
                else if (!rectField.IsDummy)
                {
                    rx = rectField["x"].AsFloat;
                    ry = rectField["y"].AsFloat;
                    rw = rectField["width"].AsFloat;
                    rh = rectField["height"].AsFloat;
                }

                float pivX = 0.5f, pivY = 0.5f;
                var pivotField = root["m_Pivot"];
                if (!pivotField.IsDummy)
                {
                    if (!pivotField["x"].IsDummy) pivX = pivotField["x"].AsFloat;
                    if (!pivotField["y"].IsDummy) pivY = pivotField["y"].AsFloat;
                }

                int texFileId = !rd.IsDummy && !rd["texture"].IsDummy ? rd["texture"]["m_FileID"].AsInt : 0;
                long texPathId = !rd.IsDummy && !rd["texture"].IsDummy ? rd["texture"]["m_PathID"].AsLong : 0;
                var texDoc = texPathId != 0 ? ResolveDoc(service, spDoc, texFileId, openDocsByName) : null;
                if (texDoc == null || rw <= 0 || rh <= 0)
                {
                    failedSprites.Add(baseKey);
                    return false;
                }

                meta = (sName, rx, ry, rw, rh, ppuVal, pivX, pivY, texDoc, texPathId);
                spriteMetaCache[baseKey] = meta;
            }

            spriteName = meta.Name;
            string texKey = $"{baseKey}::TEX";
            if (!scene.Textures.ContainsKey(texKey))
            {
                string atlasKey = $"{GetDocKey(meta.TexDoc)}#{meta.TexPathId}";
                if (!spriteAtlasCache.TryGetValue(atlasKey, out var atlas))
                {
                    if (service.TryDecodeTextureBgra32(meta.TexDoc, meta.TexPathId, 0, out byte[] fullBgra, out int aw, out int ah, out _))
                        atlas = (fullBgra, aw, ah);
                    else
                        atlas = (null, 0, 0);
                    spriteAtlasCache[atlasKey] = atlas;
                }

                if (atlas.Bgra == null || atlas.W <= 0 || atlas.H <= 0)
                {
                    failedSprites.Add(baseKey);
                    return false;
                }

                // atlas.Bgra is bottom-to-top (row 0 = V 0.0), matching Unity's m_Rect/textureRect directly!
                int left = Math.Clamp((int)Math.Round(meta.Rx), 0, Math.Max(0, atlas.W - 1));
                int bottomRow = Math.Clamp((int)Math.Round(meta.Ry), 0, Math.Max(0, atlas.H - 1));
                int cw = Math.Clamp((int)Math.Round(meta.Rw), 1, atlas.W - left);
                int ch = Math.Clamp((int)Math.Round(meta.Rh), 1, atlas.H - bottomRow);

                byte[] cropBgra;
                if (left == 0 && bottomRow == 0 && cw == atlas.W && ch == atlas.H)
                {
                    cropBgra = atlas.Bgra;
                }
                else
                {
                    cropBgra = new byte[cw * ch * 4];
                    int srcStride = atlas.W * 4;
                    int dstStride = cw * 4;
                    for (int y = 0; y < ch; y++)
                        Buffer.BlockCopy(atlas.Bgra, (bottomRow + y) * srcStride + left * 4, cropBgra, y * dstStride, dstStride);
                }

                scene.Textures[texKey] = new SceneTextureData { BgraBytes = cropBgra, Width = cw, Height = ch };
                scene.DecodedTextureCount++;
            }

            bool flipX = ReadBoolLike(spriteRendererField["m_FlipX"], false);
            bool flipY = ReadBoolLike(spriteRendererField["m_FlipY"], false);

            Vector4 tint = Vector4.One;
            var colField = spriteRendererField["m_Color"];
            if (!colField.IsDummy)
            {
                tint = new Vector4(
                    Math.Clamp(colField["r"].AsFloat, 0f, 1f),
                    Math.Clamp(colField["g"].AsFloat, 0f, 1f),
                    Math.Clamp(colField["b"].AsFloat, 0f, 1f),
                    Math.Clamp(colField["a"].AsFloat, 0f, 1f));
            }

            meshKey = $"{baseKey}::fx{(flipX ? 1 : 0)}fy{(flipY ? 1 : 0)}";
            if (!scene.Meshes.ContainsKey(meshKey))
            {
                float ppu = meta.Ppu > 0.001f ? meta.Ppu : 100f;
                float w = Math.Max(0.01f, meta.Rw / ppu);
                float h = Math.Max(0.01f, meta.Rh / ppu);
                float left = -meta.PivotX * w;
                float right = left + w;
                float bottom = -meta.PivotY * h;
                float top = bottom + h;

                float u0 = flipX ? 0f : 1f;
                float u1 = flipX ? 1f : 0f;
                float v0 = flipY ? 1f : 0f;
                float v1 = flipY ? 0f : 1f;

                scene.Meshes[meshKey] = new MeshPreviewData
                {
                    Name = meta.Name,
                    Vertices = new[]
                    {
                        new Vector3(left, bottom, 0f),
                        new Vector3(right, bottom, 0f),
                        new Vector3(right, top, 0f),
                        new Vector3(left, top, 0f)
                    },
                    Normals = new[]
                    {
                        Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ
                    },
                    Uv0 = new[]
                    {
                        new Vector2(u0, v0),
                        new Vector2(u1, v0),
                        new Vector2(u1, v1),
                        new Vector2(u0, v1)
                    },
                    TriangleIndices = new[] { 0, 1, 2, 0, 2, 3 },
                    SubMeshTriangleStarts = new[] { 0 },
                    SubMeshCount = 1
                };
            }

            matKey = $"{baseKey}::MAT::{tint.X:F2},{tint.Y:F2},{tint.Z:F2},{tint.W:F2}";
            if (!scene.Materials.ContainsKey(matKey))
            {
                scene.Materials[matKey] = new SceneMaterialInfo
                {
                    Key = matKey,
                    Name = $"Sprite ({meta.Name})",
                    SourceDoc = spDoc,
                    MaterialPathId = spPathId,
                    Color = tint,
                    TextureKey = scene.Textures.ContainsKey(texKey) ? texKey : null,
                    TextureDoc = spDoc,
                    TexturePathId = spPathId,
                    TextureLabel = $"{meta.Name} ({spDoc.FileName}#{spPathId})"
                };
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Casts a world-space ray against visible renderable objects (broadphase AABB + narrowphase
    /// Moller-Trumbore triangle intersection limited to each object's active submeshes).
    /// </summary>
    public static SceneRenderObject? TryPickObject(SaladSceneData scene, Vector3 rayOrigin, Vector3 rayDirection)
    {
        if (rayDirection.LengthSquared() < 1e-10f)
            return null;

        Vector3 dir = Vector3.Normalize(rayDirection);
        SceneRenderObject? bestObj = null;
        float bestT = float.MaxValue;

        foreach (var obj in scene.Objects)
        {
            if (!obj.IsVisible || !obj.HasMesh || obj.MeshKey == null)
                continue;

            var pad = new Vector3(0.02f);
            if (!RayIntersectsAabb(rayOrigin, dir, obj.BoundsMin - pad, obj.BoundsMax + pad, out float tBox) || tBox > bestT)
                continue;

            if (!scene.Meshes.TryGetValue(obj.MeshKey, out var mesh))
                continue;

            if (!Matrix4x4.Invert(obj.WorldMatrix, out var invWorld))
                continue;

            Vector3 localOrigin = Vector3.Transform(rayOrigin, invWorld);
            Vector3 localDirRaw = Vector3.TransformNormal(dir, invWorld);
            if (localDirRaw.LengthSquared() < 1e-12f)
                continue;
            Vector3 localDir = Vector3.Normalize(localDirRaw);

            int subLen = Math.Max(1, mesh.SubMeshTriangleStarts.Length);
            var activeSubIndices = GetActiveSubMeshIndices(obj, subLen);
            var tris = mesh.TriangleIndices;
            var verts = mesh.Vertices;

            foreach (int s in activeSubIndices)
            {
                int start = s < mesh.SubMeshTriangleStarts.Length ? mesh.SubMeshTriangleStarts[s] : 0;
                int end = (s + 1 < mesh.SubMeshTriangleStarts.Length) ? mesh.SubMeshTriangleStarts[s + 1] : tris.Length;

                for (int t = start; t + 2 < end && t + 2 < tris.Length; t += 3)
                {
                    int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                    if ((uint)i0 >= (uint)verts.Length || (uint)i1 >= (uint)verts.Length || (uint)i2 >= (uint)verts.Length)
                        continue;

                    if (RayIntersectsTriangle(localOrigin, localDir, verts[i0], verts[i1], verts[i2], out float localT))
                    {
                        Vector3 hitWorld = Vector3.Transform(localOrigin + localDir * localT, obj.WorldMatrix);
                        float worldT = Vector3.Dot(hitWorld - rayOrigin, dir);
                        if (worldT > 0.001f && worldT < bestT)
                        {
                            bestT = worldT;
                            bestObj = obj;
                        }
                    }
                }
            }
        }

        return bestObj;
    }

    private static bool RayIntersectsAabb(Vector3 origin, Vector3 dir, Vector3 min, Vector3 max, out float tNear)
    {
        tNear = 0f;
        float tFar = float.MaxValue;

        if (!SlabTest(origin.X, dir.X, min.X, max.X, ref tNear, ref tFar)) return false;
        if (!SlabTest(origin.Y, dir.Y, min.Y, max.Y, ref tNear, ref tFar)) return false;
        if (!SlabTest(origin.Z, dir.Z, min.Z, max.Z, ref tNear, ref tFar)) return false;
        return tFar >= 0f;

        static bool SlabTest(float o, float d, float lo, float hi, ref float near, ref float far)
        {
            if (MathF.Abs(d) < 1e-8f)
                return o >= lo && o <= hi;

            float invD = 1f / d;
            float t1 = (lo - o) * invD;
            float t2 = (hi - o) * invD;
            if (t1 > t2) (t1, t2) = (t2, t1);
            near = MathF.Max(near, t1);
            far = MathF.Min(far, t2);
            return near <= far;
        }
    }

    private static bool RayIntersectsTriangle(Vector3 orig, Vector3 dir, Vector3 v0, Vector3 v1, Vector3 v2, out float t)
    {
        t = 0f;
        const float eps = 1e-6f;
        Vector3 e1 = v1 - v0;
        Vector3 e2 = v2 - v0;
        Vector3 pvec = Vector3.Cross(dir, e2);
        float det = Vector3.Dot(e1, pvec);
        if (MathF.Abs(det) < eps)
            return false;

        float invDet = 1f / det;
        Vector3 tvec = orig - v0;
        float u = Vector3.Dot(tvec, pvec) * invDet;
        if (u < 0f || u > 1f)
            return false;

        Vector3 qvec = Vector3.Cross(tvec, e1);
        float v = Vector3.Dot(dir, qvec) * invDet;
        if (v < 0f || u + v > 1f)
            return false;

        float hitT = Vector3.Dot(e2, qvec) * invDet;
        if (hitT <= eps)
            return false;

        t = hitT;
        return true;
    }

    private static int[] GetActiveSubMeshIndicesForSpec(int meshSubCount, int firstSubMesh, int subMeshCount, int[]? subsetIndices)
    {
        if (subsetIndices != null && subsetIndices.Length > 0)
        {
            var valid = new List<int>(subsetIndices.Length);
            foreach (int idx in subsetIndices)
                if (idx >= 0 && idx < meshSubCount) valid.Add(idx);
            return valid.ToArray();
        }
        if (subMeshCount > 0)
        {
            int start = Math.Clamp(firstSubMesh, 0, meshSubCount);
            int end = Math.Min(start + subMeshCount, meshSubCount);
            var arr = new int[Math.Max(0, end - start)];
            for (int i = 0; i < arr.Length; i++) arr[i] = start + i;
            return arr;
        }
        var all = new int[meshSubCount];
        for (int i = 0; i < meshSubCount; i++) all[i] = i;
        return all;
    }

    private static void ComputeActiveSubMeshBounds(
        MeshPreviewData mesh,
        int[] activeSubIndices,
        Matrix4x4 world,
        out Vector3 min,
        out Vector3 max,
        out int triCount)
    {
        min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        triCount = 0;

        var tris = mesh.TriangleIndices;
        var verts = mesh.Vertices;
        bool anyVert = false;

        foreach (int s in activeSubIndices)
        {
            int start = s < mesh.SubMeshTriangleStarts.Length ? mesh.SubMeshTriangleStarts[s] : 0;
            int end = (s + 1 < mesh.SubMeshTriangleStarts.Length) ? mesh.SubMeshTriangleStarts[s + 1] : tris.Length;
            int subTris = Math.Max(0, (Math.Min(end, tris.Length) - start) / 3);
            triCount += subTris;

            int step = subTris > 1500 ? Math.Max(3, (subTris / 400) * 3) : 3;
            for (int t = start; t + 2 < end && t + 2 < tris.Length; t += step)
            {
                for (int k = 0; k < 3; k++)
                {
                    int idx = tris[t + k];
                    if ((uint)idx >= (uint)verts.Length) continue;
                    Vector3 p = Vector3.Transform(verts[idx], world);
                    if (!IsFiniteVec(p)) continue;
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                    anyVert = true;
                }
            }
        }

        if (!anyVert)
        {
            min = world.Translation;
            max = world.Translation;
        }
    }

    private static void ComputeFocusBounds(
        List<(Vector3 Center, Vector3 Min, Vector3 Max)> samples,
        Vector3 fullMin,
        Vector3 fullMax,
        out Vector3 focusMin,
        out Vector3 focusMax)
    {
        if (samples.Count <= 8)
        {
            focusMin = fullMin;
            focusMax = fullMax;
            return;
        }

        var xs = samples.Select(s => s.Center.X).OrderBy(v => v).ToArray();
        var ys = samples.Select(s => s.Center.Y).OrderBy(v => v).ToArray();
        var zs = samples.Select(s => s.Center.Z).OrderBy(v => v).ToArray();
        var median = new Vector3(xs[xs.Length / 2], ys[ys.Length / 2], zs[zs.Length / 2]);

        var dists = samples.Select(s => (s.Center - median).Length()).OrderBy(d => d).ToArray();
        float p85 = Math.Max(2f, dists[(int)(dists.Length * 0.85)]);
        float maxCenterDist = p85 * 3.5f;
        float maxExtent = p85 * 8f;

        focusMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        focusMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        bool any = false;

        foreach (var s in samples)
        {
            float size = (s.Max - s.Min).Length();
            if ((s.Center - median).Length() <= maxCenterDist && size <= maxExtent)
            {
                focusMin = Vector3.Min(focusMin, s.Min);
                focusMax = Vector3.Max(focusMax, s.Max);
                any = true;
            }
        }

        if (!any)
        {
            focusMin = fullMin;
            focusMax = fullMax;
        }
    }

    public static bool ApplyLocalTransformUpdate(
        AssetsFileService service,
        SaladSceneData scene,
        SceneRenderObject target,
        Vector3 newLocalPos,
        Quaternion newLocalRot,
        Vector3 newLocalScale,
        bool commitToDocument,
        out string? error)
    {
        error = null;

        if (!IsFiniteVec(newLocalPos))
            newLocalPos = target.LocalPosition;
        if (!float.IsFinite(newLocalRot.X) || !float.IsFinite(newLocalRot.Y) || !float.IsFinite(newLocalRot.Z) || !float.IsFinite(newLocalRot.W) || newLocalRot.LengthSquared() < 1e-10f)
            newLocalRot = Quaternion.Identity;
        else
            newLocalRot = Quaternion.Normalize(newLocalRot);
        if (!IsFiniteVec(newLocalScale))
            newLocalScale = target.LocalScale;

        target.LocalPosition = newLocalPos;
        target.LocalRotation = newLocalRot;
        target.LocalScale = newLocalScale;

        var visited = new HashSet<SceneRenderObject>();
        RecomputeSubtreeMatrices(scene, target, target.ParentWorldUnity, visited);

        if (commitToDocument)
        {
            return AssetObjectService.UpdateTransform(
                service,
                target.SourceDoc,
                target.TransformPathId,
                newLocalPos.X, newLocalPos.Y, newLocalPos.Z,
                newLocalRot.X, newLocalRot.Y, newLocalRot.Z, newLocalRot.W,
                newLocalScale.X, newLocalScale.Y, newLocalScale.Z,
                out error);
        }

        return true;
    }

    private static void RecomputeSubtreeMatrices(
        SaladSceneData scene,
        SceneRenderObject obj,
        Matrix4x4 parentWorldUnity,
        HashSet<SceneRenderObject> visited)
    {
        if (!visited.Add(obj))
            return;

        obj.ParentWorldUnity = parentWorldUnity;
        Matrix4x4 localUnity =
            Matrix4x4.CreateScale(obj.LocalScale) *
            Matrix4x4.CreateFromQuaternion(obj.LocalRotation) *
            Matrix4x4.CreateTranslation(obj.LocalPosition);
        Matrix4x4 worldUnity = localUnity * parentWorldUnity;
        obj.WorldUnity = worldUnity;

        Matrix4x4 transformWorldGl = UnityToRightHanded * worldUnity * UnityToRightHanded;
        obj.TransformPosition = transformWorldGl.Translation;

        if (obj.IsStaticBatched)
        {
            if (Matrix4x4.Invert(obj.InitialTransformWorldGl, out var invInit))
                obj.WorldMatrix = obj.InitialRenderWorldGl * invInit * transformWorldGl;
            else
                obj.WorldMatrix = obj.InitialRenderWorldGl;
        }
        else
        {
            obj.WorldMatrix = transformWorldGl;
        }

        if (obj.MeshKey != null && scene.Meshes.TryGetValue(obj.MeshKey, out var preview))
        {
            int subLen = Math.Max(1, preview.SubMeshTriangleStarts.Length);
            var activeSubIndices = GetActiveSubMeshIndicesForSpec(subLen, obj.FirstSubMesh, obj.SubMeshCount, obj.SubsetIndices);
            ComputeActiveSubMeshBounds(preview, activeSubIndices, obj.WorldMatrix, out var bMin, out var bMax, out _);
            obj.BoundsMin = bMin;
            obj.BoundsMax = bMax;
        }
        else
        {
            obj.BoundsMin = obj.TransformPosition;
            obj.BoundsMax = obj.TransformPosition;
        }

        for (int i = 0; i < obj.Children.Count; i++)
            RecomputeSubtreeMatrices(scene, obj.Children[i], worldUnity, visited);
    }

    public static Vector3 WorldGlPositionToLocalUnity(SceneRenderObject obj, Vector3 newWorldGlPos)
    {
        var newWorldUnity = new Vector3(-newWorldGlPos.X, newWorldGlPos.Y, newWorldGlPos.Z);
        if (Matrix4x4.Invert(obj.ParentWorldUnity, out var invParent))
            return Vector3.Transform(newWorldUnity, invParent);
        return newWorldUnity;
    }

    public static Quaternion ApplyGlWorldRotationDelta(
        SceneRenderObject obj,
        Quaternion startLocalRot,
        Vector3 axisGl,
        float angleRad)
    {
        if (axisGl.LengthSquared() < 1e-10f || MathF.Abs(angleRad) < 1e-7f)
            return startLocalRot;

        Vector3 axisUnity = Vector3.Normalize(new Vector3(-axisGl.X, axisGl.Y, axisGl.Z));
        Matrix4x4 deltaUnity = Matrix4x4.CreateFromAxisAngle(axisUnity, -angleRad);

        // Compose using Matrix4x4 row-vector multiplication to match Unity's local * parent hierarchy order.
        Matrix4x4 parentRotMat = ExtractPureRotationMatrix(obj.ParentWorldUnity);
        Matrix4x4 startLocalMat = Matrix4x4.CreateFromQuaternion(
            startLocalRot.LengthSquared() < 1e-10f ? Quaternion.Identity : Quaternion.Normalize(startLocalRot));
        Matrix4x4 newWorldRotMat = startLocalMat * parentRotMat * deltaUnity;

        Matrix4x4 newLocalRotMat = Matrix4x4.Invert(parentRotMat, out var invParentRot)
            ? newWorldRotMat * invParentRot
            : newWorldRotMat;

        Quaternion result = Quaternion.CreateFromRotationMatrix(ExtractPureRotationMatrix(newLocalRotMat));
        return result.LengthSquared() < 1e-10f ? Quaternion.Identity : Quaternion.Normalize(result);
    }

    public static Matrix4x4 ExtractPureRotationMatrix(Matrix4x4 m)
    {
        Vector3 r0 = new(m.M11, m.M12, m.M13);
        Vector3 r1 = new(m.M21, m.M22, m.M23);
        Vector3 r2 = new(m.M31, m.M32, m.M33);

        float l0 = r0.Length();
        float l1 = r1.Length();
        float l2 = r2.Length();

        r0 = l0 > 1e-6f ? r0 / l0 : Vector3.UnitX;
        r1 = l1 > 1e-6f ? r1 / l1 : Vector3.UnitY;
        r2 = l2 > 1e-6f ? r2 / l2 : Vector3.UnitZ;

        // Re-orthogonalize (Gram-Schmidt) and preserve right-handed basis for CreateFromRotationMatrix.
        r1 -= r0 * Vector3.Dot(r1, r0);
        float len1 = r1.Length();
        r1 = len1 > 1e-6f ? r1 / len1 : Vector3.UnitY;
        r2 = Vector3.Cross(r0, r1);
        float len2 = r2.Length();
        r2 = len2 > 1e-6f ? r2 / len2 : Vector3.UnitZ;

        return new Matrix4x4(
            r0.X, r0.Y, r0.Z, 0f,
            r1.X, r1.Y, r1.Z, 0f,
            r2.X, r2.Y, r2.Z, 0f,
            0f,   0f,   0f,   1f);
    }

    public static Vector3 QuaternionToEulerDegrees(Quaternion q)
    {
        q = q.LengthSquared() < 1e-10f ? Quaternion.Identity : Quaternion.Normalize(q);
        Matrix4x4 m = Matrix4x4.CreateFromQuaternion(q);

        // Inverse of Quaternion.CreateFromYawPitchRoll(yawY, pitchX, rollZ) in System.Numerics row-vector form:
        // m.M32 = -sin(pitchX)
        float sinP = Math.Clamp(-m.M32, -1f, 1f);
        float pitch = MathF.Asin(sinP);
        float yaw;
        float roll;

        if (MathF.Abs(sinP) < 0.9999f)
        {
            yaw = MathF.Atan2(m.M31, m.M33);
            roll = MathF.Atan2(m.M12, m.M22);
        }
        else
        {
            yaw = MathF.Atan2(-m.M13, m.M11);
            roll = 0f;
        }

        const float radToDeg = 180f / MathF.PI;
        return new Vector3(pitch * radToDeg, yaw * radToDeg, roll * radToDeg);
    }

    public static Quaternion EulerDegreesToQuaternion(Vector3 eulerDeg)
    {
        const float degToRad = MathF.PI / 180f;
        var q = Quaternion.CreateFromYawPitchRoll(
            eulerDeg.Y * degToRad,
            eulerDeg.X * degToRad,
            eulerDeg.Z * degToRad);
        return q.LengthSquared() < 1e-10f ? Quaternion.Identity : Quaternion.Normalize(q);
    }

    private readonly record struct LocalTransformInfo(
        Matrix4x4 Local,
        Vector3 Pos,
        Quaternion Rot,
        Vector3 Scale,
        long GameObjectPathId,
        OpenAssetsDocument? ParentDoc,
        long ParentId);

    private static (Matrix4x4 WorldUnity, bool ActiveInHierarchy, OpenAssetsDocument? ParentDoc, long ParentId) ComputeWorldMatrixAndActivity(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long transformId,
        Dictionary<string, OpenAssetsDocument> openDocsByName,
        Func<OpenAssetsDocument, long, bool> getGoActive,
        Dictionary<string, LocalTransformInfo> localCache,
        Dictionary<string, (Matrix4x4 WorldUnity, bool ActiveInHierarchy)> worldCache)
    {
        string rootKey = $"{GetDocKey(doc)}#{transformId}";
        if (worldCache.TryGetValue(rootKey, out var cachedWorld))
        {
            if (localCache.TryGetValue(rootKey, out var cachedLocal))
                return (cachedWorld.WorldUnity, cachedWorld.ActiveInHierarchy, cachedLocal.ParentDoc, cachedLocal.ParentId);
            return (cachedWorld.WorldUnity, cachedWorld.ActiveInHierarchy, null, 0);
        }

        var chain = new List<(string Key, LocalTransformInfo Info, OpenAssetsDocument Doc)>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        OpenAssetsDocument? currDoc = doc;
        long currId = transformId;
        OpenAssetsDocument? immediateParentDoc = null;
        long immediateParentId = 0;
        Matrix4x4 baseWorld = Matrix4x4.Identity;
        bool baseActive = true;

        while (currDoc != null && currId != 0)
        {
            string key = $"{GetDocKey(currDoc)}#{currId}";
            if (worldCache.TryGetValue(key, out var foundWorld))
            {
                baseWorld = foundWorld.WorldUnity;
                baseActive = foundWorld.ActiveInHierarchy;
                break;
            }
            if (!visited.Add(key))
                break;

            if (!localCache.TryGetValue(key, out var localInfo))
            {
                localInfo = ReadLocalTransform(service, currDoc, currId, openDocsByName);
                localCache[key] = localInfo;
            }

            if (chain.Count == 0)
            {
                immediateParentDoc = localInfo.ParentDoc;
                immediateParentId = localInfo.ParentId;
            }

            chain.Add((key, localInfo, currDoc));
            currDoc = localInfo.ParentDoc;
            currId = localInfo.ParentId;
        }

        Matrix4x4 runningWorld = baseWorld;
        bool runningActive = baseActive;
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            var entry = chain[i];
            runningWorld = entry.Info.Local * runningWorld;
            if (runningActive && entry.Info.GameObjectPathId != 0)
                runningActive = getGoActive(entry.Doc, entry.Info.GameObjectPathId);
            worldCache[entry.Key] = (runningWorld, runningActive);
        }

        return (runningWorld, runningActive, immediateParentDoc, immediateParentId);
    }

    private static LocalTransformInfo ReadLocalTransform(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long transformId,
        Dictionary<string, OpenAssetsDocument> openDocsByName)
    {
        var field = service.GetAssetBaseField(doc, transformId);
        if (field == null)
            return new LocalTransformInfo(Matrix4x4.Identity, Vector3.Zero, Quaternion.Identity, Vector3.One, 0, null, 0);

        Vector3 pos = ReadVec3(field["m_LocalPosition"], Vector3.Zero);
        Quaternion rot = ReadQuat(field["m_LocalRotation"]);
        Vector3 scale = ReadVec3(field["m_LocalScale"], Vector3.One);

        rot = rot.LengthSquared() < 1e-8f ? Quaternion.Identity : Quaternion.Normalize(rot);

        Matrix4x4 local =
            Matrix4x4.CreateScale(scale) *
            Matrix4x4.CreateFromQuaternion(rot) *
            Matrix4x4.CreateTranslation(pos);

        long goPathId = 0;
        var goPtr = field["m_GameObject"];
        if (!goPtr.IsDummy && (goPtr["m_FileID"].IsDummy || goPtr["m_FileID"].AsInt == 0))
            goPathId = goPtr["m_PathID"].IsDummy ? 0 : goPtr["m_PathID"].AsLong;

        OpenAssetsDocument? parentDoc = null;
        long parentId = 0;
        var father = field["m_Father"];
        if (!father.IsDummy)
        {
            int pFileId = father["m_FileID"].IsDummy ? 0 : father["m_FileID"].AsInt;
            long pPathId = father["m_PathID"].IsDummy ? 0 : father["m_PathID"].AsLong;
            if (pPathId != 0)
            {
                parentDoc = ResolveDoc(service, doc, pFileId, openDocsByName);
                parentId = parentDoc != null ? pPathId : 0;
            }
        }

        return new LocalTransformInfo(local, pos, rot, scale, goPathId, parentDoc, parentId);
    }

    private static SceneMaterialInfo ReadMaterialInfoDeferred(
        AssetsFileService service,
        OpenAssetsDocument matDoc,
        long matPathId,
        string matKey,
        Dictionary<string, OpenAssetsDocument> openDocsByName,
        Func<OpenAssetsDocument, Dictionary<long, AssetEntry>> getEntryMap,
        Dictionary<string, (OpenAssetsDocument Doc, long PathId, List<SceneMaterialInfo> Materials)> pendingTextures)
    {
        string matName = $"Material #{matPathId}";
        Vector4 color = Vector4.One;
        Vector2 uvScale = Vector2.One;
        Vector2 uvOffset = Vector2.Zero;

        try
        {
            var matField = service.GetAssetBaseField(matDoc, matPathId);
            if (matField != null)
            {
                if (!matField["m_Name"].IsDummy && !string.IsNullOrWhiteSpace(matField["m_Name"].AsString))
                    matName = matField["m_Name"].AsString!;

                var savedProps = matField["m_SavedProperties"];
                if (!savedProps.IsDummy)
                {
                    var colorsField = savedProps["m_Colors"];
                    var colorsArr = colorsField.IsDummy ? AssetTypeValueField.DUMMY_FIELD : colorsField["Array"];
                    if (!colorsArr.IsDummy && colorsArr.Children != null)
                    {
                        bool hasColor = false;
                        foreach (var cItem in colorsArr.Children)
                        {
                            string propName = ReadPropertyName(cItem["first"]);
                            if (string.Equals(propName, "_Color", StringComparison.OrdinalIgnoreCase) ||
                                (!hasColor && string.Equals(propName, "_BaseColor", StringComparison.OrdinalIgnoreCase)))
                            {
                                var val = cItem["second"];
                                if (!val.IsDummy)
                                {
                                    color = new Vector4(
                                        Math.Clamp(val["r"].AsFloat, 0f, 1f),
                                        Math.Clamp(val["g"].AsFloat, 0f, 1f),
                                        Math.Clamp(val["b"].AsFloat, 0f, 1f),
                                        Math.Clamp(val["a"].AsFloat, 0f, 1f));
                                    hasColor = true;
                                    if (string.Equals(propName, "_Color", StringComparison.OrdinalIgnoreCase))
                                        break;
                                }
                            }
                        }

                        // Unity opaque shaders often leave _Color.a = 0 (ignored by the shader).
                        // Treat alpha == 0 as opaque when the material is not explicitly Transparent (renderQueue < 2500).
                        if (hasColor && color.W <= 0.01f)
                        {
                            int renderQueue = matField["m_CustomRenderQueue"].IsDummy ? -1 : matField["m_CustomRenderQueue"].AsInt;
                            bool isTransparentQueue = renderQueue >= 2500 && renderQueue < 4000;
                            if (!isTransparentQueue)
                                color = new Vector4(color.X, color.Y, color.Z, 1f);
                        }
                    }

                    var texEnvsField = savedProps["m_TexEnvs"];
                    var texEnvsArr = texEnvsField.IsDummy ? AssetTypeValueField.DUMMY_FIELD : texEnvsField["Array"];
                    if (!texEnvsArr.IsDummy && texEnvsArr.Children != null)
                    {
                        (int FileId, long PathId, Vector2 Scale, Vector2 Offset)? bestTex = null;
                        int bestPriority = 0;

                        foreach (var tItem in texEnvsArr.Children)
                        {
                            string propName = ReadPropertyName(tItem["first"]);
                            if (IsNonDiffuseTextureSlot(propName))
                                continue;

                            var env = tItem["second"];
                            var texPtr = env.IsDummy ? AssetTypeValueField.DUMMY_FIELD : env["m_Texture"];
                            if (texPtr.IsDummy) continue;
                            int fId = texPtr["m_FileID"].IsDummy ? 0 : texPtr["m_FileID"].AsInt;
                            long pId = texPtr["m_PathID"].IsDummy ? 0 : texPtr["m_PathID"].AsLong;
                            if (pId == 0) continue;

                            Vector2 scale = Vector2.One;
                            var scaleField = env["m_Scale"];
                            if (!scaleField.IsDummy)
                            {
                                float sx = scaleField["x"].IsDummy ? 1f : scaleField["x"].AsFloat;
                                float sy = scaleField["y"].IsDummy ? 1f : scaleField["y"].AsFloat;
                                if (MathF.Abs(sx) > 1e-5f || MathF.Abs(sy) > 1e-5f)
                                    scale = new Vector2(sx, sy);
                            }

                            Vector2 offset = Vector2.Zero;
                            var offsetField = env["m_Offset"];
                            if (!offsetField.IsDummy)
                            {
                                offset = new Vector2(
                                    offsetField["x"].IsDummy ? 0f : offsetField["x"].AsFloat,
                                    offsetField["y"].IsDummy ? 0f : offsetField["y"].AsFloat);
                            }

                            int priority = propName.Equals("_MainTex", StringComparison.OrdinalIgnoreCase) ? 4
                                         : propName.Equals("_BaseMap", StringComparison.OrdinalIgnoreCase) ? 3
                                         : (propName.Contains("Albedo", StringComparison.OrdinalIgnoreCase) ||
                                            propName.Contains("Diffuse", StringComparison.OrdinalIgnoreCase)) ? 2
                                         : 0;
                            if (priority > bestPriority)
                            {
                                bestPriority = priority;
                                bestTex = (fId, pId, scale, offset);
                                if (priority == 4) break;
                            }
                        }

                        if (bestTex.HasValue)
                        {
                            uvScale = bestTex.Value.Scale;
                            uvOffset = bestTex.Value.Offset;

                            var texDoc = ResolveDoc(service, matDoc, bestTex.Value.FileId, openDocsByName);
                            if (texDoc != null)
                            {
                                string tk = $"{GetDocKey(texDoc)}#{bestTex.Value.PathId}";
                                var matInfo = new SceneMaterialInfo
                                {
                                    Key = matKey,
                                    Name = matName,
                                    SourceDoc = matDoc,
                                    MaterialPathId = matPathId,
                                    Color = color,
                                    UvScale = uvScale,
                                    UvOffset = uvOffset,
                                    TextureDoc = texDoc,
                                    TexturePathId = bestTex.Value.PathId,
                                    TextureLabel = getEntryMap(texDoc).TryGetValue(bestTex.Value.PathId, out var te)
                                        ? $"{te.Name} ({texDoc.FileName}#{bestTex.Value.PathId})"
                                        : $"{texDoc.FileName}#{bestTex.Value.PathId}"
                                };

                                if (!pendingTextures.TryGetValue(tk, out var req))
                                {
                                    req = (texDoc, bestTex.Value.PathId, new List<SceneMaterialInfo>());
                                    pendingTextures[tk] = req;
                                }
                                req.Materials.Add(matInfo);
                                return matInfo;
                            }
                        }
                    }
                }
            }
        }
        catch
        {
            // Keep default white material if malformed
        }

        return new SceneMaterialInfo
        {
            Key = matKey,
            Name = matName,
            SourceDoc = matDoc,
            MaterialPathId = matPathId,
            Color = color,
            UvScale = uvScale,
            UvOffset = uvOffset,
            TextureLabel = "none"
        };
    }

    private static string ReadPropertyName(AssetTypeValueField field)
    {
        if (field.IsDummy)
            return string.Empty;
        if (field.Value?.ValueType == AssetValueType.String)
            return field.AsString ?? string.Empty;
        // Legacy Unity 3.5-5.x uses FastPropertyName { string name }.
        var nameField = field["name"];
        return !nameField.IsDummy && nameField.Value?.ValueType == AssetValueType.String
            ? (nameField.AsString ?? string.Empty)
            : string.Empty;
    }

    private static bool IsNonDiffuseTextureSlot(string propName)
    {
        return propName.Contains("Bump", StringComparison.OrdinalIgnoreCase)
            || propName.Contains("Normal", StringComparison.OrdinalIgnoreCase)
            || propName.Contains("Metallic", StringComparison.OrdinalIgnoreCase)
            || propName.Contains("Gloss", StringComparison.OrdinalIgnoreCase)
            || propName.Contains("Rough", StringComparison.OrdinalIgnoreCase)
            || propName.Contains("Occlusion", StringComparison.OrdinalIgnoreCase)
            || propName.Contains("Parallax", StringComparison.OrdinalIgnoreCase)
            || propName.Contains("Emission", StringComparison.OrdinalIgnoreCase)
            || propName.Contains("Detail", StringComparison.OrdinalIgnoreCase)
            || propName.Contains("Mask", StringComparison.OrdinalIgnoreCase)
            || propName.Contains("Lightmap", StringComparison.OrdinalIgnoreCase)
            || propName.Contains("Spec", StringComparison.OrdinalIgnoreCase);
    }

    private static OpenAssetsDocument? ResolveDoc(
        AssetsFileService service,
        OpenAssetsDocument sourceDoc,
        int fileId,
        Dictionary<string, OpenAssetsDocument> openDocsByName)
    {
        if (fileId == 0)
            return sourceDoc;

        var externals = sourceDoc.Instance.file.Metadata.Externals;
        if (fileId - 1 < 0 || fileId - 1 >= externals.Count)
            return null;

        string extName = Path.GetFileName(externals[fileId - 1].PathName ?? string.Empty);
        if (!string.IsNullOrEmpty(extName) && openDocsByName.TryGetValue(extName, out var openDoc))
            return openDoc;

        return service.TryResolveExternalDocument(sourceDoc, fileId, out var resolved) ? resolved : null;
    }

    private static bool ReadBoolLike(AssetTypeValueField field, bool defaultValue)
    {
        if (field.IsDummy || field.Value == null)
            return defaultValue;
        return field.Value.ValueType switch
        {
            AssetValueType.Bool => field.AsBool,
            AssetValueType.UInt8 => field.AsByte != 0,
            _ => field.AsInt != 0
        };
    }

    private static bool IsFiniteVec(Vector3 v)
        => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    private static Vector3 ReadVec3(AssetTypeValueField field, Vector3 fallback)
    {
        if (field.IsDummy) return fallback;
        return new Vector3(
            field["x"].IsDummy ? fallback.X : field["x"].AsFloat,
            field["y"].IsDummy ? fallback.Y : field["y"].AsFloat,
            field["z"].IsDummy ? fallback.Z : field["z"].AsFloat);
    }

    private static Quaternion ReadQuat(AssetTypeValueField field)
    {
        if (field.IsDummy) return Quaternion.Identity;
        return new Quaternion(
            field["x"].IsDummy ? 0f : field["x"].AsFloat,
            field["y"].IsDummy ? 0f : field["y"].AsFloat,
            field["z"].IsDummy ? 0f : field["z"].AsFloat,
            field["w"].IsDummy ? 1f : field["w"].AsFloat);
    }

    private static void WriteVec3(AssetTypeValueField field, Vector3 v)
    {
        if (field.IsDummy) return;
        if (!field["x"].IsDummy) field["x"].AsFloat = v.X;
        if (!field["y"].IsDummy) field["y"].AsFloat = v.Y;
        if (!field["z"].IsDummy) field["z"].AsFloat = v.Z;
    }

    private static void WriteVec4(AssetTypeValueField field, float x, float y, float z, float w)
    {
        if (field.IsDummy) return;
        if (!field["x"].IsDummy) field["x"].AsFloat = x;
        if (!field["y"].IsDummy) field["y"].AsFloat = y;
        if (!field["z"].IsDummy) field["z"].AsFloat = z;
        if (!field["w"].IsDummy) field["w"].AsFloat = w;
    }

    private static void WriteQuat(AssetTypeValueField field, Quaternion q)
        => WriteVec4(field, q.X, q.Y, q.Z, q.W);

    private static void WritePPtr(AssetTypeValueField field, int fileId, long pathId)
    {
        if (field.IsDummy) return;
        if (!field["m_FileID"].IsDummy) field["m_FileID"].AsInt = fileId;
        if (!field["m_PathID"].IsDummy) field["m_PathID"].AsLong = pathId;
    }

    private static void WriteBoolLike(AssetTypeValueField field, bool value)
    {
        if (field.IsDummy || field.Value == null) return;
        switch (field.Value.ValueType)
        {
            case AssetValueType.Bool: field.AsBool = value; break;
            case AssetValueType.UInt8: field.AsByte = value ? (byte)1 : (byte)0; break;
            case AssetValueType.Int8: field.AsSByte = value ? (sbyte)1 : (sbyte)0; break;
            default: field.AsInt = value ? 1 : 0; break;
        }
    }

    private static void WriteIntLike(AssetTypeValueField field, long value)
    {
        if (field.IsDummy || field.Value == null) return;
        switch (field.Value.ValueType)
        {
            case AssetValueType.Bool: field.AsBool = value != 0; break;
            case AssetValueType.Int8: field.AsSByte = (sbyte)value; break;
            case AssetValueType.UInt8: field.AsByte = (byte)value; break;
            case AssetValueType.Int16: field.AsShort = (short)value; break;
            case AssetValueType.UInt16: field.AsUShort = (ushort)value; break;
            case AssetValueType.Int32: field.AsInt = (int)value; break;
            case AssetValueType.UInt32: field.AsUInt = (uint)value; break;
            case AssetValueType.Int64: field.AsLong = value; break;
            case AssetValueType.UInt64: field.AsULong = (ulong)value; break;
        }
    }

    private static IReadOnlyList<OpenAssetsDocument> GatherCandidateDocs(
        AssetsFileService service,
        IReadOnlyList<OpenAssetsDocument> openDocs)
    {
        foreach (var d in openDocs)
            service.PreloadReferencedExternals(d);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<OpenAssetsDocument>();
        foreach (var d in openDocs)
        {
            if (seen.Add(GetDocKey(d)))
                result.Add(d);
        }
        foreach (var d in service.GetAllLoadedDocuments())
        {
            if (seen.Add(GetDocKey(d)))
                result.Add(d);
        }
        return result;
    }

    private static Dictionary<string, OpenAssetsDocument> BuildDocNameMap(IReadOnlyList<OpenAssetsDocument> docs)
    {
        var map = new Dictionary<string, OpenAssetsDocument>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in docs)
        {
            string name = Path.GetFileName(string.IsNullOrEmpty(d.BundleEntryName) ? d.FilePath : d.BundleEntryName);
            map.TryAdd(name, d);
        }
        return map;
    }

    private static string GetDocDisplayName(OpenAssetsDocument doc)
        => string.IsNullOrEmpty(doc.BundleEntryName) ? doc.FileName : Path.GetFileName(doc.BundleEntryName);

    public static List<SceneMeshChoice> CollectAvailableMeshes(
        AssetsFileService service,
        IReadOnlyList<OpenAssetsDocument> openDocs,
        SaladSceneData? scene = null)
    {
        var docs = GatherCandidateDocs(service, openDocs);
        var choices = new List<SceneMeshChoice>
        {
            new("Cube (Built-in 1x1x1)", IsBuiltInCube: true, null, 0, "Cube")
        };

        var items = new List<SceneMeshChoice>();
        foreach (var doc in docs)
        {
            string docName = GetDocDisplayName(doc);
            foreach (var entry in doc.Entries)
            {
                if (entry.IsRemoved || !string.Equals(entry.TypeName, "Mesh", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (entry.Name.StartsWith("Combined Mesh", StringComparison.OrdinalIgnoreCase))
                    continue;

                items.Add(new SceneMeshChoice(
                    $"{entry.Name}  [{docName} #{entry.PathId}]",
                    IsBuiltInCube: false,
                    doc,
                    entry.PathId,
                    entry.Name));
            }
        }

        items.Sort((a, b) =>
        {
            int aCube = string.Equals(a.MeshName, "Cube", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
            int bCube = string.Equals(b.MeshName, "Cube", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
            if (aCube != bCube) return aCube.CompareTo(bCube);
            return string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase);
        });

        choices.AddRange(items);
        return choices;
    }

    public static List<SceneMaterialChoice> CollectAvailableMaterials(
        AssetsFileService service,
        IReadOnlyList<OpenAssetsDocument> openDocs,
        SaladSceneData? scene = null)
    {
        var docs = GatherCandidateDocs(service, openDocs);
        var items = new List<SceneMaterialChoice>();

        foreach (var doc in docs)
        {
            string docKey = GetDocKey(doc);
            string docName = GetDocDisplayName(doc);
            foreach (var entry in doc.Entries)
            {
                if (entry.IsRemoved || !string.Equals(entry.TypeName, "Material", StringComparison.OrdinalIgnoreCase))
                    continue;

                string texSummary = string.Empty;
                string matKey = $"{docKey}#{entry.PathId}";
                if (scene != null && scene.Materials.TryGetValue(matKey, out var cachedMat) &&
                    !string.IsNullOrEmpty(cachedMat.TextureLabel) && cachedMat.TextureLabel != "none")
                {
                    texSummary = cachedMat.TextureLabel;
                }

                string suffix = string.IsNullOrEmpty(texSummary)
                    ? $"[{docName} #{entry.PathId}]"
                    : $"[tex: {texSummary.Split(' ')[0]} | {docName} #{entry.PathId}]";
                items.Add(new SceneMaterialChoice(
                    $"{entry.Name}  {suffix}",
                    doc,
                    entry.PathId,
                    entry.Name,
                    texSummary));
            }
        }

        items.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase));
        return items;
    }

    public static List<SceneTextureChoice> CollectAvailableTextures(
        AssetsFileService service,
        IReadOnlyList<OpenAssetsDocument> openDocs)
    {
        var docs = GatherCandidateDocs(service, openDocs);
        var items = new List<SceneTextureChoice>();

        foreach (var doc in docs)
        {
            string docName = GetDocDisplayName(doc);
            foreach (var entry in doc.Entries)
            {
                if (entry.IsRemoved || !string.Equals(entry.TypeName, "Texture2D", StringComparison.OrdinalIgnoreCase))
                    continue;

                items.Add(new SceneTextureChoice(
                    $"{entry.Name}  [{docName} #{entry.PathId}]",
                    doc,
                    entry.PathId,
                    entry.Name));
            }
        }

        items.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase));
        return items;
    }

    private static bool EnsureMeshCached(
        AssetsFileService service,
        SaladSceneData scene,
        OpenAssetsDocument meshDoc,
        long meshPathId,
        out string meshKey,
        out MeshPreviewData? meshData,
        out string? error)
    {
        meshKey = $"{GetDocKey(meshDoc)}#{meshPathId}";
        error = null;
        if (scene.Meshes.TryGetValue(meshKey, out meshData))
            return true;

        var mf = service.GetAssetBaseField(meshDoc, meshPathId);
        if (mf == null)
        {
            error = $"Could not read Mesh #{meshPathId} from {meshDoc.FileName}.";
            return false;
        }

        if (!MeshExportService.TryExtractPreviewData(meshDoc, mf, out meshData, out error) || meshData == null)
        {
            error ??= $"Failed to extract preview geometry for Mesh #{meshPathId}.";
            return false;
        }

        scene.Meshes[meshKey] = meshData;
        return true;
    }

    private static SceneMaterialInfo EnsureMaterialCached(
        AssetsFileService service,
        SaladSceneData scene,
        OpenAssetsDocument matDoc,
        long matPathId,
        int maxTextureDimension = 1024)
    {
        string matKey = $"{GetDocKey(matDoc)}#{matPathId}";
        if (scene.Materials.TryGetValue(matKey, out var existing))
            return existing;

        var allDocs = service.GetAllLoadedDocuments();
        var openDocsByName = BuildDocNameMap(allDocs);
        var entryMaps = new Dictionary<OpenAssetsDocument, Dictionary<long, AssetEntry>>();
        Dictionary<long, AssetEntry> GetMap(OpenAssetsDocument d)
        {
            if (!entryMaps.TryGetValue(d, out var m))
            {
                m = new Dictionary<long, AssetEntry>(d.Entries.Count);
                foreach (var e in d.Entries) m[e.PathId] = e;
                entryMaps[d] = m;
            }
            return m;
        }

        var pending = new Dictionary<string, (OpenAssetsDocument Doc, long PathId, List<SceneMaterialInfo> Materials)>(StringComparer.OrdinalIgnoreCase);
        var info = ReadMaterialInfoDeferred(service, matDoc, matPathId, matKey, openDocsByName, GetMap, pending);
        scene.Materials[matKey] = info;

        foreach (var (texKey, req) in pending)
        {
            if (scene.Textures.ContainsKey(texKey))
            {
                foreach (var m in req.Materials)
                    m.TextureKey = texKey;
                continue;
            }

            if (service.TryDecodeTextureBgra32(req.Doc, req.PathId, maxTextureDimension, out byte[] bgra, out int tw, out int th, out _))
            {
                scene.Textures[texKey] = new SceneTextureData { BgraBytes = bgra, Width = tw, Height = th };
                scene.DecodedTextureCount++;
                foreach (var m in req.Materials)
                {
                    m.TextureKey = texKey;
                    m.TextureDoc = req.Doc;
                    m.TexturePathId = req.PathId;
                }
            }
        }

        return info;
    }

    private static bool TryFindComponent(
        AssetsFileService service,
        OpenAssetsDocument goDoc,
        long goPathId,
        string wantedType,
        out OpenAssetsDocument? compDoc,
        out long compPathId,
        out AssetTypeValueField? compField)
    {
        compDoc = null;
        compPathId = 0;
        compField = null;

        var goField = service.GetAssetBaseField(goDoc, goPathId);
        if (goField == null)
            return false;

        var compArr = goField["m_Component"].IsDummy ? AssetTypeValueField.DUMMY_FIELD : goField["m_Component"]["Array"];
        if (compArr.IsDummy || compArr.Children == null)
            return false;

        var openDocsByName = BuildDocNameMap(service.GetAllLoadedDocuments());
        foreach (var item in compArr.Children)
        {
            var pptr = item["component"];
            if (pptr.IsDummy) pptr = item["second"];
            if (pptr.IsDummy) continue;

            int fId = pptr["m_FileID"].IsDummy ? 0 : pptr["m_FileID"].AsInt;
            long cId = pptr["m_PathID"].IsDummy ? 0 : pptr["m_PathID"].AsLong;
            if (cId == 0) continue;

            var cDoc = ResolveDoc(service, goDoc, fId, openDocsByName);
            if (cDoc == null) continue;

            var entry = cDoc.Entries.FirstOrDefault(e => e.PathId == cId && !e.IsRemoved);
            if (entry != null && string.Equals(entry.TypeName, wantedType, StringComparison.OrdinalIgnoreCase))
            {
                compDoc = cDoc;
                compPathId = cId;
                compField = service.GetAssetBaseField(cDoc, cId);
                return compField != null;
            }
        }
        return false;
    }

    private static void AddComponentEntryToGameObject(AssetTypeValueField compArr, int classId, int fileId, long pathId)
    {
        var item = ValueBuilder.DefaultValueFieldFromArrayTemplate(compArr);
        if (item == null)
            return;

        if (!item["component"].IsDummy)
        {
            WritePPtr(item["component"], fileId, pathId);
        }
        else
        {
            if (!item["first"].IsDummy) WriteIntLike(item["first"], classId);
            if (!item["second"].IsDummy) WritePPtr(item["second"], fileId, pathId);
        }

        compArr.Children.Add(item);
        if (compArr.Value != null)
            compArr.Value.AsArray = new AssetTypeArrayInfo { size = compArr.Children.Count };
    }

    private static uint GetDefaultRenderingLayerMask(AssetsFileService service, OpenAssetsDocument doc)
    {
        var sampleMr = doc.Entries.FirstOrDefault(e => !e.IsRemoved && string.Equals(e.TypeName, "MeshRenderer", StringComparison.OrdinalIgnoreCase));
        if (sampleMr != null)
        {
            var f = service.GetAssetBaseField(doc, sampleMr.PathId);
            if (f != null && !f["m_RenderingLayerMask"].IsDummy)
                return f["m_RenderingLayerMask"].AsUInt;
        }
        return 1u;
    }

    private static void ConfigureMeshRendererDefaults(
        AssetTypeValueField mr,
        uint renderingLayerMask,
        int matFileId,
        long matPathId,
        int slotCount)
    {
        WriteBoolLike(mr["m_Enabled"], true);
        WriteIntLike(mr["m_CastShadows"], 1);
        WriteIntLike(mr["m_ReceiveShadows"], 1);
        WriteIntLike(mr["m_DynamicOccludee"], 1);
        WriteIntLike(mr["m_MotionVectors"], 1);
        WriteIntLike(mr["m_LightProbeUsage"], 1);
        WriteIntLike(mr["m_ReflectionProbeUsage"], 1);
        WriteIntLike(mr["m_RenderingLayerMask"], renderingLayerMask);

        var lmIdx = mr["m_LightmapIndex"];
        if (!lmIdx.IsDummy && lmIdx.Value != null)
        {
            if (lmIdx.Value.ValueType == AssetValueType.UInt16) lmIdx.AsUShort = ushort.MaxValue;
            else if (lmIdx.Value.ValueType == AssetValueType.UInt8) lmIdx.AsByte = byte.MaxValue;
            else WriteIntLike(lmIdx, -1);
        }
        var lmDyn = mr["m_LightmapIndexDynamic"];
        if (!lmDyn.IsDummy && lmDyn.Value != null)
        {
            if (lmDyn.Value.ValueType == AssetValueType.UInt16) lmDyn.AsUShort = ushort.MaxValue;
            else WriteIntLike(lmDyn, -1);
        }

        WriteVec4(mr["m_LightmapTilingOffset"], 1f, 1f, 0f, 0f);
        WriteVec4(mr["m_LightmapTilingOffsetDynamic"], 1f, 1f, 0f, 0f);
        if (!mr["m_ScaleInLightmap"].IsDummy) mr["m_ScaleInLightmap"].AsFloat = 1f;

        var batchInfo = mr["m_StaticBatchInfo"];
        if (!batchInfo.IsDummy)
        {
            if (!batchInfo["firstSubMesh"].IsDummy) WriteIntLike(batchInfo["firstSubMesh"], 0);
            if (!batchInfo["subMeshCount"].IsDummy) WriteIntLike(batchInfo["subMeshCount"], 0);
        }

        var matsParent = mr["m_Materials"];
        var matsArr = matsParent.IsDummy ? AssetTypeValueField.DUMMY_FIELD : matsParent["Array"];
        if (!matsArr.IsDummy && matsArr.Children != null)
        {
            matsArr.Children.Clear();
            int count = Math.Max(1, slotCount);
            for (int i = 0; i < count; i++)
            {
                var elem = ValueBuilder.DefaultValueFieldFromArrayTemplate(matsArr);
                if (elem != null)
                {
                    WritePPtr(elem, matFileId, matPathId);
                    matsArr.Children.Add(elem);
                }
            }
            if (matsArr.Value != null)
                matsArr.Value.AsArray = new AssetTypeArrayInfo { size = matsArr.Children.Count };
        }
    }

    public static void RefreshObjectComponents(AssetsFileService service, SceneRenderObject obj)
    {
        obj.AttachedComponents.Clear();
        obj.AttachedComponents.AddRange(
            ComponentEditService.GetAttachedComponents(service, obj.SourceDoc, obj.GameObjectPathId, onlyCollidersAndPhysics: true));
    }

    public static bool TryCreateSceneObject(
        AssetsFileService service,
        SaladSceneData scene,
        OpenAssetsDocument targetSceneDoc,
        string objectName,
        SceneMeshChoice? meshChoice,
        SceneMaterialChoice? materialChoice,
        Vector3 spawnWorldGlPos,
        out SceneRenderObject? createdObj,
        out string? error,
        EssentialComponentKind? initialCollider = null,
        bool meshColliderConvex = false,
        bool addRigidbody = false)
    {
        createdObj = null;
        error = null;

        if (targetSceneDoc == null)
        {
            error = "No target scene document selected.";
            return false;
        }
        if (meshChoice == null)
        {
            error = "A Mesh must be selected.";
            return false;
        }
        if (materialChoice == null || materialChoice.PathId == 0)
        {
            error = "A Material must be selected.";
            return false;
        }

        string safeName = string.IsNullOrWhiteSpace(objectName) ? meshChoice.MeshName : objectName.Trim();

        OpenAssetsDocument meshDoc;
        long meshPathId;
        if (meshChoice.IsBuiltInCube)
        {
            if (!MeshImportService.TryGetOrCreateUnitCubeMesh(service, targetSceneDoc, out meshPathId, out error))
                return false;
            meshDoc = targetSceneDoc;
        }
        else
        {
            if (meshChoice.Doc == null || meshChoice.PathId == 0)
            {
                error = "Selected Mesh is invalid.";
                return false;
            }
            meshDoc = meshChoice.Doc;
            meshPathId = meshChoice.PathId;
        }

        if (!EnsureMeshCached(service, scene, meshDoc, meshPathId, out string meshKey, out var previewData, out error) || previewData == null)
            return false;

        int meshFileId = service.EnsureExternalFileId(targetSceneDoc, meshDoc);
        int matFileId = service.EnsureExternalFileId(targetSceneDoc, materialChoice.Doc);
        int subMeshCount = Math.Max(1, previewData.SubMeshTriangleStarts.Length);
        uint renderingLayerMask = GetDefaultRenderingLayerMask(service, targetSceneDoc);
        Vector3 unityPos = new(-spawnWorldGlPos.X, spawnWorldGlPos.Y, spawnWorldGlPos.Z);

        if (!service.TryCreateAsset(
                targetSceneDoc,
                (int)AssetClassID.Transform,
                null,
                tr =>
                {
                    WriteVec3(tr["m_LocalPosition"], unityPos);
                    WriteQuat(tr["m_LocalRotation"], Quaternion.Identity);
                    WriteVec3(tr["m_LocalScale"], Vector3.One);
                    WritePPtr(tr["m_Father"], 0, 0);
                },
                out long trPathId,
                out var trField,
                out error) || trField == null)
        {
            return false;
        }

        if (!service.TryCreateAsset(
                targetSceneDoc,
                (int)AssetClassID.MeshFilter,
                null,
                mf => WritePPtr(mf["m_Mesh"], meshFileId, meshPathId),
                out long mfPathId,
                out var mfField,
                out error) || mfField == null)
        {
            return false;
        }

        if (!service.TryCreateAsset(
                targetSceneDoc,
                (int)AssetClassID.MeshRenderer,
                null,
                mr => ConfigureMeshRendererDefaults(mr, renderingLayerMask, matFileId, materialChoice.PathId, subMeshCount),
                out long mrPathId,
                out var mrField,
                out error) || mrField == null)
        {
            return false;
        }

        if (!service.TryCreateAsset(
                targetSceneDoc,
                (int)AssetClassID.GameObject,
                safeName,
                go =>
                {
                    WriteBoolLike(go["m_IsActive"], true);
                    if (!go["m_Layer"].IsDummy) WriteIntLike(go["m_Layer"], 0);
                    if (!go["m_Tag"].IsDummy) WriteIntLike(go["m_Tag"], 0);

                    var compArr = go["m_Component"].IsDummy ? AssetTypeValueField.DUMMY_FIELD : go["m_Component"]["Array"];
                    if (!compArr.IsDummy && compArr.Children != null)
                    {
                        compArr.Children.Clear();
                        AddComponentEntryToGameObject(compArr, (int)AssetClassID.Transform, 0, trPathId);
                        AddComponentEntryToGameObject(compArr, (int)AssetClassID.MeshFilter, 0, mfPathId);
                        AddComponentEntryToGameObject(compArr, (int)AssetClassID.MeshRenderer, 0, mrPathId);
                    }
                },
                out long goPathId,
                out _,
                out error))
        {
            return false;
        }

        WritePPtr(trField["m_GameObject"], 0, goPathId);
        WritePPtr(mfField["m_GameObject"], 0, goPathId);
        WritePPtr(mrField["m_GameObject"], 0, goPathId);
        service.CommitBaseField(targetSceneDoc, trPathId, trField);
        service.CommitBaseField(targetSceneDoc, mfPathId, mfField);
        service.CommitBaseField(targetSceneDoc, mrPathId, mrField);

        var matInfo = EnsureMaterialCached(service, scene, materialChoice.Doc, materialChoice.PathId);
        Matrix4x4 localUnity = Matrix4x4.CreateTranslation(unityPos);
        Matrix4x4 worldGl = UnityToRightHanded * localUnity * UnityToRightHanded;

        var activeSubs = GetActiveSubMeshIndicesForSpec(subMeshCount, 0, 0, null);
        ComputeActiveSubMeshBounds(previewData, activeSubs, worldGl, out var bMin, out var bMax, out int triCount);

        createdObj = new SceneRenderObject
        {
            SourceDoc = targetSceneDoc,
            GameObjectPathId = goPathId,
            TransformPathId = trPathId,
            Name = safeName,
            IsActiveSelf = true,
            IsActiveInHierarchy = true,
            IsRendererEnabled = true,
            IsStaticBatched = false,
            MeshKey = meshKey,
            MeshDoc = meshDoc,
            MeshPathId = meshPathId,
            MeshName = previewData.Name,
            LocalPosition = unityPos,
            LocalRotation = Quaternion.Identity,
            LocalScale = Vector3.One,
            InitialLocalPosition = unityPos,
            InitialLocalRotation = Quaternion.Identity,
            InitialLocalScale = Vector3.One,
            ParentWorldUnity = Matrix4x4.Identity,
            WorldUnity = localUnity,
            InitialTransformWorldGl = worldGl,
            InitialRenderWorldGl = worldGl,
            WorldMatrix = worldGl,
            TransformPosition = worldGl.Translation,
            BoundsMin = bMin,
            BoundsMax = bMax,
            ActiveTriangleCount = triCount,
            IsVisible = true
        };
        for (int i = 0; i < subMeshCount; i++)
            createdObj.SubMeshMaterialKeys.Add(matInfo.Key);

        scene.Objects.Add(createdObj);
        scene.RenderableCount++;
        scene.VisibleRenderableCount++;
        scene.TotalTriangles += triCount;

        if (initialCollider.HasValue)
        {
            var colOpts = ComponentEditService.BuildDefaultOptions(service, targetSceneDoc, goPathId, initialCollider.Value, createdObj, scene);
            if (initialCollider.Value == EssentialComponentKind.MeshCollider)
                colOpts.Convex = meshColliderConvex;
            ComponentEditService.TryAddComponent(service, targetSceneDoc, goPathId, initialCollider.Value, colOpts, out _, out _, createdObj, scene);
        }

        if (addRigidbody)
        {
            ComponentEditService.TryAddComponent(service, targetSceneDoc, goPathId, EssentialComponentKind.Rigidbody, null, out _, out _, createdObj, scene);
        }

        return true;
    }

    public static bool TryDuplicateSceneObject(
        AssetsFileService service,
        SaladSceneData scene,
        SceneRenderObject sourceObj,
        Vector3 worldGlOffset,
        out SceneRenderObject? clonedObj,
        out string? error)
    {
        clonedObj = null;
        error = null;

        var doc = sourceObj.SourceDoc;
        string cloneName = $"{sourceObj.Name} (Copy)";
        Vector3 newWorldGlPos = sourceObj.TransformPosition + worldGlOffset;
        Vector3 newLocalPos = WorldGlPositionToLocalUnity(sourceObj, newWorldGlPos);

        int parentFileId = 0;
        long parentPathId = 0;
        if (sourceObj.ParentTransformPathId != 0 &&
            string.Equals(sourceObj.ParentTransformDocKey, GetDocKey(doc), StringComparison.OrdinalIgnoreCase))
        {
            parentPathId = sourceObj.ParentTransformPathId;
        }

        var srcTr = service.GetAssetBaseField(doc, sourceObj.TransformPathId);
        if (srcTr != null && !srcTr["m_Father"].IsDummy)
        {
            parentFileId = srcTr["m_Father"]["m_FileID"].IsDummy ? 0 : srcTr["m_Father"]["m_FileID"].AsInt;
            parentPathId = srcTr["m_Father"]["m_PathID"].IsDummy ? 0 : srcTr["m_Father"]["m_PathID"].AsLong;
        }

        if (!service.TryCreateAsset(
                doc,
                (int)AssetClassID.Transform,
                null,
                tr =>
                {
                    WriteVec3(tr["m_LocalPosition"], newLocalPos);
                    WriteQuat(tr["m_LocalRotation"], sourceObj.LocalRotation);
                    WriteVec3(tr["m_LocalScale"], sourceObj.LocalScale);
                    WritePPtr(tr["m_Father"], parentFileId, parentPathId);
                },
                out long newTrPathId,
                out var newTrField,
                out error) || newTrField == null)
        {
            return false;
        }

        var compEntries = new List<(int ClassId, long PathId, AssetTypeValueField Field)>
        {
            ((int)AssetClassID.Transform, newTrPathId, newTrField)
        };

        if (TryFindComponent(service, doc, sourceObj.GameObjectPathId, "MeshFilter", out _, out _, out var srcMf) && srcMf != null)
        {
            int mfFileId = srcMf["m_Mesh"]["m_FileID"].IsDummy ? 0 : srcMf["m_Mesh"]["m_FileID"].AsInt;
            long mfMeshId = srcMf["m_Mesh"]["m_PathID"].IsDummy ? 0 : srcMf["m_Mesh"]["m_PathID"].AsLong;
            if (service.TryCreateAsset(doc, (int)AssetClassID.MeshFilter, null,
                    mf => WritePPtr(mf["m_Mesh"], mfFileId, mfMeshId),
                    out long newMfId, out var newMfField, out error) && newMfField != null)
            {
                compEntries.Add(((int)AssetClassID.MeshFilter, newMfId, newMfField));
            }
        }

        if (TryFindComponent(service, doc, sourceObj.GameObjectPathId, "MeshRenderer", out _, out long srcMrId, out _))
        {
            if (service.CloneAsset(doc, srcMrId, out long newMrId, out error))
            {
                var newMrField = service.GetAssetBaseField(doc, newMrId);
                if (newMrField != null)
                    compEntries.Add(((int)AssetClassID.MeshRenderer, newMrId, newMrField));
            }
        }
        else if (TryFindComponent(service, doc, sourceObj.GameObjectPathId, "SkinnedMeshRenderer", out _, out long srcSmrId, out _))
        {
            if (service.CloneAsset(doc, srcSmrId, out long newSmrId, out error))
            {
                var newSmrField = service.GetAssetBaseField(doc, newSmrId);
                if (newSmrField != null)
                    compEntries.Add(((int)AssetClassID.SkinnedMeshRenderer, newSmrId, newSmrField));
            }
        }
        else if (TryFindComponent(service, doc, sourceObj.GameObjectPathId, "SpriteRenderer", out _, out long srcSrId, out _))
        {
            if (service.CloneAsset(doc, srcSrId, out long newSrId, out error))
            {
                var newSrField = service.GetAssetBaseField(doc, newSrId);
                if (newSrField != null)
                    compEntries.Add(((int)AssetClassID.SpriteRenderer, newSrId, newSrField));
            }
        }

        // Clone attached same-doc Collider / Rigidbody components as well
        foreach (var ac in sourceObj.AttachedComponents)
        {
            if (ac.FileId != 0) continue;
            if (service.CloneAsset(doc, ac.PathId, out long newCompId, out _))
            {
                var newCompField = service.GetAssetBaseField(doc, newCompId);
                if (newCompField != null)
                    compEntries.Add((ac.ClassId, newCompId, newCompField));
            }
        }

        if (!service.TryCreateAsset(
                doc,
                (int)AssetClassID.GameObject,
                cloneName,
                go =>
                {
                    WriteBoolLike(go["m_IsActive"], sourceObj.IsActiveSelf);
                    var compArr = go["m_Component"].IsDummy ? AssetTypeValueField.DUMMY_FIELD : go["m_Component"]["Array"];
                    if (!compArr.IsDummy && compArr.Children != null)
                    {
                        compArr.Children.Clear();
                        foreach (var ce in compEntries)
                            AddComponentEntryToGameObject(compArr, ce.ClassId, 0, ce.PathId);
                    }
                },
                out long newGoPathId,
                out _,
                out error))
        {
            return false;
        }

        foreach (var ce in compEntries)
        {
            WritePPtr(ce.Field["m_GameObject"], 0, newGoPathId);
            service.CommitBaseField(doc, ce.PathId, ce.Field);
        }

        // Link to parent Transform.m_Children if parent is in same doc
        if (parentFileId == 0 && parentPathId != 0)
        {
            var pTr = service.GetAssetBaseField(doc, parentPathId);
            var chArr = pTr?["m_Children"]["Array"];
            if (pTr != null && chArr != null && !chArr.IsDummy && chArr.Children != null)
            {
                var chElem = ValueBuilder.DefaultValueFieldFromArrayTemplate(chArr);
                if (chElem != null)
                {
                    WritePPtr(chElem, 0, newTrPathId);
                    chArr.Children.Add(chElem);
                    if (chArr.Value != null)
                        chArr.Value.AsArray = new AssetTypeArrayInfo { size = chArr.Children.Count };
                    service.CommitBaseField(doc, parentPathId, pTr);
                }
            }
        }

        Matrix4x4 localUnity =
            Matrix4x4.CreateScale(sourceObj.LocalScale) *
            Matrix4x4.CreateFromQuaternion(sourceObj.LocalRotation) *
            Matrix4x4.CreateTranslation(newLocalPos);
        Matrix4x4 worldUnity = localUnity * sourceObj.ParentWorldUnity;
        Matrix4x4 transformWorldGl = UnityToRightHanded * worldUnity * UnityToRightHanded;

        clonedObj = new SceneRenderObject
        {
            SourceDoc = doc,
            GameObjectPathId = newGoPathId,
            TransformPathId = newTrPathId,
            ParentTransformPathId = sourceObj.ParentTransformPathId,
            ParentTransformDocKey = sourceObj.ParentTransformDocKey,
            Name = cloneName,
            IsActiveSelf = sourceObj.IsActiveSelf,
            IsActiveInHierarchy = sourceObj.IsActiveInHierarchy,
            IsRendererEnabled = sourceObj.IsRendererEnabled,
            IsStaticBatched = sourceObj.IsStaticBatched,
            IsSprite = sourceObj.IsSprite,
            MeshKey = sourceObj.MeshKey,
            MeshDoc = sourceObj.MeshDoc,
            MeshPathId = sourceObj.MeshPathId,
            MeshName = sourceObj.MeshName,
            FirstSubMesh = sourceObj.FirstSubMesh,
            SubMeshCount = sourceObj.SubMeshCount,
            SubsetIndices = sourceObj.SubsetIndices != null ? (int[])sourceObj.SubsetIndices.Clone() : null,
            LocalPosition = newLocalPos,
            LocalRotation = sourceObj.LocalRotation,
            LocalScale = sourceObj.LocalScale,
            InitialLocalPosition = newLocalPos,
            InitialLocalRotation = sourceObj.LocalRotation,
            InitialLocalScale = sourceObj.LocalScale,
            ParentWorldUnity = sourceObj.ParentWorldUnity,
            WorldUnity = worldUnity,
            InitialTransformWorldGl = sourceObj.InitialTransformWorldGl,
            InitialRenderWorldGl = sourceObj.InitialRenderWorldGl,
            WorldMatrix = transformWorldGl,
            TransformPosition = transformWorldGl.Translation,
            BoundsMin = sourceObj.BoundsMin + worldGlOffset,
            BoundsMax = sourceObj.BoundsMax + worldGlOffset,
            ActiveTriangleCount = sourceObj.ActiveTriangleCount,
            IsVisible = sourceObj.IsVisible
        };
        clonedObj.SubMeshMaterialKeys.AddRange(sourceObj.SubMeshMaterialKeys);

        ApplyLocalTransformUpdate(service, scene, clonedObj, newLocalPos, sourceObj.LocalRotation, sourceObj.LocalScale, commitToDocument: false, out _);
        RefreshObjectComponents(service, clonedObj);

        if (sourceObj.ParentTransformPathId != 0)
        {
            var parentObj = scene.Objects.FirstOrDefault(o =>
                o.TransformPathId == sourceObj.ParentTransformPathId &&
                string.Equals(GetDocKey(o.SourceDoc), sourceObj.ParentTransformDocKey, StringComparison.OrdinalIgnoreCase));
            parentObj?.Children.Add(clonedObj);
        }

        scene.Objects.Add(clonedObj);
        if (clonedObj.HasMesh)
        {
            scene.RenderableCount++;
            if (clonedObj.IsVisible)
            {
                scene.VisibleRenderableCount++;
                scene.TotalTriangles += clonedObj.ActiveTriangleCount;
            }
        }
        return true;
    }

    public static bool TryReplaceObjectTextureFromImage(
        AssetsFileService service,
        SaladSceneData scene,
        SceneRenderObject obj,
        int materialSlotIndex,
        string imagePath,
        out string? updatedTextureKey,
        out HashSet<OpenAssetsDocument> modifiedDocs,
        out string? error)
    {
        updatedTextureKey = null;
        modifiedDocs = new HashSet<OpenAssetsDocument>();
        error = null;

        if (!File.Exists(imagePath))
        {
            error = "Selected image file does not exist.";
            return false;
        }

        if (obj.IsSprite && obj.MeshDoc != null && obj.MeshPathId != 0)
        {
            if (!AssetObjectService.TryReplaceSpriteFromImage(
                    service, obj.MeshDoc, obj.MeshPathId, imagePath, TextureFormat.RGBA32,
                    out var modTexDoc, out _, out error))
            {
                return false;
            }

            if (AssetObjectService.TryReadSprite(service, obj.MeshDoc, obj.MeshPathId, out var sp, out _) &&
                sp?.CroppedPngBytes is { Length: > 0 })
            {
                using var ms = new MemoryStream(sp.CroppedPngBytes, writable: false);
                var img = ImageResult.FromStream(ms, ColorComponents.RedGreenBlueAlpha);
                if (img.Width > 0 && img.Height > 0)
                {
                    byte[] bgra = AssetsFileService.RgbaTopDownToBgraBottomUp(img.Data, img.Width, img.Height);
                    string spTexKey = $"SPRITE::{GetDocKey(obj.MeshDoc)}#{obj.MeshPathId}::TEX";
                    scene.Textures[spTexKey] = new SceneTextureData { BgraBytes = bgra, Width = img.Width, Height = img.Height };
                    updatedTextureKey = spTexKey;
                }
            }

            if (modTexDoc != null)
                modifiedDocs.Add(modTexDoc);
            return true;
        }

        if (!TryGetObjectMaterial(scene, obj, materialSlotIndex, out var mat, out error) || mat == null)
            return false;

        if (mat.TextureDoc != null && mat.TexturePathId != 0)
        {
            if (!service.ReplaceTextureFromImage(mat.TextureDoc, mat.TexturePathId, imagePath, TextureFormat.RGBA32, out error))
                return false;

            if (!service.TryDecodeTextureBgra32(mat.TextureDoc, mat.TexturePathId, 1024, out byte[] bgra, out int tw, out int th, out error))
            {
                error ??= "Texture was replaced, but decoding preview pixels failed.";
                return false;
            }

            string texKey = $"{GetDocKey(mat.TextureDoc)}#{mat.TexturePathId}";
            bool wasMissing = !scene.Textures.ContainsKey(texKey);
            scene.Textures[texKey] = new SceneTextureData { BgraBytes = bgra, Width = tw, Height = th };
            if (wasMissing)
                scene.DecodedTextureCount++;

            mat.TextureKey = texKey;
            var entry = mat.TextureDoc.Entries.FirstOrDefault(e => e.PathId == mat.TexturePathId);
            mat.TextureLabel = entry != null
                ? $"{entry.Name} ({mat.TextureDoc.FileName}#{mat.TexturePathId})"
                : $"{mat.TextureDoc.FileName}#{mat.TexturePathId}";
            updatedTextureKey = texKey;
            modifiedDocs.Add(mat.TextureDoc);
            return true;
        }

        // Material has no texture assigned yet: create a new Texture2D inside mat.SourceDoc and link it.
        if (mat.SourceDoc == null)
        {
            error = "Material has no source document.";
            return false;
        }

        string newTexName = Path.GetFileNameWithoutExtension(imagePath);
        if (!service.TryCreateAsset(
                mat.SourceDoc,
                (int)AssetClassID.Texture2D,
                newTexName,
                tf =>
                {
                    if (!tf["m_Width"].IsDummy) tf["m_Width"].AsInt = 1;
                    if (!tf["m_Height"].IsDummy) tf["m_Height"].AsInt = 1;
                    if (!tf["m_TextureFormat"].IsDummy) tf["m_TextureFormat"].AsInt = (int)TextureFormat.RGBA32;
                    if (!tf["m_MipCount"].IsDummy) tf["m_MipCount"].AsInt = 1;
                    if (!tf["m_ImageCount"].IsDummy) tf["m_ImageCount"].AsInt = 1;
                    if (!tf["m_TextureDimension"].IsDummy) tf["m_TextureDimension"].AsInt = 2;
                    if (!tf["m_ColorSpace"].IsDummy) tf["m_ColorSpace"].AsInt = 1;
                    var ts = tf["m_TextureSettings"];
                    if (!ts.IsDummy)
                    {
                        if (!ts["m_FilterMode"].IsDummy) ts["m_FilterMode"].AsInt = 1;
                        if (!ts["m_Aniso"].IsDummy) ts["m_Aniso"].AsInt = 1;
                        if (!ts["m_WrapU"].IsDummy) ts["m_WrapU"].AsInt = 0;
                        if (!ts["m_WrapV"].IsDummy) ts["m_WrapV"].AsInt = 0;
                        if (!ts["m_WrapW"].IsDummy) ts["m_WrapW"].AsInt = 0;
                    }
                },
                out long newTexPathId,
                out _,
                out error))
        {
            return false;
        }

        if (!service.ReplaceTextureFromImage(mat.SourceDoc, newTexPathId, imagePath, TextureFormat.RGBA32, out error))
            return false;

        if (!AssetObjectService.TrySetMaterialMainTexture(service, mat.SourceDoc, mat.MaterialPathId, 0, newTexPathId, out _, out error))
            return false;

        if (!service.TryDecodeTextureBgra32(mat.SourceDoc, newTexPathId, 1024, out byte[] newBgra, out int nw, out int nh, out error))
        {
            error ??= "Created texture, but failed to decode preview pixels.";
            return false;
        }

        string newTexKey = $"{GetDocKey(mat.SourceDoc)}#{newTexPathId}";
        scene.Textures[newTexKey] = new SceneTextureData { BgraBytes = newBgra, Width = nw, Height = nh };
        scene.DecodedTextureCount++;

        mat.TextureKey = newTexKey;
        mat.TextureDoc = mat.SourceDoc;
        mat.TexturePathId = newTexPathId;
        mat.TextureLabel = $"{newTexName} ({mat.SourceDoc.FileName}#{newTexPathId})";
        updatedTextureKey = newTexKey;
        modifiedDocs.Add(mat.SourceDoc);
        return true;
    }

    public static bool TryAssignExistingTextureToObject(
        AssetsFileService service,
        SaladSceneData scene,
        SceneRenderObject obj,
        int materialSlotIndex,
        OpenAssetsDocument texDoc,
        long texPathId,
        out string? updatedTextureKey,
        out OpenAssetsDocument? modifiedMatDoc,
        out string? error)
    {
        updatedTextureKey = null;
        modifiedMatDoc = null;
        error = null;

        if (!TryGetObjectMaterial(scene, obj, materialSlotIndex, out var mat, out error) || mat == null || mat.SourceDoc == null)
            return false;

        int texFileId = service.EnsureExternalFileId(mat.SourceDoc, texDoc);
        if (!AssetObjectService.TrySetMaterialMainTexture(service, mat.SourceDoc, mat.MaterialPathId, texFileId, texPathId, out _, out error))
            return false;

        string texKey = $"{GetDocKey(texDoc)}#{texPathId}";
        if (!scene.Textures.ContainsKey(texKey))
        {
            if (service.TryDecodeTextureBgra32(texDoc, texPathId, 1024, out byte[] bgra, out int tw, out int th, out _))
            {
                scene.Textures[texKey] = new SceneTextureData { BgraBytes = bgra, Width = tw, Height = th };
                scene.DecodedTextureCount++;
            }
        }

        var entry = texDoc.Entries.FirstOrDefault(e => e.PathId == texPathId);
        mat.TextureKey = scene.Textures.ContainsKey(texKey) ? texKey : null;
        mat.TextureDoc = texDoc;
        mat.TexturePathId = texPathId;
        mat.TextureLabel = entry != null
            ? $"{entry.Name} ({texDoc.FileName}#{texPathId})"
            : $"{texDoc.FileName}#{texPathId}";

        updatedTextureKey = mat.TextureKey;
        modifiedMatDoc = mat.SourceDoc;
        return true;
    }

    public static bool TryAssignMaterialToObject(
        AssetsFileService service,
        SaladSceneData scene,
        SceneRenderObject obj,
        int materialSlotIndex,
        OpenAssetsDocument targetMatDoc,
        long targetMatPathId,
        out string? newTextureKey,
        out string? error)
    {
        newTextureKey = null;
        error = null;

        if (!TryFindComponent(service, obj.SourceDoc, obj.GameObjectPathId, "MeshRenderer", out var rDoc, out long rId, out var rField) &&
            !TryFindComponent(service, obj.SourceDoc, obj.GameObjectPathId, "SkinnedMeshRenderer", out rDoc, out rId, out rField))
        {
            error = "Object has no MeshRenderer or SkinnedMeshRenderer component.";
            return false;
        }

        var matsArr = rField!["m_Materials"].IsDummy ? AssetTypeValueField.DUMMY_FIELD : rField["m_Materials"]["Array"];
        if (matsArr.IsDummy || matsArr.Children == null)
        {
            error = "Renderer has no m_Materials array.";
            return false;
        }

        int slot = Math.Max(0, materialSlotIndex);
        int matFileId = service.EnsureExternalFileId(rDoc!, targetMatDoc);
        while (matsArr.Children.Count <= slot)
        {
            var elem = ValueBuilder.DefaultValueFieldFromArrayTemplate(matsArr);
            if (elem == null)
            {
                error = "Could not extend m_Materials array.";
                return false;
            }
            WritePPtr(elem, matFileId, targetMatPathId);
            matsArr.Children.Add(elem);
        }

        WritePPtr(matsArr.Children[slot], matFileId, targetMatPathId);
        if (matsArr.Value != null)
            matsArr.Value.AsArray = new AssetTypeArrayInfo { size = matsArr.Children.Count };

        service.CommitBaseField(rDoc!, rId, rField);

        var matInfo = EnsureMaterialCached(service, scene, targetMatDoc, targetMatPathId);
        while (obj.SubMeshMaterialKeys.Count <= slot)
            obj.SubMeshMaterialKeys.Add(null);
        obj.SubMeshMaterialKeys[slot] = matInfo.Key;
        newTextureKey = matInfo.TextureKey;
        return true;
    }

    public static bool TryAssignMeshToObject(
        AssetsFileService service,
        SaladSceneData scene,
        SceneRenderObject obj,
        SceneMeshChoice meshChoice,
        out string? newMeshKey,
        out string? error)
    {
        newMeshKey = null;
        error = null;

        OpenAssetsDocument meshDoc;
        long meshPathId;
        if (meshChoice.IsBuiltInCube)
        {
            if (!MeshImportService.TryGetOrCreateUnitCubeMesh(service, obj.SourceDoc, out meshPathId, out error))
                return false;
            meshDoc = obj.SourceDoc;
        }
        else
        {
            if (meshChoice.Doc == null || meshChoice.PathId == 0)
            {
                error = "Selected Mesh is invalid.";
                return false;
            }
            meshDoc = meshChoice.Doc;
            meshPathId = meshChoice.PathId;
        }

        if (!EnsureMeshCached(service, scene, meshDoc, meshPathId, out newMeshKey, out var previewData, out error) || previewData == null)
            return false;

        if (!TryFindComponent(service, obj.SourceDoc, obj.GameObjectPathId, "MeshFilter", out var mfDoc, out long mfId, out var mfField) &&
            !TryFindComponent(service, obj.SourceDoc, obj.GameObjectPathId, "SkinnedMeshRenderer", out mfDoc, out mfId, out mfField))
        {
            error = "Object has no MeshFilter or SkinnedMeshRenderer component.";
            return false;
        }

        int meshFileId = service.EnsureExternalFileId(mfDoc!, meshDoc);
        WritePPtr(mfField!["m_Mesh"], meshFileId, meshPathId);
        service.CommitBaseField(mfDoc!, mfId, mfField);

        // If previously static-batched, clear batch slicing on MeshRenderer so the new mesh renders in full.
        if (obj.IsStaticBatched &&
            TryFindComponent(service, obj.SourceDoc, obj.GameObjectPathId, "MeshRenderer", out var rDoc, out long rId, out var rField) &&
            rField != null)
        {
            var batchInfo = rField["m_StaticBatchInfo"];
            if (!batchInfo.IsDummy)
            {
                if (!batchInfo["firstSubMesh"].IsDummy) WriteIntLike(batchInfo["firstSubMesh"], 0);
                if (!batchInfo["subMeshCount"].IsDummy) WriteIntLike(batchInfo["subMeshCount"], 0);
            }
            var subsetField = rField["m_SubsetIndices"];
            var subsetArr = subsetField.IsDummy ? AssetTypeValueField.DUMMY_FIELD : subsetField["Array"];
            if (!subsetArr.IsDummy && subsetArr.Children != null)
            {
                subsetArr.Children.Clear();
                if (subsetArr.Value != null)
                    subsetArr.Value.AsArray = new AssetTypeArrayInfo { size = 0 };
            }
            if (!rField["m_StaticBatchRoot"].IsDummy)
                WritePPtr(rField["m_StaticBatchRoot"], 0, 0);

            service.CommitBaseField(rDoc!, rId, rField);
            obj.IsStaticBatched = false;
            obj.FirstSubMesh = 0;
            obj.SubMeshCount = 0;
            obj.SubsetIndices = null;
        }

        int oldTris = obj.ActiveTriangleCount;
        obj.MeshKey = newMeshKey;
        obj.MeshDoc = meshDoc;
        obj.MeshPathId = meshPathId;
        obj.MeshName = previewData.Name;

        int subCount = Math.Max(1, previewData.SubMeshTriangleStarts.Length);
        string? fallbackMatKey = obj.SubMeshMaterialKeys.FirstOrDefault(k => k != null);
        while (obj.SubMeshMaterialKeys.Count < subCount)
            obj.SubMeshMaterialKeys.Add(fallbackMatKey);

        ApplyLocalTransformUpdate(service, scene, obj, obj.LocalPosition, obj.LocalRotation, obj.LocalScale, commitToDocument: false, out _);
        var activeSubs = GetActiveSubMeshIndices(obj, subCount);
        ComputeActiveSubMeshBounds(previewData, activeSubs, obj.WorldMatrix, out var bMin, out var bMax, out int newTris);
        obj.BoundsMin = bMin;
        obj.BoundsMax = bMax;
        obj.ActiveTriangleCount = newTris;
        if (obj.IsVisible)
            scene.TotalTriangles = Math.Max(0, scene.TotalTriangles - oldTris + newTris);

        return true;
    }

    public static bool TrySetObjectActive(
        AssetsFileService service,
        SaladSceneData scene,
        SceneRenderObject obj,
        bool isActive,
        out string? error)
    {
        error = null;
        var goField = service.GetAssetBaseField(obj.SourceDoc, obj.GameObjectPathId);
        if (goField == null)
        {
            error = "Could not read GameObject.";
            return false;
        }

        WriteBoolLike(goField["m_IsActive"], isActive);
        service.CommitBaseField(obj.SourceDoc, obj.GameObjectPathId, goField);

        obj.IsActiveSelf = isActive;
        bool parentActive = true;
        if (obj.ParentTransformPathId != 0)
        {
            var parentObj = scene.Objects.FirstOrDefault(o =>
                o.TransformPathId == obj.ParentTransformPathId &&
                string.Equals(GetDocKey(o.SourceDoc), obj.ParentTransformDocKey, StringComparison.OrdinalIgnoreCase));
            if (parentObj != null)
                parentActive = parentObj.IsActiveInHierarchy;
        }

        PropagateActiveState(obj, parentActive && isActive);
        return true;
    }

    private static void PropagateActiveState(SceneRenderObject obj, bool activeInHierarchy)
    {
        obj.IsActiveInHierarchy = activeInHierarchy;
        obj.IsVisible = activeInHierarchy && obj.IsRendererEnabled;
        foreach (var child in obj.Children)
            PropagateActiveState(child, activeInHierarchy && child.IsActiveSelf);
    }

    public static bool TryRemoveSceneObject(
        AssetsFileService service,
        SaladSceneData scene,
        SceneRenderObject obj,
        out string? error)
    {
        error = null;

        // Recursively remove child GameObjects first so no dangling Transform references remain.
        foreach (var child in obj.Children.ToList())
            TryRemoveSceneObject(service, scene, child, out _);

        var doc = obj.SourceDoc;
        if (obj.ParentTransformPathId != 0 &&
            string.Equals(obj.ParentTransformDocKey, GetDocKey(doc), StringComparison.OrdinalIgnoreCase))
        {
            var pTr = service.GetAssetBaseField(doc, obj.ParentTransformPathId);
            var chArr = pTr?["m_Children"]["Array"];
            if (pTr != null && chArr != null && !chArr.IsDummy && chArr.Children != null)
            {
                int removed = chArr.Children.RemoveAll(c =>
                    (c["m_FileID"].IsDummy || c["m_FileID"].AsInt == 0) &&
                    c["m_PathID"].AsLong == obj.TransformPathId);
                if (removed > 0)
                {
                    if (chArr.Value != null)
                        chArr.Value.AsArray = new AssetTypeArrayInfo { size = chArr.Children.Count };
                    service.CommitBaseField(doc, obj.ParentTransformPathId, pTr);
                }
            }

            var parentObj = scene.Objects.FirstOrDefault(o =>
                o.TransformPathId == obj.ParentTransformPathId &&
                string.Equals(GetDocKey(o.SourceDoc), obj.ParentTransformDocKey, StringComparison.OrdinalIgnoreCase));
            parentObj?.Children.Remove(obj);
        }

        // Collect same-doc owned components before removing the GameObject.
        var compIdsToRemove = new List<long>();
        var goField = service.GetAssetBaseField(doc, obj.GameObjectPathId);
        var compArr = goField != null && !goField["m_Component"].IsDummy ? goField["m_Component"]["Array"] : AssetTypeValueField.DUMMY_FIELD;
        if (!compArr.IsDummy && compArr.Children != null)
        {
            foreach (var item in compArr.Children)
            {
                var pptr = item["component"];
                if (pptr.IsDummy) pptr = item["second"];
                if (pptr.IsDummy) continue;
                int fId = pptr["m_FileID"].IsDummy ? 0 : pptr["m_FileID"].AsInt;
                long cId = pptr["m_PathID"].IsDummy ? 0 : pptr["m_PathID"].AsLong;
                if (fId == 0 && cId != 0)
                    compIdsToRemove.Add(cId);
            }
        }

        foreach (long cid in compIdsToRemove)
        {
            try { service.MarkAssetRemoved(doc, cid); } catch { /* ignore if already removed */ }
        }
        try { service.MarkAssetRemoved(doc, obj.GameObjectPathId); } catch { /* ignore */ }

        if (scene.Objects.Remove(obj) && obj.HasMesh)
        {
            scene.RenderableCount = Math.Max(0, scene.RenderableCount - 1);
            if (obj.IsVisible)
            {
                scene.VisibleRenderableCount = Math.Max(0, scene.VisibleRenderableCount - 1);
                scene.TotalTriangles = Math.Max(0, scene.TotalTriangles - obj.ActiveTriangleCount);
            }
        }

        return true;
    }

    private static bool TryGetObjectMaterial(
        SaladSceneData scene,
        SceneRenderObject obj,
        int materialSlotIndex,
        out SceneMaterialInfo? mat,
        out string? error)
    {
        mat = null;
        error = null;

        if (obj.SubMeshMaterialKeys.Count == 0)
        {
            error = "Object has no assigned material.";
            return false;
        }

        int slot = Math.Clamp(materialSlotIndex, 0, obj.SubMeshMaterialKeys.Count - 1);
        string? matKey = obj.SubMeshMaterialKeys[slot];
        if (matKey == null || !scene.Materials.TryGetValue(matKey, out mat) || mat == null)
        {
            error = "Material is missing or could not be resolved.";
            return false;
        }
        return true;
    }

    public sealed record GameObjectRenderTarget(
        long TargetGoPathId,
        string TargetGoName,
        bool HasMeshFilter,
        bool HasRenderer,
        bool HasSpriteRenderer,
        int MaterialSlotCount);

    public static GameObjectRenderTarget? ResolveGameObjectRenderTarget(
        AssetsFileService service,
        OpenAssetsDocument goDoc,
        long rootGoPathId)
    {
        GameObjectRenderTarget? CheckSingle(long goId)
        {
            bool hasMf = TryFindComponent(service, goDoc, goId, "MeshFilter", out _, out _, out _);
            bool hasMr = TryFindComponent(service, goDoc, goId, "MeshRenderer", out _, out _, out var rField);
            if (!hasMr)
                hasMr = TryFindComponent(service, goDoc, goId, "SkinnedMeshRenderer", out _, out _, out rField);
            bool hasSr = TryFindComponent(service, goDoc, goId, "SpriteRenderer", out _, out _, out _);

            if (!hasMf && !hasMr && !hasSr)
                return null;

            int matSlots = 0;
            if (hasMr && rField != null)
            {
                var arr = rField["m_Materials"].IsDummy ? AssetTypeValueField.DUMMY_FIELD : rField["m_Materials"]["Array"];
                if (!arr.IsDummy && arr.Children != null)
                    matSlots = arr.Children.Count;
            }
            string name = goDoc.Entries.FirstOrDefault(e => e.PathId == goId)?.Name ?? $"GameObject #{goId}";
            return new GameObjectRenderTarget(goId, name, hasMf, hasMr, hasSr, matSlots);
        }

        var direct = CheckSingle(rootGoPathId);
        if (direct != null)
            return direct;

        foreach (long childId in CollectHierarchyGameObjectIds(service, goDoc, rootGoPathId))
        {
            if (childId == rootGoPathId) continue;
            var hit = CheckSingle(childId);
            if (hit != null)
                return hit;
        }

        return null;
    }

    public static bool TryAssignMeshToGameObject(
        AssetsFileService service,
        OpenAssetsDocument goDoc,
        long goPathId,
        SceneMeshChoice meshChoice,
        out string? error)
    {
        error = null;
        OpenAssetsDocument meshDoc;
        long meshPathId;
        if (meshChoice.IsBuiltInCube)
        {
            if (!MeshImportService.TryGetOrCreateUnitCubeMesh(service, goDoc, out meshPathId, out error))
                return false;
            meshDoc = goDoc;
        }
        else
        {
            if (meshChoice.Doc == null || meshChoice.PathId == 0)
            {
                error = "Selected Mesh is invalid.";
                return false;
            }
            meshDoc = meshChoice.Doc;
            meshPathId = meshChoice.PathId;
        }

        if (!TryFindComponent(service, goDoc, goPathId, "MeshFilter", out var mfDoc, out long mfId, out var mfField) &&
            !TryFindComponent(service, goDoc, goPathId, "SkinnedMeshRenderer", out mfDoc, out mfId, out mfField))
        {
            error = "GameObject has no MeshFilter or SkinnedMeshRenderer component.";
            return false;
        }

        int meshFileId = service.EnsureExternalFileId(mfDoc!, meshDoc);
        WritePPtr(mfField!["m_Mesh"], meshFileId, meshPathId);
        service.CommitBaseField(mfDoc!, mfId, mfField);

        // Reset static batching flags on MeshRenderer if present so the swapped mesh displays in full.
        if (TryFindComponent(service, goDoc, goPathId, "MeshRenderer", out var rDoc, out long rId, out var rField) &&
            rField != null)
        {
            bool changed = false;
            var batchInfo = rField["m_StaticBatchInfo"];
            if (!batchInfo.IsDummy && !batchInfo["subMeshCount"].IsDummy && batchInfo["subMeshCount"].AsInt > 0)
            {
                if (!batchInfo["firstSubMesh"].IsDummy) WriteIntLike(batchInfo["firstSubMesh"], 0);
                WriteIntLike(batchInfo["subMeshCount"], 0);
                changed = true;
            }
            var subsetArr = rField["m_SubsetIndices"].IsDummy ? AssetTypeValueField.DUMMY_FIELD : rField["m_SubsetIndices"]["Array"];
            if (!subsetArr.IsDummy && subsetArr.Children is { Count: > 0 })
            {
                subsetArr.Children.Clear();
                if (subsetArr.Value != null)
                    subsetArr.Value.AsArray = new AssetTypeArrayInfo { size = 0 };
                changed = true;
            }
            if (!rField["m_StaticBatchRoot"].IsDummy && rField["m_StaticBatchRoot"]["m_PathID"].AsLong != 0)
            {
                WritePPtr(rField["m_StaticBatchRoot"], 0, 0);
                changed = true;
            }
            if (changed)
                service.CommitBaseField(rDoc!, rId, rField);
        }

        return true;
    }

    public static bool TryAssignMaterialToGameObject(
        AssetsFileService service,
        OpenAssetsDocument goDoc,
        long goPathId,
        int materialSlotIndex,
        OpenAssetsDocument targetMatDoc,
        long targetMatPathId,
        out string? error)
    {
        error = null;
        if (!TryFindComponent(service, goDoc, goPathId, "MeshRenderer", out var rDoc, out long rId, out var rField) &&
            !TryFindComponent(service, goDoc, goPathId, "SkinnedMeshRenderer", out rDoc, out rId, out rField))
        {
            error = "GameObject has no MeshRenderer or SkinnedMeshRenderer component.";
            return false;
        }

        var matsArr = rField!["m_Materials"].IsDummy ? AssetTypeValueField.DUMMY_FIELD : rField["m_Materials"]["Array"];
        if (matsArr.IsDummy || matsArr.Children == null)
        {
            error = "Renderer has no m_Materials array.";
            return false;
        }

        int slot = Math.Max(0, materialSlotIndex);
        int matFileId = service.EnsureExternalFileId(rDoc!, targetMatDoc);
        while (matsArr.Children.Count <= slot)
        {
            var elem = ValueBuilder.DefaultValueFieldFromArrayTemplate(matsArr);
            if (elem == null)
            {
                error = "Could not extend m_Materials array.";
                return false;
            }
            WritePPtr(elem, matFileId, targetMatPathId);
            matsArr.Children.Add(elem);
        }

        WritePPtr(matsArr.Children[slot], matFileId, targetMatPathId);
        if (matsArr.Value != null)
            matsArr.Value.AsArray = new AssetTypeArrayInfo { size = matsArr.Children.Count };

        service.CommitBaseField(rDoc!, rId, rField);
        return true;
    }

    public static bool TryReplaceGameObjectTextureFromImage(
        AssetsFileService service,
        OpenAssetsDocument goDoc,
        long goPathId,
        int materialSlotIndex,
        string imagePath,
        out HashSet<OpenAssetsDocument> modifiedDocs,
        out string? error)
    {
        modifiedDocs = new HashSet<OpenAssetsDocument>();
        error = null;

        if (!File.Exists(imagePath))
        {
            error = "Selected image file does not exist.";
            return false;
        }

        if (TryFindComponent(service, goDoc, goPathId, "SpriteRenderer", out var srDoc, out _, out var srField) &&
            srField != null && !srField["m_Sprite"].IsDummy && srField["m_Sprite"]["m_PathID"].AsLong != 0)
        {
            int spFileId = srField["m_Sprite"]["m_FileID"].AsInt;
            long spPathId = srField["m_Sprite"]["m_PathID"].AsLong;
            OpenAssetsDocument? spDoc = srDoc;
            if (spFileId != 0 && !service.TryResolveExternalDocument(srDoc!, spFileId, out spDoc))
            {
                error = $"Could not resolve external file m_FileID={spFileId} for Sprite #{spPathId}.";
                return false;
            }
            if (!AssetObjectService.TryReplaceSpriteFromImage(service, spDoc!, spPathId, imagePath, TextureFormat.RGBA32, out var modTexDoc, out _, out error))
                return false;
            if (modTexDoc != null)
                modifiedDocs.Add(modTexDoc);
            return true;
        }

        if (!TryFindComponent(service, goDoc, goPathId, "MeshRenderer", out var rDoc, out _, out var rField) &&
            !TryFindComponent(service, goDoc, goPathId, "SkinnedMeshRenderer", out rDoc, out _, out rField))
        {
            error = "GameObject has no renderer or sprite component.";
            return false;
        }

        var matsArr = rField!["m_Materials"].IsDummy ? AssetTypeValueField.DUMMY_FIELD : rField["m_Materials"]["Array"];
        if (matsArr.IsDummy || matsArr.Children == null || matsArr.Children.Count == 0)
        {
            error = "Renderer has no assigned materials.";
            return false;
        }

        int slot = Math.Clamp(materialSlotIndex, 0, matsArr.Children.Count - 1);
        var mp = matsArr.Children[slot];
        int matFileId = mp["m_FileID"].AsInt;
        long matPathId = mp["m_PathID"].AsLong;
        if (matPathId == 0)
        {
            error = "Selected material slot is empty.";
            return false;
        }

        OpenAssetsDocument? matDoc = rDoc;
        if (matFileId != 0 && !service.TryResolveExternalDocument(rDoc!, matFileId, out matDoc))
        {
            error = $"Could not resolve external file m_FileID={matFileId} for Material #{matPathId}.";
            return false;
        }

        return TryReplaceMaterialSlotTextureFromImage(service, matDoc!, matPathId, null, imagePath, modifiedDocs, out error);
    }

    public static bool TryReplaceMaterialSlotTextureFromImage(
        AssetsFileService service,
        OpenAssetsDocument matDoc,
        long matPathId,
        string? explicitSlotName,
        string imagePath,
        HashSet<OpenAssetsDocument> modifiedDocs,
        out string? error)
    {
        error = null;
        if (!AssetObjectService.TryReadMaterial(service, matDoc, matPathId, out var matInfo) || matInfo == null)
        {
            error = "Could not read Material asset.";
            return false;
        }

        MaterialTextureSlot? targetSlot = null;
        if (!string.IsNullOrEmpty(explicitSlotName))
            targetSlot = matInfo.Textures.FirstOrDefault(t => string.Equals(t.SlotName, explicitSlotName, StringComparison.OrdinalIgnoreCase));
        else
            targetSlot = matInfo.Textures.FirstOrDefault(t => string.Equals(t.SlotName, "_MainTex", StringComparison.OrdinalIgnoreCase))
                      ?? matInfo.Textures.FirstOrDefault(t => string.Equals(t.SlotName, "_BaseMap", StringComparison.OrdinalIgnoreCase))
                      ?? matInfo.Textures.FirstOrDefault(t => t.PathId != 0);

        if (targetSlot != null && targetSlot.PathId != 0)
        {
            OpenAssetsDocument? texDoc = matDoc;
            if (targetSlot.FileId != 0 && !service.TryResolveExternalDocument(matDoc, targetSlot.FileId, out texDoc))
            {
                error = $"Could not resolve external Texture2D file (m_FileID={targetSlot.FileId}).";
                return false;
            }

            if (!service.ReplaceTextureFromImage(texDoc!, targetSlot.PathId, imagePath, TextureFormat.RGBA32, out error))
                return false;
            modifiedDocs.Add(texDoc!);
            return true;
        }

        // Slot has no Texture2D yet: create a new RGBA32 Texture2D inside matDoc and link it.
        string newTexName = Path.GetFileNameWithoutExtension(imagePath);
        if (!service.TryCreateAsset(
                matDoc,
                (int)AssetClassID.Texture2D,
                newTexName,
                tf =>
                {
                    if (!tf["m_Width"].IsDummy) tf["m_Width"].AsInt = 1;
                    if (!tf["m_Height"].IsDummy) tf["m_Height"].AsInt = 1;
                    if (!tf["m_TextureFormat"].IsDummy) tf["m_TextureFormat"].AsInt = (int)TextureFormat.RGBA32;
                    if (!tf["m_MipCount"].IsDummy) tf["m_MipCount"].AsInt = 1;
                    if (!tf["m_ImageCount"].IsDummy) tf["m_ImageCount"].AsInt = 1;
                    if (!tf["m_TextureDimension"].IsDummy) tf["m_TextureDimension"].AsInt = 2;
                    if (!tf["m_ColorSpace"].IsDummy) tf["m_ColorSpace"].AsInt = 1;
                    var ts = tf["m_TextureSettings"];
                    if (!ts.IsDummy)
                    {
                        if (!ts["m_FilterMode"].IsDummy) ts["m_FilterMode"].AsInt = 1;
                        if (!ts["m_Aniso"].IsDummy) ts["m_Aniso"].AsInt = 1;
                        if (!ts["m_WrapU"].IsDummy) ts["m_WrapU"].AsInt = 0;
                        if (!ts["m_WrapV"].IsDummy) ts["m_WrapV"].AsInt = 0;
                        if (!ts["m_WrapW"].IsDummy) ts["m_WrapW"].AsInt = 0;
                    }
                },
                out long newTexPathId,
                out _,
                out error))
        {
            return false;
        }

        if (!service.ReplaceTextureFromImage(matDoc, newTexPathId, imagePath, TextureFormat.RGBA32, out error))
            return false;

        if (!string.IsNullOrEmpty(explicitSlotName))
        {
            if (!AssetObjectService.UpdateMaterialTextureSlot(service, matDoc, matPathId, explicitSlotName, newFileId: 0, newPathId: newTexPathId, out error))
                return false;
        }
        else if (!AssetObjectService.TrySetMaterialMainTexture(service, matDoc, matPathId, 0, newTexPathId, out _, out error))
        {
            return false;
        }

        modifiedDocs.Add(matDoc);
        return true;
    }

    /// <summary>
    /// Recursively clones a GameObject / Prefab hierarchy and all of its same-document components
    /// (including MonoBehaviours via raw binary m_GameObject patching when no TypeTree schema exists).
    /// </summary>
    public static bool TryDuplicateGameObjectHierarchy(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long rootGoPathId,
        out long newRootGoPathId,
        out string? error)
    {
        newRootGoPathId = 0;
        error = null;

        var oldGoIds = CollectHierarchyGameObjectIds(service, doc, rootGoPathId);
        if (oldGoIds.Count == 0)
        {
            error = "Could not read GameObject hierarchy.";
            return false;
        }

        var goMap = new Dictionary<long, long>();
        var trMap = new Dictionary<long, long>();
        var compMap = new Dictionary<long, long>();
        var origGoComps = new Dictionary<long, List<(int FileId, long OldPathId, string TypeName)>>();
        var origGoTransform = new Dictionary<long, long>();
        var origRootFather = (FileId: 0, PathId: 0L);

        // Step 1: Clone GameObjects and their local components.
        foreach (long oldGoId in oldGoIds)
        {
            var goField = service.GetAssetBaseField(doc, oldGoId);
            if (goField == null)
            {
                error = $"Could not read GameObject #{oldGoId}.";
                return false;
            }

            if (!service.CloneAsset(doc, oldGoId, out long newGoId, out error))
                return false;
            goMap[oldGoId] = newGoId;

            var compList = new List<(int FileId, long OldPathId, string TypeName)>();
            var compArr = goField["m_Component"].IsDummy ? AssetTypeValueField.DUMMY_FIELD : goField["m_Component"]["Array"];
            if (!compArr.IsDummy && compArr.Children != null)
            {
                foreach (var item in compArr.Children)
                {
                    var pptr = item["component"];
                    if (pptr.IsDummy) pptr = item["second"];
                    if (pptr.IsDummy) continue;
                    int fId = pptr["m_FileID"].IsDummy ? 0 : pptr["m_FileID"].AsInt;
                    long oldCompId = pptr["m_PathID"].IsDummy ? 0 : pptr["m_PathID"].AsLong;
                    if (oldCompId == 0) continue;

                    string cType = fId == 0
                        ? (doc.Entries.FirstOrDefault(e => e.PathId == oldCompId)?.TypeName ?? string.Empty)
                        : string.Empty;
                    compList.Add((fId, oldCompId, cType));

                    if (fId == 0 && !compMap.ContainsKey(oldCompId))
                    {
                        if (!service.CloneAsset(doc, oldCompId, out long newCompId, out error))
                            return false;
                        compMap[oldCompId] = newCompId;
                        if (string.Equals(cType, "Transform", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(cType, "RectTransform", StringComparison.OrdinalIgnoreCase))
                        {
                            trMap[oldCompId] = newCompId;
                            origGoTransform[oldGoId] = oldCompId;
                            if (oldGoId == rootGoPathId)
                            {
                                var rootTr = service.GetAssetBaseField(doc, oldCompId);
                                if (rootTr != null && !rootTr["m_Father"].IsDummy)
                                {
                                    origRootFather = (
                                        rootTr["m_Father"]["m_FileID"].IsDummy ? 0 : rootTr["m_Father"]["m_FileID"].AsInt,
                                        rootTr["m_Father"]["m_PathID"].IsDummy ? 0 : rootTr["m_Father"]["m_PathID"].AsLong);
                                }
                            }
                        }
                    }
                }
            }
            origGoComps[oldGoId] = compList;
        }

        // Step 2: Patch every cloned GameObject's m_Name (root gets "(Copy)") and m_Component array.
        foreach (var (oldGoId, newGoId) in goMap)
        {
            var newGoField = service.GetAssetBaseField(doc, newGoId);
            if (newGoField == null) continue;

            if (oldGoId == rootGoPathId && !newGoField["m_Name"].IsDummy)
            {
                string origName = newGoField["m_Name"].AsString ?? $"GameObject #{oldGoId}";
                newGoField["m_Name"].AsString = $"{origName} (Copy)";
                var e = doc.Entries.FirstOrDefault(x => x.PathId == newGoId);
                if (e != null) e.Name = $"{origName} (Copy)";
            }

            var compArr = newGoField["m_Component"].IsDummy ? AssetTypeValueField.DUMMY_FIELD : newGoField["m_Component"]["Array"];
            if (!compArr.IsDummy && compArr.Children != null && origGoComps.TryGetValue(oldGoId, out var cList))
            {
                int count = Math.Min(compArr.Children.Count, cList.Count);
                for (int i = 0; i < count; i++)
                {
                    var (fId, oldCompId, _) = cList[i];
                    if (fId == 0 && compMap.TryGetValue(oldCompId, out long newCompId))
                    {
                        var pptr = compArr.Children[i]["component"];
                        if (pptr.IsDummy) pptr = compArr.Children[i]["second"];
                        if (!pptr.IsDummy)
                            WritePPtr(pptr, 0, newCompId);
                    }
                }
            }
            service.CommitBaseField(doc, newGoId, newGoField);
        }

        // Step 3: Patch every cloned component's m_GameObject (and Transform m_Father / m_Children).
        var oldCompToOldGo = new Dictionary<long, long>();
        foreach (var (oldGoId, list) in origGoComps)
        {
            foreach (var (fId, oldCompId, _) in list)
            {
                if (fId == 0)
                    oldCompToOldGo[oldCompId] = oldGoId;
            }
        }

        foreach (var (oldCompId, newCompId) in compMap)
        {
            if (!oldCompToOldGo.TryGetValue(oldCompId, out long oldGoId) || !goMap.TryGetValue(oldGoId, out long newGoId))
                continue;

            var compField = service.GetAssetBaseField(doc, newCompId);
            if (compField != null)
            {
                if (!compField["m_GameObject"].IsDummy)
                    WritePPtr(compField["m_GameObject"], 0, newGoId);

                if (trMap.ContainsKey(oldCompId))
                {
                    if (!compField["m_Father"].IsDummy)
                    {
                        int faF = compField["m_Father"]["m_FileID"].IsDummy ? 0 : compField["m_Father"]["m_FileID"].AsInt;
                        long faId = compField["m_Father"]["m_PathID"].IsDummy ? 0 : compField["m_Father"]["m_PathID"].AsLong;
                        if (faF == 0 && trMap.TryGetValue(faId, out long newFaId))
                            WritePPtr(compField["m_Father"], 0, newFaId);
                    }

                    var chArr = compField["m_Children"].IsDummy ? AssetTypeValueField.DUMMY_FIELD : compField["m_Children"]["Array"];
                    if (!chArr.IsDummy && chArr.Children != null)
                    {
                        foreach (var chPtr in chArr.Children)
                        {
                            int cf = chPtr["m_FileID"].IsDummy ? 0 : chPtr["m_FileID"].AsInt;
                            long cId = chPtr["m_PathID"].IsDummy ? 0 : chPtr["m_PathID"].AsLong;
                            if (cf == 0 && trMap.TryGetValue(cId, out long newChildTrId))
                                WritePPtr(chPtr, 0, newChildTrId);
                        }
                    }
                }

                service.CommitBaseField(doc, newCompId, compField);
            }
            else if (doc.Instance.file.Header.Version >= 14)
            {
                // Binary fallback for custom MonoBehaviours without TypeTree/Managed schema: patch m_GameObject (first 12 bytes).
                byte[] raw = service.GetAssetRawBytes(doc, newCompId);
                if (raw.Length >= 12)
                {
                    BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(0, 4), 0);
                    BinaryPrimitives.WriteInt64LittleEndian(raw.AsSpan(4, 8), newGoId);
                    service.ImportRawBytes(doc, newCompId, raw);
                }
            }
        }

        // Step 4: If cloned root had a parent Transform in the same doc, append the cloned root Transform to m_Children.
        if (origRootFather.FileId == 0 && origRootFather.PathId != 0 &&
            origGoTransform.TryGetValue(rootGoPathId, out long oldRootTrId) &&
            trMap.TryGetValue(oldRootTrId, out long newRootTrId))
        {
            var pTr = service.GetAssetBaseField(doc, origRootFather.PathId);
            var chArr = pTr != null && !pTr["m_Children"].IsDummy ? pTr["m_Children"]["Array"] : AssetTypeValueField.DUMMY_FIELD;
            if (pTr != null && !chArr.IsDummy && chArr.Children != null)
            {
                var elem = ValueBuilder.DefaultValueFieldFromArrayTemplate(chArr);
                if (elem != null)
                {
                    WritePPtr(elem, 0, newRootTrId);
                    chArr.Children.Add(elem);
                    if (chArr.Value != null)
                        chArr.Value.AsArray = new AssetTypeArrayInfo { size = chArr.Children.Count };
                    service.CommitBaseField(doc, origRootFather.PathId, pTr);
                }
            }
        }

        newRootGoPathId = goMap[rootGoPathId];
        return true;
    }

    public static bool TryReparentObject(
        AssetsFileService service,
        SaladSceneData scene,
        SceneRenderObject childObj,
        SceneRenderObject? newParentObj,
        out string? error)
    {
        error = null;
        if (ReferenceEquals(childObj, newParentObj))
        {
            error = "Cannot parent an object to itself.";
            return false;
        }

        if (newParentObj != null)
        {
            if (!string.Equals(GetDocKey(childObj.SourceDoc), GetDocKey(newParentObj.SourceDoc), StringComparison.OrdinalIgnoreCase))
            {
                error = "Reparenting across different Unity asset files is not supported.";
                return false;
            }

            // Prevent cycles (dragging a parent into its own descendant).
            var check = newParentObj;
            var guard = new HashSet<SceneRenderObject>();
            while (check != null && guard.Add(check))
            {
                if (ReferenceEquals(check, childObj))
                {
                    error = "Cannot move a GameObject into its own child hierarchy.";
                    return false;
                }
                check = check.ParentTransformPathId != 0
                    ? scene.Objects.FirstOrDefault(o =>
                        o.TransformPathId == check.ParentTransformPathId &&
                        string.Equals(GetDocKey(o.SourceDoc), check.ParentTransformDocKey, StringComparison.OrdinalIgnoreCase))
                    : null;
            }
        }

        // No-op if parent is already the same.
        long newParentTrId = newParentObj?.TransformPathId ?? 0;
        if (childObj.ParentTransformPathId == newParentTrId &&
            (newParentObj == null || string.Equals(childObj.ParentTransformDocKey, GetDocKey(newParentObj.SourceDoc), StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var doc = childObj.SourceDoc;
        var childTr = service.GetAssetBaseField(doc, childObj.TransformPathId);
        if (childTr == null)
        {
            error = "Could not read child Transform component.";
            return false;
        }

        // Preserve world transform safely without Matrix4x4.Decompose shear/NaN distortion
        // (common when reparenting under a parent with non-uniform, negative, or near-zero scale).
        Matrix4x4 newParentWorldUnity = newParentObj?.WorldUnity ?? Matrix4x4.Identity;

        // Helper to extract world scale, pure rotation, and position by walking the hierarchy chain
        // (immune to shear artifacts caused by non-uniform parent scale).
        static (Vector3 Pos, Quaternion Rot, Vector3 Scale) GetWorldTRS(SaladSceneData s, SceneRenderObject o)
        {
            var chain = new Stack<SceneRenderObject>();
            var visited = new HashSet<SceneRenderObject>();
            var cur = o;
            while (cur != null && visited.Add(cur))
            {
                chain.Push(cur);
                cur = cur.ParentTransformPathId != 0
                    ? s.Objects.FirstOrDefault(x =>
                        x.TransformPathId == cur.ParentTransformPathId &&
                        string.Equals(GetDocKey(x.SourceDoc), cur.ParentTransformDocKey, StringComparison.OrdinalIgnoreCase))
                    : null;
            }

            Vector3 wPos = Vector3.Zero;
            Quaternion wRot = Quaternion.Identity;
            Vector3 wScale = Vector3.One;
            while (chain.Count > 0)
            {
                var node = chain.Pop();
                Vector3 scaledLocalPos = new(
                    node.LocalPosition.X * wScale.X,
                    node.LocalPosition.Y * wScale.Y,
                    node.LocalPosition.Z * wScale.Z);
                wPos += Vector3.Transform(scaledLocalPos, wRot);
                wRot = Quaternion.Normalize(wRot * node.LocalRotation);
                wScale = new Vector3(
                    wScale.X * node.LocalScale.X,
                    wScale.Y * node.LocalScale.Y,
                    wScale.Z * node.LocalScale.Z);
            }
            return (wPos, wRot, wScale);
        }

        static float SafeDivide(float a, float b)
        {
            if (MathF.Abs(b) < 1e-6f)
                return a;
            float res = a / b;
            return float.IsFinite(res) ? res : a;
        }

        var (childWPos, childWRot, childWScale) = GetWorldTRS(scene, childObj);
        var (_, parentWRot, parentWScale) = newParentObj != null
            ? GetWorldTRS(scene, newParentObj)
            : (Vector3.Zero, Quaternion.Identity, Vector3.One);

        Vector3 newLocalPos = childWPos;
        if (newParentObj != null && Matrix4x4.Invert(newParentWorldUnity, out var invNewParent))
        {
            Vector3 transformedPos = Vector3.Transform(childWPos, invNewParent);
            if (IsFiniteVec(transformedPos))
                newLocalPos = transformedPos;
        }

        Quaternion newLocalRot = Quaternion.Normalize(Quaternion.Inverse(parentWRot) * childWRot);
        if (float.IsNaN(newLocalRot.X) || newLocalRot.LengthSquared() < 1e-6f)
            newLocalRot = childObj.LocalRotation;

        Vector3 newLocalScale = new(
            SafeDivide(childWScale.X, parentWScale.X),
            SafeDivide(childWScale.Y, parentWScale.Y),
            SafeDivide(childWScale.Z, parentWScale.Z));
        if (!IsFiniteVec(newLocalScale))
            newLocalScale = childObj.LocalScale;

        // Remove from old parent's m_Children array (if in same doc).
        SceneRenderObject? oldParentObj = null;
        if (childObj.ParentTransformPathId != 0)
        {
            oldParentObj = scene.Objects.FirstOrDefault(o =>
                o.TransformPathId == childObj.ParentTransformPathId &&
                string.Equals(GetDocKey(o.SourceDoc), childObj.ParentTransformDocKey, StringComparison.OrdinalIgnoreCase));

            if (string.Equals(childObj.ParentTransformDocKey, GetDocKey(doc), StringComparison.OrdinalIgnoreCase))
            {
                var oldParentTr = service.GetAssetBaseField(doc, childObj.ParentTransformPathId);
                var oldChArr = oldParentTr != null && !oldParentTr["m_Children"].IsDummy ? oldParentTr["m_Children"]["Array"] : AssetTypeValueField.DUMMY_FIELD;
                if (oldParentTr != null && !oldChArr.IsDummy && oldChArr.Children != null)
                {
                    int removed = oldChArr.Children.RemoveAll(c =>
                        (c["m_FileID"].IsDummy || c["m_FileID"].AsInt == 0) &&
                        c["m_PathID"].AsLong == childObj.TransformPathId);
                    if (removed > 0)
                    {
                        if (oldChArr.Value != null)
                            oldChArr.Value.AsArray = new AssetTypeArrayInfo { size = oldChArr.Children.Count };
                        service.CommitBaseField(doc, childObj.ParentTransformPathId, oldParentTr);
                    }
                }
            }
        }

        // Add to new parent's m_Children array.
        if (newParentObj != null)
        {
            var newParentTr = service.GetAssetBaseField(doc, newParentObj.TransformPathId);
            var newChArr = newParentTr != null && !newParentTr["m_Children"].IsDummy ? newParentTr["m_Children"]["Array"] : AssetTypeValueField.DUMMY_FIELD;
            if (newParentTr == null || newChArr.IsDummy || newChArr.Children == null)
            {
                error = "Could not read target parent Transform m_Children array.";
                return false;
            }

            bool alreadyInList = newChArr.Children.Any(c =>
                (c["m_FileID"].IsDummy || c["m_FileID"].AsInt == 0) &&
                c["m_PathID"].AsLong == childObj.TransformPathId);
            if (!alreadyInList)
            {
                var elem = ValueBuilder.DefaultValueFieldFromArrayTemplate(newChArr);
                if (elem != null)
                {
                    WritePPtr(elem, 0, childObj.TransformPathId);
                    newChArr.Children.Add(elem);
                    if (newChArr.Value != null)
                        newChArr.Value.AsArray = new AssetTypeArrayInfo { size = newChArr.Children.Count };
                    service.CommitBaseField(doc, newParentObj.TransformPathId, newParentTr);
                }
            }
        }

        // Update child's m_Father pointer.
        if (!childTr["m_Father"].IsDummy)
            WritePPtr(childTr["m_Father"], 0, newParentTrId);
        service.CommitBaseField(doc, childObj.TransformPathId, childTr);

        // Update in-memory scene graph & commit preserved local transform.
        oldParentObj?.Children.Remove(childObj);
        newParentObj?.Children.Add(childObj);
        childObj.ParentTransformPathId = newParentTrId;
        childObj.ParentTransformDocKey = newParentObj != null ? GetDocKey(newParentObj.SourceDoc) : string.Empty;
        childObj.ParentWorldUnity = newParentWorldUnity;

        ApplyLocalTransformUpdate(service, scene, childObj, newLocalPos, newLocalRot, newLocalScale, commitToDocument: true, out _);
        PropagateActiveState(childObj, (newParentObj?.IsActiveInHierarchy ?? true) && childObj.IsActiveSelf);
        return true;
    }
}
