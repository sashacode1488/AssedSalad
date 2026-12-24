using System.Numerics;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using AssetSalad.Core.Models;

namespace AssetSalad.Core.Services;

public enum EssentialComponentKind
{
    BoxCollider,
    SphereCollider,
    CapsuleCollider,
    MeshCollider,
    Rigidbody,
    BoxCollider2D,
    CircleCollider2D,
    Rigidbody2D
}

public enum ColliderShapeKind
{
    Box,
    Sphere,
    Capsule
}

public sealed record ColliderWireframeData(
    ColliderShapeKind Shape,
    Vector3 UnityCenter,
    Vector3 UnitySize,
    float Radius,
    float Height,
    int Direction,
    bool IsTrigger);

public sealed record AttachedComponentInfo(
    long PathId,
    int FileId,
    int ClassId,
    string TypeName,
    string Summary,
    bool IsEssentialPhysicsOrCollider,
    bool IsRemovable,
    ColliderWireframeData? Wireframe);

public sealed class AddComponentOptions
{
    public bool IsTrigger { get; set; }
    public Vector3 Center { get; set; } = Vector3.Zero;
    public Vector3 Size { get; set; } = Vector3.One;
    public float Radius { get; set; } = 0.5f;
    public float Height { get; set; } = 2.0f;
    public int Direction { get; set; } = 1; // 0=X, 1=Y, 2=Z
    public bool Convex { get; set; }
    public float Mass { get; set; } = 1.0f;
    public float Drag { get; set; }
    public float AngularDrag { get; set; } = 0.05f;
    public bool UseGravity { get; set; } = true;
    public bool IsKinematic { get; set; }
    public int CollisionDetection { get; set; } // 0=Discrete, 1=Continuous, 2=ContinuousDynamic
    public bool FreezeRotationX { get; set; }
    public bool FreezeRotationY { get; set; }
    public bool FreezeRotationZ { get; set; }
    public int BodyType2D { get; set; } // 0=Dynamic, 1=Kinematic, 2=Static
    public float GravityScale2D { get; set; } = 1.0f;
}

/// <summary>
/// Manages reading, auto-fitting, adding, and removing essential Unity collider and physics components.
/// </summary>
public static class ComponentEditService
{
    private static readonly HashSet<string> EssentialTypeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "BoxCollider",
        "SphereCollider",
        "CapsuleCollider",
        "MeshCollider",
        "Rigidbody",
        "BoxCollider2D",
        "CircleCollider2D",
        "Rigidbody2D"
    };

    public static bool IsEssentialTypeName(string? typeName)
        => !string.IsNullOrEmpty(typeName) && EssentialTypeNames.Contains(typeName);

    public static int GetClassId(EssentialComponentKind kind) => kind switch
    {
        EssentialComponentKind.BoxCollider => 65,
        EssentialComponentKind.SphereCollider => 135,
        EssentialComponentKind.CapsuleCollider => 136,
        EssentialComponentKind.MeshCollider => 64,
        EssentialComponentKind.Rigidbody => 54,
        EssentialComponentKind.BoxCollider2D => 61,
        EssentialComponentKind.CircleCollider2D => 58,
        EssentialComponentKind.Rigidbody2D => 50,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported component kind.")
    };

    public static string GetDisplayName(EssentialComponentKind kind) => kind switch
    {
        EssentialComponentKind.BoxCollider => "BoxCollider (3D)",
        EssentialComponentKind.SphereCollider => "SphereCollider (3D)",
        EssentialComponentKind.CapsuleCollider => "CapsuleCollider (3D)",
        EssentialComponentKind.MeshCollider => "MeshCollider (3D)",
        EssentialComponentKind.Rigidbody => "Rigidbody (3D Physics)",
        EssentialComponentKind.BoxCollider2D => "BoxCollider2D",
        EssentialComponentKind.CircleCollider2D => "CircleCollider2D",
        EssentialComponentKind.Rigidbody2D => "Rigidbody2D",
        _ => kind.ToString()
    };

    public static string GetDescription(EssentialComponentKind kind) => kind switch
    {
        EssentialComponentKind.BoxCollider => "Solid 3D box collision volume (auto-sized to mesh bounds).",
        EssentialComponentKind.SphereCollider => "Solid 3D spherical collision volume (fast broad-phase checks).",
        EssentialComponentKind.CapsuleCollider => "Solid 3D capsule volume oriented along the longest axis.",
        EssentialComponentKind.MeshCollider => "Exact triangle-mesh collider linked to the object's MeshFilter.",
        EssentialComponentKind.Rigidbody => "Enables 3D physics simulation (gravity, mass, forces, collisions).",
        EssentialComponentKind.BoxCollider2D => "2D rectangular collision volume for sprites and 2D physics.",
        EssentialComponentKind.CircleCollider2D => "2D circular collision volume for sprites and 2D physics.",
        EssentialComponentKind.Rigidbody2D => "Enables 2D physics simulation (body type, mass, gravity scale).",
        _ => string.Empty
    };

    public static bool IsCollider(EssentialComponentKind kind)
        => kind is not EssentialComponentKind.Rigidbody and not EssentialComponentKind.Rigidbody2D;

    public static bool Is3DCollider(EssentialComponentKind kind)
        => kind is EssentialComponentKind.BoxCollider
            or EssentialComponentKind.SphereCollider
            or EssentialComponentKind.CapsuleCollider
            or EssentialComponentKind.MeshCollider;

    public static bool ComputeAutoFitLocalBounds(
        AssetsFileService service,
        OpenAssetsDocument goDoc,
        long goPathId,
        SceneRenderObject? sceneObj,
        SaladSceneData? scene,
        out Vector3 unityCenter,
        out Vector3 unitySize)
    {
        unityCenter = Vector3.Zero;
        unitySize = Vector3.One;

        // Case 1: Static-batched object uses only its active submesh vertices, transformed back into local Unity space.
        if (sceneObj != null &&
            sceneObj.IsStaticBatched &&
            sceneObj.MeshKey != null &&
            scene != null &&
            scene.Meshes.TryGetValue(sceneObj.MeshKey, out var batchedMesh) &&
            batchedMesh.Vertices.Length > 0 &&
            Matrix4x4.Invert(sceneObj.WorldUnity, out var invWorldUnity))
        {
            int subLen = Math.Max(1, batchedMesh.SubMeshTriangleStarts.Length);
            int[] activeSubs = SceneViewerService.GetActiveSubMeshIndices(sceneObj, subLen);
            var tris = batchedMesh.TriangleIndices;
            var verts = batchedMesh.Vertices;
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            bool any = false;

            foreach (int s in activeSubs)
            {
                int start = s < batchedMesh.SubMeshTriangleStarts.Length ? batchedMesh.SubMeshTriangleStarts[s] : 0;
                int end = (s + 1 < batchedMesh.SubMeshTriangleStarts.Length) ? batchedMesh.SubMeshTriangleStarts[s + 1] : tris.Length;
                for (int t = start; t < end && t < tris.Length; t++)
                {
                    int idx = tris[t];
                    if ((uint)idx >= (uint)verts.Length) continue;
                    Vector3 pGl = Vector3.Transform(verts[idx], sceneObj.WorldMatrix);
                    Vector3 pUnityWorld = new(-pGl.X, pGl.Y, pGl.Z);
                    Vector3 pLocal = Vector3.Transform(pUnityWorld, invWorldUnity);
                    if (!IsFinite(pLocal)) continue;
                    min = Vector3.Min(min, pLocal);
                    max = Vector3.Max(max, pLocal);
                    any = true;
                }
            }

            if (any)
            {
                unityCenter = (min + max) * 0.5f;
                unitySize = Vector3.Max(max - min, new Vector3(0.02f));
                return true;
            }
        }

        // Case 2: Standard MeshFilter or SkinnedMeshRenderer m_Mesh bounds
        var goField = service.GetAssetBaseField(goDoc, goPathId);
        if (goField == null)
            return false;

        var openDocs = service.GetAllLoadedDocuments();
        if (TryFindComponentOnGo(service, goDoc, goField, openDocs, "MeshFilter", out var mfDoc, out _, out var mfField) && mfField != null ||
            TryFindComponentOnGo(service, goDoc, goField, openDocs, "SkinnedMeshRenderer", out mfDoc, out _, out mfField) && mfField != null)
        {
            var meshPtr = mfField["m_Mesh"];
            if (!meshPtr.IsDummy)
            {
                int mFileId = meshPtr["m_FileID"].IsDummy ? 0 : meshPtr["m_FileID"].AsInt;
                long mPathId = meshPtr["m_PathID"].IsDummy ? 0 : meshPtr["m_PathID"].AsLong;
                if (mPathId != 0)
                {
                    var meshDoc = ResolveExternalOrSelf(service, mfDoc!, mFileId, openDocs);
                    if (meshDoc != null)
                    {
                        var meshField = service.GetAssetBaseField(meshDoc, mPathId);
                        if (meshField != null)
                        {
                            var aabb = meshField["m_LocalAABB"];
                            if (!aabb.IsDummy)
                            {
                                Vector3 c = ReadVec3(aabb["m_Center"], Vector3.Zero);
                                Vector3 e = ReadVec3(aabb["m_Extent"], Vector3.Zero);
                                if (e.LengthSquared() > 1e-8f && IsFinite(c) && IsFinite(e))
                                {
                                    unityCenter = c;
                                    unitySize = Vector3.Max(e * 2f, new Vector3(0.02f));
                                    return true;
                                }
                            }

                            if (MeshExportService.TryExtractPreviewData(meshDoc, meshField, out var preview, out _) &&
                                preview != null && preview.Vertices.Length > 0)
                            {
                                var min = new Vector3(float.MaxValue);
                                var max = new Vector3(float.MinValue);
                                foreach (var v in preview.Vertices)
                                {
                                    var vu = new Vector3(-v.X, v.Y, v.Z);
                                    if (!IsFinite(vu)) continue;
                                    min = Vector3.Min(min, vu);
                                    max = Vector3.Max(max, vu);
                                }
                                if (min.X <= max.X)
                                {
                                    unityCenter = (min + max) * 0.5f;
                                    unitySize = Vector3.Max(max - min, new Vector3(0.02f));
                                    return true;
                                }
                            }
                        }
                    }
                }
            }
        }

        // Case 3: SpriteRenderer quad size
        if (TryFindComponentOnGo(service, goDoc, goField, openDocs, "SpriteRenderer", out var srDoc, out _, out var srField) && srField != null)
        {
            var spPtr = srField["m_Sprite"];
            if (!spPtr.IsDummy)
            {
                int spFileId = spPtr["m_FileID"].IsDummy ? 0 : spPtr["m_FileID"].AsInt;
                long spPathId = spPtr["m_PathID"].IsDummy ? 0 : spPtr["m_PathID"].AsLong;
                if (spPathId != 0)
                {
                    var spDoc = ResolveExternalOrSelf(service, srDoc!, spFileId, openDocs);
                    if (spDoc != null && AssetObjectService.TryReadSprite(service, spDoc, spPathId, out var sp, out _) && sp != null)
                    {
                        float ppu = sp.PixelsPerUnit > 0.001f ? sp.PixelsPerUnit : 100f;
                        float w = Math.Max(0.05f, sp.RectW / ppu);
                        float h = Math.Max(0.05f, sp.RectH / ppu);
                        unityCenter = Vector3.Zero;
                        unitySize = new Vector3(w, h, 0.2f);
                        return true;
                    }
                }
            }
        }

        return false;
    }

    public static AddComponentOptions BuildDefaultOptions(
        AssetsFileService service,
        OpenAssetsDocument goDoc,
        long goPathId,
        EssentialComponentKind kind,
        SceneRenderObject? sceneObj = null,
        SaladSceneData? scene = null)
    {
        ComputeAutoFitLocalBounds(service, goDoc, goPathId, sceneObj, scene, out var center, out var size);

        int direction = 1;
        float height = size.Y;
        float maxOther = Math.Max(size.X, size.Z);
        if (size.X >= size.Y && size.X >= size.Z)
        {
            direction = 0;
            height = size.X;
            maxOther = Math.Max(size.Y, size.Z);
        }
        else if (size.Z >= size.X && size.Z >= size.Y)
        {
            direction = 2;
            height = size.Z;
            maxOther = Math.Max(size.X, size.Y);
        }

        float sphereRadius = Math.Max(0.05f, Math.Max(size.X, Math.Max(size.Y, size.Z)) * 0.5f);
        float capsuleRadius = Math.Max(0.05f, maxOther * 0.5f);

        bool convexDefault = false;
        if (kind == EssentialComponentKind.MeshCollider)
            convexDefault = HasDynamicRigidbody(service, goDoc, goPathId);

        return new AddComponentOptions
        {
            Center = center,
            Size = size,
            Radius = kind == EssentialComponentKind.CapsuleCollider ? capsuleRadius : sphereRadius,
            Height = Math.Max(capsuleRadius * 2f, height),
            Direction = direction,
            Convex = convexDefault,
            Mass = 1.0f,
            Drag = 0.0f,
            AngularDrag = 0.05f,
            UseGravity = true,
            IsKinematic = false,
            GravityScale2D = 1.0f,
            BodyType2D = 0
        };
    }

    public static bool TryAddComponent(
        AssetsFileService service,
        OpenAssetsDocument goDoc,
        long goPathId,
        EssentialComponentKind kind,
        AddComponentOptions? options,
        out long componentPathId,
        out string? error,
        SceneRenderObject? sceneObj = null,
        SaladSceneData? scene = null)
    {
        componentPathId = 0;
        error = null;

        var goField = service.GetAssetBaseField(goDoc, goPathId);
        if (goField == null)
        {
            error = "Could not read target GameObject.";
            return false;
        }

        var existing = GetAttachedComponents(service, goDoc, goPathId, onlyCollidersAndPhysics: false);
        bool hasRb3d = existing.Any(c => string.Equals(c.TypeName, "Rigidbody", StringComparison.OrdinalIgnoreCase));
        bool hasRb2d = existing.Any(c => string.Equals(c.TypeName, "Rigidbody2D", StringComparison.OrdinalIgnoreCase));

        if (kind == EssentialComponentKind.Rigidbody)
        {
            if (hasRb3d)
            {
                error = "This GameObject already has a Rigidbody.";
                return false;
            }
            if (hasRb2d)
            {
                error = "Cannot add 3D Rigidbody to a GameObject that already has Rigidbody2D.";
                return false;
            }
        }
        else if (kind == EssentialComponentKind.Rigidbody2D)
        {
            if (hasRb2d)
            {
                error = "This GameObject already has a Rigidbody2D.";
                return false;
            }
            if (hasRb3d)
            {
                error = "Cannot add Rigidbody2D to a GameObject that already has a 3D Rigidbody.";
                return false;
            }
        }

        options ??= BuildDefaultOptions(service, goDoc, goPathId, kind, sceneObj, scene);
        int classId = GetClassId(kind);

        bool created = service.TryCreateAsset(
            goDoc,
            classId,
            null,
            field => ConfigureComponentField(service, goDoc, goPathId, kind, options, hasRb3d, field, sceneObj),
            out componentPathId,
            out _,
            out error);

        if (!created)
            return false;

        var compArr = goField["m_Component"].IsDummy ? AssetTypeValueField.DUMMY_FIELD : goField["m_Component"]["Array"];
        if (compArr.IsDummy || compArr.Children == null)
        {
            service.MarkAssetRemoved(goDoc, componentPathId);
            componentPathId = 0;
            error = "GameObject has no m_Component array.";
            return false;
        }

        AddComponentPtr(compArr, classId, 0, componentPathId);
        service.CommitBaseField(goDoc, goPathId, goField);

        // If a non-kinematic Rigidbody was just added, mark existing non-convex MeshColliders as convex.
        if (kind == EssentialComponentKind.Rigidbody && !options.IsKinematic)
        {
            foreach (var c in existing)
            {
                if (c.FileId == 0 && string.Equals(c.TypeName, "MeshCollider", StringComparison.OrdinalIgnoreCase))
                {
                    var mc = service.GetAssetBaseField(goDoc, c.PathId);
                    if (mc != null && !mc["m_Convex"].IsDummy && !mc["m_Convex"].AsBool)
                    {
                        WriteBoolLike(mc["m_Convex"], true);
                        service.CommitBaseField(goDoc, c.PathId, mc);
                    }
                }
            }
        }

        if (sceneObj != null)
            SceneViewerService.RefreshObjectComponents(service, sceneObj);

        return true;
    }

    public static bool TryRemoveComponent(
        AssetsFileService service,
        OpenAssetsDocument goDoc,
        long goPathId,
        long componentPathId,
        out string? error,
        SceneRenderObject? sceneObj = null)
    {
        error = null;

        var compEntry = goDoc.Entries.FirstOrDefault(e => e.PathId == componentPathId && !e.IsRemoved);
        if (compEntry != null &&
            (string.Equals(compEntry.TypeName, "Transform", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(compEntry.TypeName, "RectTransform", StringComparison.OrdinalIgnoreCase)))
        {
            error = "Transform / RectTransform cannot be removed from a GameObject.";
            return false;
        }

        var goField = service.GetAssetBaseField(goDoc, goPathId);
        if (goField == null)
        {
            error = "Could not read GameObject.";
            return false;
        }

        var compArr = goField["m_Component"].IsDummy ? AssetTypeValueField.DUMMY_FIELD : goField["m_Component"]["Array"];
        if (compArr.IsDummy || compArr.Children == null)
        {
            error = "GameObject has no m_Component array.";
            return false;
        }

        int removed = compArr.Children.RemoveAll(item =>
        {
            var ptr = item["component"];
            if (ptr.IsDummy) ptr = item["second"];
            if (ptr.IsDummy) return false;
            int fId = ptr["m_FileID"].IsDummy ? 0 : ptr["m_FileID"].AsInt;
            long pId = ptr["m_PathID"].IsDummy ? 0 : ptr["m_PathID"].AsLong;
            return fId == 0 && pId == componentPathId;
        });

        if (removed == 0)
        {
            error = $"Component #{componentPathId} is not attached to this GameObject.";
            return false;
        }

        if (compArr.Value != null)
            compArr.Value.AsArray = new AssetTypeArrayInfo { size = compArr.Children.Count };

        service.CommitBaseField(goDoc, goPathId, goField);
        try { service.MarkAssetRemoved(goDoc, componentPathId); } catch { /* ignore */ }

        if (sceneObj != null)
            SceneViewerService.RefreshObjectComponents(service, sceneObj);

        return true;
    }

    public static List<AttachedComponentInfo> GetAttachedComponents(
        AssetsFileService service,
        OpenAssetsDocument goDoc,
        long goPathId,
        bool onlyCollidersAndPhysics = false)
    {
        var result = new List<AttachedComponentInfo>();
        var goField = service.GetAssetBaseField(goDoc, goPathId);
        if (goField == null)
            return result;

        var compArr = goField["m_Component"].IsDummy ? AssetTypeValueField.DUMMY_FIELD : goField["m_Component"]["Array"];
        if (compArr.IsDummy || compArr.Children == null)
            return result;

        var openDocs = service.GetAllLoadedDocuments();
        foreach (var item in compArr.Children)
        {
            var ptr = item["component"];
            if (ptr.IsDummy) ptr = item["second"];
            if (ptr.IsDummy) continue;

            int fId = ptr["m_FileID"].IsDummy ? 0 : ptr["m_FileID"].AsInt;
            long cId = ptr["m_PathID"].IsDummy ? 0 : ptr["m_PathID"].AsLong;
            if (cId == 0) continue;

            var compDoc = ResolveExternalOrSelf(service, goDoc, fId, openDocs);
            if (compDoc == null) continue;

            var entry = compDoc.Entries.FirstOrDefault(e => e.PathId == cId && !e.IsRemoved);
            if (entry == null) continue;

            bool isEssential = IsEssentialTypeName(entry.TypeName);
            if (onlyCollidersAndPhysics && !isEssential)
                continue;

            result.Add(ReadSingleComponentInfo(service, compDoc, cId, fId, entry));
        }

        return result;
    }

    public static AttachedComponentInfo ReadSingleComponentInfo(
        AssetsFileService service,
        OpenAssetsDocument compDoc,
        long compPathId,
        int fileId,
        AssetEntry entry)
    {
        string typeName = entry.TypeName;
        bool isTransform = string.Equals(typeName, "Transform", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(typeName, "RectTransform", StringComparison.OrdinalIgnoreCase);
        bool isEssential = IsEssentialTypeName(typeName);
        bool isRemovable = fileId == 0 && !isTransform;

        string summary = typeName;
        ColliderWireframeData? wireframe = null;

        if (isEssential)
        {
            var f = service.GetAssetBaseField(compDoc, compPathId);
            if (f != null)
            {
                switch (typeName)
                {
                    case "BoxCollider":
                    {
                        bool trig = ReadBoolLike(f["m_IsTrigger"], false);
                        Vector3 c = ReadVec3(f["m_Center"], Vector3.Zero);
                        Vector3 s = ReadVec3(f["m_Size"], Vector3.One);
                        summary = $"BoxCollider ({Fmt(s.X)}x{Fmt(s.Y)}x{Fmt(s.Z)}){(trig ? " Trigger" : "")}";
                        wireframe = new ColliderWireframeData(ColliderShapeKind.Box, c, s, 0f, 0f, 1, trig);
                        break;
                    }
                    case "SphereCollider":
                    {
                        bool trig = ReadBoolLike(f["m_IsTrigger"], false);
                        Vector3 c = ReadVec3(f["m_Center"], Vector3.Zero);
                        float r = f["m_Radius"].IsDummy ? 0.5f : f["m_Radius"].AsFloat;
                        summary = $"SphereCollider (r={Fmt(r)}){(trig ? " Trigger" : "")}";
                        wireframe = new ColliderWireframeData(ColliderShapeKind.Sphere, c, Vector3.One * (r * 2f), r, 0f, 1, trig);
                        break;
                    }
                    case "CapsuleCollider":
                    {
                        bool trig = ReadBoolLike(f["m_IsTrigger"], false);
                        Vector3 c = ReadVec3(f["m_Center"], Vector3.Zero);
                        float r = f["m_Radius"].IsDummy ? 0.5f : f["m_Radius"].AsFloat;
                        float h = f["m_Height"].IsDummy ? 2.0f : f["m_Height"].AsFloat;
                        int dir = f["m_Direction"].IsDummy ? 1 : f["m_Direction"].AsInt;
                        string axis = dir == 0 ? "X" : (dir == 2 ? "Z" : "Y");
                        summary = $"CapsuleCollider (r={Fmt(r)}, h={Fmt(h)}, {axis}){(trig ? " Trigger" : "")}";
                        wireframe = new ColliderWireframeData(ColliderShapeKind.Capsule, c, Vector3.One, r, h, dir, trig);
                        break;
                    }
                    case "MeshCollider":
                    {
                        bool trig = ReadBoolLike(f["m_IsTrigger"], false);
                        bool convex = ReadBoolLike(f["m_Convex"], false);
                        summary = $"MeshCollider ({(convex ? "Convex" : "Concave")}{(trig ? ", Trigger" : "")})";
                        break;
                    }
                    case "Rigidbody":
                    {
                        float mass = f["m_Mass"].IsDummy ? 1f : f["m_Mass"].AsFloat;
                        bool grav = ReadBoolLike(f["m_UseGravity"], true);
                        bool kin = ReadBoolLike(f["m_IsKinematic"], false);
                        summary = $"Rigidbody (m={Fmt(mass)}, {(kin ? "Kinematic" : (grav ? "Gravity" : "NoGrav"))})";
                        break;
                    }
                    case "BoxCollider2D":
                    {
                        bool trig = ReadBoolLike(f["m_IsTrigger"], false);
                        Vector2 s = ReadVec2(f["m_Size"], Vector2.One);
                        summary = $"BoxCollider2D ({Fmt(s.X)}x{Fmt(s.Y)}){(trig ? " Trigger" : "")}";
                        break;
                    }
                    case "CircleCollider2D":
                    {
                        bool trig = ReadBoolLike(f["m_IsTrigger"], false);
                        float r = f["m_Radius"].IsDummy ? 0.5f : f["m_Radius"].AsFloat;
                        summary = $"CircleCollider2D (r={Fmt(r)}){(trig ? " Trigger" : "")}";
                        break;
                    }
                    case "Rigidbody2D":
                    {
                        float mass = f["m_Mass"].IsDummy ? 1f : f["m_Mass"].AsFloat;
                        int bodyType = f["m_BodyType"].IsDummy ? 0 : f["m_BodyType"].AsInt;
                        string bt = bodyType == 1 ? "Kinematic" : (bodyType == 2 ? "Static" : "Dynamic");
                        summary = $"Rigidbody2D ({bt}, m={Fmt(mass)})";
                        break;
                    }
                }
            }
        }

        return new AttachedComponentInfo(compPathId, fileId, entry.TypeId, typeName, summary, isEssential, isRemovable, wireframe);
    }

    private static void ConfigureComponentField(
        AssetsFileService service,
        OpenAssetsDocument goDoc,
        long goPathId,
        EssentialComponentKind kind,
        AddComponentOptions opts,
        bool hasRb3d,
        AssetTypeValueField f,
        SceneRenderObject? sceneObj)
    {
        WritePPtr(f["m_GameObject"], 0, goPathId);
        if (!f["m_Enabled"].IsDummy)
            WriteBoolLike(f["m_Enabled"], true);

        switch (kind)
        {
            case EssentialComponentKind.BoxCollider:
                WriteBoolLike(f["m_IsTrigger"], opts.IsTrigger);
                WriteVec3(f["m_Center"], opts.Center);
                WriteVec3(f["m_Size"], Vector3.Max(opts.Size, new Vector3(0.001f)));
                break;

            case EssentialComponentKind.SphereCollider:
                WriteBoolLike(f["m_IsTrigger"], opts.IsTrigger);
                WriteVec3(f["m_Center"], opts.Center);
                if (!f["m_Radius"].IsDummy) f["m_Radius"].AsFloat = Math.Max(0.001f, opts.Radius);
                break;

            case EssentialComponentKind.CapsuleCollider:
                WriteBoolLike(f["m_IsTrigger"], opts.IsTrigger);
                WriteVec3(f["m_Center"], opts.Center);
                if (!f["m_Radius"].IsDummy) f["m_Radius"].AsFloat = Math.Max(0.001f, opts.Radius);
                if (!f["m_Height"].IsDummy) f["m_Height"].AsFloat = Math.Max(0.001f, opts.Height);
                if (!f["m_Direction"].IsDummy) f["m_Direction"].AsInt = Math.Clamp(opts.Direction, 0, 2);
                break;

            case EssentialComponentKind.MeshCollider:
            {
                bool mustBeConvex = opts.IsTrigger || (hasRb3d && !IsRigidbodyKinematic(service, goDoc, goPathId));
                WriteBoolLike(f["m_IsTrigger"], opts.IsTrigger);
                WriteBoolLike(f["m_Convex"], opts.Convex || mustBeConvex);

                if (!f["m_SkinWidth"].IsDummy)
                {
                    if (!f["m_CookingOptions"].IsDummy) f["m_CookingOptions"].AsInt = 14;
                    f["m_SkinWidth"].AsFloat = 0.01f;
                }
                else if (!f["m_CookingOptions"].IsDummy)
                {
                    f["m_CookingOptions"].AsInt = 30;
                }

                // Auto-link Mesh from MeshFilter / SkinnedMeshRenderer
                int meshFileId = 0;
                long meshPathId = 0;
                var goField = service.GetAssetBaseField(goDoc, goPathId);
                var openDocs = service.GetAllLoadedDocuments();
                if (goField != null &&
                    (TryFindComponentOnGo(service, goDoc, goField, openDocs, "MeshFilter", out _, out _, out var mf) && mf != null ||
                     TryFindComponentOnGo(service, goDoc, goField, openDocs, "SkinnedMeshRenderer", out _, out _, out mf) && mf != null))
                {
                    var mp = mf["m_Mesh"];
                    if (!mp.IsDummy)
                    {
                        meshFileId = mp["m_FileID"].IsDummy ? 0 : mp["m_FileID"].AsInt;
                        meshPathId = mp["m_PathID"].IsDummy ? 0 : mp["m_PathID"].AsLong;
                    }
                }
                if (meshPathId == 0 && sceneObj is { IsStaticBatched: false, MeshDoc: not null, MeshPathId: not 0 })
                {
                    meshFileId = service.EnsureExternalFileId(goDoc, sceneObj.MeshDoc);
                    meshPathId = sceneObj.MeshPathId;
                }
                WritePPtr(f["m_Mesh"], meshFileId, meshPathId);
                break;
            }

            case EssentialComponentKind.Rigidbody:
            {
                if (!f["m_Mass"].IsDummy) f["m_Mass"].AsFloat = Math.Max(0.0001f, opts.Mass);
                if (!f["m_Drag"].IsDummy) f["m_Drag"].AsFloat = Math.Max(0f, opts.Drag);
                if (!f["m_AngularDrag"].IsDummy) f["m_AngularDrag"].AsFloat = Math.Max(0f, opts.AngularDrag);
                WriteBoolLike(f["m_UseGravity"], opts.UseGravity);
                WriteBoolLike(f["m_IsKinematic"], opts.IsKinematic);
                if (!f["m_Interpolate"].IsDummy) WriteIntLike(f["m_Interpolate"], 0);
                int constraints = (opts.FreezeRotationX ? 16 : 0) | (opts.FreezeRotationY ? 32 : 0) | (opts.FreezeRotationZ ? 64 : 0);
                if (!f["m_Constraints"].IsDummy) f["m_Constraints"].AsInt = constraints;
                if (!f["m_CollisionDetection"].IsDummy) f["m_CollisionDetection"].AsInt = Math.Clamp(opts.CollisionDetection, 0, 3);

                // Unity 2022.2+ / Unity 6 required inertia fields
                if (!f["m_ImplicitCom"].IsDummy) WriteBoolLike(f["m_ImplicitCom"], true);
                if (!f["m_ImplicitTensor"].IsDummy) WriteBoolLike(f["m_ImplicitTensor"], true);
                WriteVec3(f["m_InertiaTensor"], Vector3.One);
                WriteVec4(f["m_InertiaRotation"], 0f, 0f, 0f, 1f);
                break;
            }

            case EssentialComponentKind.BoxCollider2D:
            {
                if (!f["m_Density"].IsDummy) f["m_Density"].AsFloat = 1f;
                WriteBoolLike(f["m_IsTrigger"], opts.IsTrigger);
                Vector2 sz = new(Math.Max(0.01f, opts.Size.X), Math.Max(0.01f, opts.Size.Y));
                WriteVec2(f["m_Offset"], new Vector2(opts.Center.X, opts.Center.Y));
                WriteVec2(f["m_Size"], sz);
                SetUnity2022ContactBitFields(f);
                var stp = f["m_SpriteTilingProperty"];
                if (!stp.IsDummy)
                {
                    WriteVec2(stp["oldSize"], sz);
                    WriteVec2(stp["newSize"], sz);
                }
                break;
            }

            case EssentialComponentKind.CircleCollider2D:
                if (!f["m_Density"].IsDummy) f["m_Density"].AsFloat = 1f;
                WriteBoolLike(f["m_IsTrigger"], opts.IsTrigger);
                WriteVec2(f["m_Offset"], new Vector2(opts.Center.X, opts.Center.Y));
                if (!f["m_Radius"].IsDummy) f["m_Radius"].AsFloat = Math.Max(0.01f, opts.Radius);
                SetUnity2022ContactBitFields(f);
                break;

            case EssentialComponentKind.Rigidbody2D:
                if (!f["m_BodyType"].IsDummy) f["m_BodyType"].AsInt = Math.Clamp(opts.BodyType2D, 0, 2);
                WriteBoolLike(f["m_Simulated"], true);
                if (!f["m_Mass"].IsDummy) f["m_Mass"].AsFloat = Math.Max(0.0001f, opts.Mass);
                if (!f["m_LinearDrag"].IsDummy) f["m_LinearDrag"].AsFloat = Math.Max(0f, opts.Drag);
                if (!f["m_AngularDrag"].IsDummy) f["m_AngularDrag"].AsFloat = Math.Max(0f, opts.AngularDrag);
                if (!f["m_GravityScale"].IsDummy) f["m_GravityScale"].AsFloat = opts.GravityScale2D;
                if (!f["m_SleepingMode"].IsDummy) f["m_SleepingMode"].AsInt = 1; // StartAwake
                if (!f["m_CollisionDetection"].IsDummy) f["m_CollisionDetection"].AsInt = Math.Clamp(opts.CollisionDetection, 0, 1);
                if (!f["m_Constraints"].IsDummy) f["m_Constraints"].AsInt = opts.FreezeRotationZ ? 4 : 0;
                break;
        }
    }

    private static void SetUnity2022ContactBitFields(AssetTypeValueField f)
    {
        foreach (string name in new[] { "m_ForceSendLayers", "m_ForceReceiveLayers", "m_ContactCaptureLayers", "m_CallbackLayers" })
        {
            var bf = f[name];
            if (!bf.IsDummy && !bf["m_Bits"].IsDummy)
                bf["m_Bits"].AsUInt = uint.MaxValue;
        }
    }

    private static bool HasDynamicRigidbody(AssetsFileService service, OpenAssetsDocument goDoc, long goPathId)
    {
        var comps = GetAttachedComponents(service, goDoc, goPathId, onlyCollidersAndPhysics: true);
        return comps.Any(c => string.Equals(c.TypeName, "Rigidbody", StringComparison.OrdinalIgnoreCase)) &&
               !IsRigidbodyKinematic(service, goDoc, goPathId);
    }

    private static bool IsRigidbodyKinematic(AssetsFileService service, OpenAssetsDocument goDoc, long goPathId)
    {
        var goField = service.GetAssetBaseField(goDoc, goPathId);
        if (goField == null) return false;
        if (TryFindComponentOnGo(service, goDoc, goField, service.GetAllLoadedDocuments(), "Rigidbody", out _, out _, out var rb) && rb != null)
            return ReadBoolLike(rb["m_IsKinematic"], false);
        return false;
    }

    private static bool TryFindComponentOnGo(
        AssetsFileService service,
        OpenAssetsDocument goDoc,
        AssetTypeValueField goField,
        IReadOnlyList<OpenAssetsDocument> openDocs,
        string typeName,
        out OpenAssetsDocument? compDoc,
        out long compPathId,
        out AssetTypeValueField? compField)
    {
        compDoc = null;
        compPathId = 0;
        compField = null;

        var compArr = goField["m_Component"].IsDummy ? AssetTypeValueField.DUMMY_FIELD : goField["m_Component"]["Array"];
        if (compArr.IsDummy || compArr.Children == null)
            return false;

        foreach (var item in compArr.Children)
        {
            var ptr = item["component"];
            if (ptr.IsDummy) ptr = item["second"];
            if (ptr.IsDummy) continue;
            int fId = ptr["m_FileID"].IsDummy ? 0 : ptr["m_FileID"].AsInt;
            long cId = ptr["m_PathID"].IsDummy ? 0 : ptr["m_PathID"].AsLong;
            if (cId == 0) continue;

            var cDoc = ResolveExternalOrSelf(service, goDoc, fId, openDocs);
            if (cDoc == null) continue;
            var entry = cDoc.Entries.FirstOrDefault(e => e.PathId == cId && !e.IsRemoved);
            if (entry != null && string.Equals(entry.TypeName, typeName, StringComparison.OrdinalIgnoreCase))
            {
                compDoc = cDoc;
                compPathId = cId;
                compField = service.GetAssetBaseField(cDoc, cId);
                return compField != null;
            }
        }
        return false;
    }

    private static OpenAssetsDocument? ResolveExternalOrSelf(
        AssetsFileService service,
        OpenAssetsDocument sourceDoc,
        int fileId,
        IReadOnlyList<OpenAssetsDocument> openDocs)
    {
        if (fileId == 0)
            return sourceDoc;

        var externals = sourceDoc.Instance.file.Metadata.Externals;
        if (fileId - 1 < 0 || fileId - 1 >= externals.Count)
            return null;

        string extName = Path.GetFileName(externals[fileId - 1].PathName ?? string.Empty);
        if (!string.IsNullOrEmpty(extName))
        {
            foreach (var d in openDocs)
            {
                string dn = Path.GetFileName(string.IsNullOrEmpty(d.BundleEntryName) ? d.FilePath : d.BundleEntryName);
                if (string.Equals(dn, extName, StringComparison.OrdinalIgnoreCase))
                    return d;
            }
        }

        return service.TryResolveExternalDocument(sourceDoc, fileId, out var resolved) ? resolved : null;
    }

    private static void AddComponentPtr(AssetTypeValueField compArr, int classId, int fileId, long pathId)
    {
        var item = ValueBuilder.DefaultValueFieldFromArrayTemplate(compArr);
        if (item == null) return;
        if (!item["component"].IsDummy)
            WritePPtr(item["component"], fileId, pathId);
        else
        {
            if (!item["first"].IsDummy) WriteIntLike(item["first"], classId);
            if (!item["second"].IsDummy) WritePPtr(item["second"], fileId, pathId);
        }
        compArr.Children.Add(item);
        if (compArr.Value != null)
            compArr.Value.AsArray = new AssetTypeArrayInfo { size = compArr.Children.Count };
    }

    private static string Fmt(float v) => (MathF.Abs(v) < 0.0005f ? 0f : v).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    private static bool IsFinite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    private static bool ReadBoolLike(AssetTypeValueField f, bool fallback)
    {
        if (f.IsDummy || f.Value == null) return fallback;
        return f.Value.ValueType switch
        {
            AssetValueType.Bool => f.AsBool,
            AssetValueType.UInt8 => f.AsByte != 0,
            _ => f.AsInt != 0
        };
    }

    private static Vector2 ReadVec2(AssetTypeValueField f, Vector2 fallback)
    {
        if (f.IsDummy) return fallback;
        return new Vector2(f["x"].IsDummy ? fallback.X : f["x"].AsFloat, f["y"].IsDummy ? fallback.Y : f["y"].AsFloat);
    }

    private static Vector3 ReadVec3(AssetTypeValueField f, Vector3 fallback)
    {
        if (f.IsDummy) return fallback;
        return new Vector3(
            f["x"].IsDummy ? fallback.X : f["x"].AsFloat,
            f["y"].IsDummy ? fallback.Y : f["y"].AsFloat,
            f["z"].IsDummy ? fallback.Z : f["z"].AsFloat);
    }

    private static void WriteVec2(AssetTypeValueField f, Vector2 v)
    {
        if (f.IsDummy) return;
        if (!f["x"].IsDummy) f["x"].AsFloat = v.X;
        if (!f["y"].IsDummy) f["y"].AsFloat = v.Y;
    }

    private static void WriteVec3(AssetTypeValueField f, Vector3 v)
    {
        if (f.IsDummy) return;
        if (!f["x"].IsDummy) f["x"].AsFloat = v.X;
        if (!f["y"].IsDummy) f["y"].AsFloat = v.Y;
        if (!f["z"].IsDummy) f["z"].AsFloat = v.Z;
    }

    private static void WriteVec4(AssetTypeValueField f, float x, float y, float z, float w)
    {
        if (f.IsDummy) return;
        if (!f["x"].IsDummy) f["x"].AsFloat = x;
        if (!f["y"].IsDummy) f["y"].AsFloat = y;
        if (!f["z"].IsDummy) f["z"].AsFloat = z;
        if (!f["w"].IsDummy) f["w"].AsFloat = w;
    }

    private static void WritePPtr(AssetTypeValueField f, int fileId, long pathId)
    {
        if (f.IsDummy) return;
        if (!f["m_FileID"].IsDummy) f["m_FileID"].AsInt = fileId;
        if (!f["m_PathID"].IsDummy) f["m_PathID"].AsLong = pathId;
    }

    private static void WriteBoolLike(AssetTypeValueField f, bool val)
    {
        if (f.IsDummy || f.Value == null) return;
        switch (f.Value.ValueType)
        {
            case AssetValueType.Bool: f.AsBool = val; break;
            case AssetValueType.UInt8: f.AsByte = val ? (byte)1 : (byte)0; break;
            case AssetValueType.Int8: f.AsSByte = val ? (sbyte)1 : (sbyte)0; break;
            default: f.AsInt = val ? 1 : 0; break;
        }
    }

    private static void WriteIntLike(AssetTypeValueField f, long val)
    {
        if (f.IsDummy || f.Value == null) return;
        switch (f.Value.ValueType)
        {
            case AssetValueType.Bool: f.AsBool = val != 0; break;
            case AssetValueType.UInt8: f.AsByte = (byte)val; break;
            case AssetValueType.Int8: f.AsSByte = (sbyte)val; break;
            case AssetValueType.Int16: f.AsShort = (short)val; break;
            case AssetValueType.UInt16: f.AsUShort = (ushort)val; break;
            case AssetValueType.Int32: f.AsInt = (int)val; break;
            case AssetValueType.UInt32: f.AsUInt = (uint)val; break;
            default: f.AsLong = val; break;
        }
    }
}
