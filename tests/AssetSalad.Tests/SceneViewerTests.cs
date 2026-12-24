using System.Diagnostics;
using System.Numerics;
using AssetSalad.Core.Models;
using AssetSalad.Core.Services;

namespace AssetSalad.Tests;

public sealed class SceneViewerTests
{
    private static string? FindTpkPath()
    {
        string candidate = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "AssetSalad.App", "Resources", "classdata.tpk"));
        if (File.Exists(candidate))
            return candidate;
        string binCandidate = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "AssetSalad.App", "bin", "Debug", "net10.0-windows", "classdata.tpk"));
        return File.Exists(binCandidate) ? binCandidate : null;
    }

    private static OpenAssetsDocument MakeDummyDoc(string path = "scene.assets")
        => new()
        {
            FilePath = path,
            ContainerKind = UnityContainerKind.AssetsFile,
            Instance = null!
        };

    [Fact]
    public void GetActiveSubMeshIndices_SlicesStaticBatchedAndLegacySubsets()
    {
        var doc = MakeDummyDoc();

        var fullObj = new SceneRenderObject { SourceDoc = doc, GameObjectPathId = 1, TransformPathId = 1 };
        Assert.Equal(new[] { 0, 1, 2, 3 }, SceneViewerService.GetActiveSubMeshIndices(fullObj, 4));

        var batchedObj = new SceneRenderObject
        {
            SourceDoc = doc,
            GameObjectPathId = 2,
            TransformPathId = 2,
            IsStaticBatched = true,
            FirstSubMesh = 2,
            SubMeshCount = 2
        };
        Assert.Equal(new[] { 2, 3 }, SceneViewerService.GetActiveSubMeshIndices(batchedObj, 5));

        var legacyObj = new SceneRenderObject
        {
            SourceDoc = doc,
            GameObjectPathId = 3,
            TransformPathId = 3,
            IsStaticBatched = true,
            SubsetIndices = new[] { 3, 1, 99, -1 }
        };
        Assert.Equal(new[] { 3, 1 }, SceneViewerService.GetActiveSubMeshIndices(legacyObj, 5));
    }

    [Fact]
    public void TryPickObject_HitsClosestVisibleSubMeshAndIgnoresHidden()
    {
        var doc = MakeDummyDoc();
        var scene = new SaladSceneData();

        // One shared combined mesh containing two quads: submesh 0 at z=0, submesh 1 at z=5
        const string meshKey = "combined#1";
        scene.Meshes[meshKey] = new MeshPreviewData
        {
            Name = "Combined",
            Vertices = new[]
            {
                new Vector3(-1, -1, 0), new Vector3(1, -1, 0), new Vector3(1, 1, 0), new Vector3(-1, 1, 0),
                new Vector3(-1, -1, 5), new Vector3(1, -1, 5), new Vector3(1, 1, 5), new Vector3(-1, 1, 5),
                new Vector3(-1, -1, 10), new Vector3(1, -1, 10), new Vector3(1, 1, 10), new Vector3(-1, 1, 10),
            },
            TriangleIndices = new[]
            {
                0, 1, 2, 0, 2, 3,       // submesh 0 (z=0)
                4, 5, 6, 4, 6, 7,       // submesh 1 (z=5)
                8, 9, 10, 8, 10, 11     // submesh 2 (z=10)
            },
            SubMeshTriangleStarts = new[] { 0, 6, 12 },
            SubMeshCount = 3
        };

        var back = new SceneRenderObject
        {
            SourceDoc = doc, GameObjectPathId = 1, TransformPathId = 1, Name = "Back",
            MeshKey = meshKey, IsStaticBatched = true, FirstSubMesh = 0, SubMeshCount = 1,
            WorldMatrix = Matrix4x4.Identity, BoundsMin = new(-1, -1, 0), BoundsMax = new(1, 1, 0),
            IsVisible = true
        };
        var mid = new SceneRenderObject
        {
            SourceDoc = doc, GameObjectPathId = 2, TransformPathId = 2, Name = "Mid",
            MeshKey = meshKey, IsStaticBatched = true, FirstSubMesh = 1, SubMeshCount = 1,
            WorldMatrix = Matrix4x4.Identity, BoundsMin = new(-1, -1, 5), BoundsMax = new(1, 1, 5),
            IsVisible = true
        };
        var hiddenFront = new SceneRenderObject
        {
            SourceDoc = doc, GameObjectPathId = 3, TransformPathId = 3, Name = "HiddenFront",
            MeshKey = meshKey, IsStaticBatched = true, FirstSubMesh = 2, SubMeshCount = 1,
            WorldMatrix = Matrix4x4.Identity, BoundsMin = new(-1, -1, 10), BoundsMax = new(1, 1, 10),
            IsVisible = false
        };

        scene.Objects.AddRange(new[] { back, mid, hiddenFront });

        // Ray from z=20 toward -Z must ignore hiddenFront (z=10) and hit mid (z=5), not back (z=0).
        var hit = SceneViewerService.TryPickObject(scene, new Vector3(0, 0, 20), new Vector3(0, 0, -1));
        Assert.Same(mid, hit);

        // Hide mid -> must now hit back (z=0).
        mid.IsVisible = false;
        hit = SceneViewerService.TryPickObject(scene, new Vector3(0, 0, 20), new Vector3(0, 0, -1));
        Assert.Same(back, hit);

        // Miss off to the side -> null.
        hit = SceneViewerService.TryPickObject(scene, new Vector3(10, 10, 20), new Vector3(0, 0, -1));
        Assert.Null(hit);
    }

    [Fact]
    public void RgbaTopDownToBgraBottomUp_FlipsRowsAndSwapsChannels()
    {
        // 2x2 RGBA top-down:
        // top row:    (R=255,G=0,B=0,A=255), (R=0,G=255,B=0,A=128)
        // bottom row: (R=0,G=0,B=255,A=255), (R=10,G=20,B=30,A=40)
        byte[] rgba =
        {
            255, 0, 0, 255,   0, 255, 0, 128,
            0, 0, 255, 255,   10, 20, 30, 40
        };

        byte[] bgra = AssetsFileService.RgbaTopDownToBgraBottomUp(rgba, 2, 2);

        // row 0 (bottom): (B=255,G=0,R=0,A=255), (B=30,G=20,R=10,A=40)
        Assert.Equal(new byte[] { 255, 0, 0, 255, 30, 20, 10, 40 }, bgra[..8]);
        // row 1 (top): (B=0,G=0,R=255,A=255), (B=0,G=255,R=0,A=128)
        Assert.Equal(new byte[] { 0, 0, 255, 255, 0, 255, 0, 128 }, bgra[8..16]);
    }

    [Theory]
    [InlineData(@"D:\Steam\steamapps\content\app_962400\depot_962401\Granny_Data", "level3")]
    [InlineData(@"D:\Steam\steamapps\common\Granny\Granny_Data", "level3")]
    public void BuildScene_GrannyLevel3_AccurateStaticBatchingAndPerformance(string dataDir, string sceneName)
    {
        string scenePath = Path.Combine(dataDir, sceneName);
        string? tpkPath = FindTpkPath();
        if (!File.Exists(scenePath) || tpkPath == null)
            return;

        using var service = new AssetsFileService();
        service.LoadClassPackage(tpkPath);

        var wanted = new[] { sceneName, "sharedassets0.assets", "sharedassets1.assets", "sharedassets2.assets", "sharedassets3.assets", "resources.assets" };
        var docs = new List<OpenAssetsDocument>();
        OpenAssetsDocument? targetDoc = null;
        foreach (string w in wanted)
        {
            string p = Path.Combine(dataDir, w);
            if (!File.Exists(p)) continue;
            foreach (var d in service.OpenAnyFile(p))
            {
                docs.Add(d);
                if (string.Equals(d.FileName, sceneName, StringComparison.OrdinalIgnoreCase))
                    targetDoc = d;
            }
        }

        Assert.NotNull(targetDoc);

        var sw = Stopwatch.StartNew();
        var scene = SceneViewerService.BuildScene(service, docs, targetSceneDoc: targetDoc, maxTextureDimension: 1024);
        sw.Stop();

        Assert.True(scene.StaticBatchedCount > 50, $"Expected >50 static-batched objects, got {scene.StaticBatchedCount}");
        Assert.True(scene.FocusRadius < 200f, $"Static batching likely blew up FocusRadius: {scene.FocusRadius}");
        Assert.True(scene.TotalTriangles > 10_000 && scene.TotalTriangles < 500_000,
            $"Unexpected triangle count (likely duplicated combined mesh): {scene.TotalTriangles}");
        Assert.True(scene.InactiveOrDisabledCount > 200,
            $"Expected inactive/disabled renderers to be filtered, got {scene.InactiveOrDisabledCount}");
        Assert.True(scene.DecodedTextureCount > 50, $"Expected >50 decoded textures, got {scene.DecodedTextureCount}");
        Assert.Equal(0, scene.FailedTextureCount);
        Assert.True(sw.ElapsedMilliseconds < 10_000, $"BuildScene took too long: {sw.ElapsedMilliseconds} ms");
    }

    [Theory]
    [InlineData(0f, 0f, 0f)]
    [InlineData(0f, 90f, 0f)]
    [InlineData(35f, -45f, 20f)]
    [InlineData(-75f, 135f, -30f)]
    public void EulerDegreesAndQuaternion_RoundTripsAccurately(float ex, float ey, float ez)
    {
        var euler = new Vector3(ex, ey, ez);
        var q = SceneViewerService.EulerDegreesToQuaternion(euler);
        var back = SceneViewerService.QuaternionToEulerDegrees(q);
        var q2 = SceneViewerService.EulerDegreesToQuaternion(back);

        // Compare resulting 3D rotation matrices (handles equivalent Euler/quaternion double-cover).
        var m1 = Matrix4x4.CreateFromQuaternion(q);
        var m2 = Matrix4x4.CreateFromQuaternion(q2);
        Vector3 v = Vector3.Transform(new Vector3(1f, 2f, 3f), m1);
        Vector3 v2 = Vector3.Transform(new Vector3(1f, 2f, 3f), m2);
        Assert.True(Vector3.Distance(v, v2) < 0.01f, $"Mismatch for ({ex},{ey},{ez}): back={back}, v={v}, v2={v2}");
    }

    [Fact]
    public void ApplyLocalTransformUpdate_PropagatesToChildrenAndRoundTripsWorldMath()
    {
        var doc = MakeDummyDoc();
        var scene = new SaladSceneData();
        const string meshKey = "box#1";
        scene.Meshes[meshKey] = new MeshPreviewData
        {
            Name = "Box",
            Vertices = new[]
            {
                new Vector3(-1, -1, 0), new Vector3(1, -1, 0), new Vector3(1, 1, 0), new Vector3(-1, 1, 0)
            },
            TriangleIndices = new[] { 0, 1, 2, 0, 2, 3 },
            SubMeshTriangleStarts = new[] { 0 },
            SubMeshCount = 1
        };

        var parent = new SceneRenderObject
        {
            SourceDoc = doc, GameObjectPathId = 1, TransformPathId = 10, Name = "Parent",
            LocalPosition = Vector3.Zero, LocalRotation = Quaternion.Identity, LocalScale = Vector3.One,
            ParentWorldUnity = Matrix4x4.Identity, WorldUnity = Matrix4x4.Identity
        };
        var child = new SceneRenderObject
        {
            SourceDoc = doc, GameObjectPathId = 2, TransformPathId = 20, Name = "Child",
            ParentTransformDocKey = SceneViewerService.GetDocKey(doc), ParentTransformPathId = 10,
            MeshKey = meshKey,
            LocalPosition = new Vector3(2f, 0f, 0f), LocalRotation = Quaternion.Identity, LocalScale = Vector3.One,
            ParentWorldUnity = Matrix4x4.Identity, WorldUnity = Matrix4x4.CreateTranslation(2f, 0f, 0f)
        };
        parent.Children.Add(child);
        scene.Objects.AddRange(new[] { parent, child });

        using var service = new AssetsFileService();
        var rotY90 = SceneViewerService.EulerDegreesToQuaternion(new Vector3(0f, 90f, 0f));
        bool ok = SceneViewerService.ApplyLocalTransformUpdate(
            service, scene, parent,
            new Vector3(10f, 5f, 0f), rotY90, new Vector3(2f, 2f, 2f),
            commitToDocument: false, out string? err);
        Assert.True(ok, err);

        // Child at local Unity (2,0,0) under parent pos (10,5,0), scale 2, rotY +90deg ->
        // local scaled = (4,0,0), rotated +90deg Y in LH = (0,0,-4), translated = (10,5,-4) Unity => (-10,5,-4) GL.
        Assert.True(Vector3.Distance(child.TransformPosition, new Vector3(-10f, 5f, -4f)) < 0.05f,
            $"Unexpected child GL pos: {child.TransformPosition}");
        Assert.True(child.BoundsMax.Y > 6.5f && child.BoundsMin.Y < 3.5f,
            $"Expected scaled child bounds around Y=5, got [{child.BoundsMin.Y}, {child.BoundsMax.Y}]");

        // Verify WorldGlPositionToLocalUnity round-trip under rotated/scaled parent!
        var desiredWorldGl = child.TransformPosition + new Vector3(0f, 4f, 0f);
        var localFromWorld = SceneViewerService.WorldGlPositionToLocalUnity(child, desiredWorldGl);
        Assert.True(Vector3.Distance(localFromWorld, new Vector3(2f, 2f, 0f)) < 0.02f,
            $"Expected local (2,2,0), got {localFromWorld}");

        // Verify ApplyGlWorldRotationDelta rotates child smoothly under rotated parent.
        var newLocalRot = SceneViewerService.ApplyGlWorldRotationDelta(child, child.LocalRotation, Vector3.UnitY, MathF.PI / 2f);
        Assert.True(MathF.Abs(Quaternion.Dot(newLocalRot, child.LocalRotation)) < 0.9f);
    }

    [Fact]
    public void ApplyLocalTransformUpdate_CommitsToRealAssetsFileAndPersists()
    {
        string grannyDir = @"D:\Steam\steamapps\content\app_962400\depot_962401\Granny_Data";
        string srcLevel = Path.Combine(grannyDir, "level3");
        string? tpkPath = FindTpkPath();
        if (!File.Exists(srcLevel) || tpkPath == null)
            return;

        string tempDir = Path.Combine(Path.GetTempPath(), "AssetSaladTrTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string tempLevel = Path.Combine(tempDir, "level3");
            File.Copy(srcLevel, tempLevel);

            long trPathId;
            var newPos = new Vector3(12.5f, 3.25f, -7.5f);
            var newRot = SceneViewerService.EulerDegreesToQuaternion(new Vector3(0f, 45f, 0f));
            var newScale = new Vector3(1.5f, 2.0f, 1.25f);

            using (var service = new AssetsFileService())
            {
                service.LoadClassPackage(tpkPath);
                var doc = service.OpenAssetsFile(tempLevel);
                var scene = SceneViewerService.BuildScene(service, new[] { doc }, targetSceneDoc: doc);
                var target = scene.Objects.First(o => o.Name.Equals("Granny", StringComparison.OrdinalIgnoreCase));
                trPathId = target.TransformPathId;

                Assert.True(SceneViewerService.ApplyLocalTransformUpdate(
                    service, scene, target, newPos, newRot, newScale, commitToDocument: true, out string? err), err);
                Assert.True(doc.IsDirty);
                service.SaveDocument(doc, createBackupOverride: false);
            }

            using (var verify = new AssetsFileService())
            {
                verify.LoadClassPackage(tpkPath);
                var doc2 = verify.OpenAssetsFile(tempLevel);
                Assert.True(AssetObjectService.TryReadTransform(verify, doc2, trPathId, out var info) && info != null);
                Assert.Equal(newPos.X, info!.PosX, 3);
                Assert.Equal(newPos.Y, info.PosY, 3);
                Assert.Equal(newPos.Z, info.PosZ, 3);
                Assert.Equal(newScale.X, info.ScaleX, 3);
                Assert.Equal(newScale.Y, info.ScaleY, 3);
                Assert.Equal(newScale.Z, info.ScaleZ, 3);
                Assert.Equal(newRot.W, info.RotW, 3);
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void BuildUnitCubeGeometry_HasValidNormalsUvsAndWinding()
    {
        MeshImportService.BuildUnitCubeGeometry(out var pos, out var nrm, out var uvs, out var idx);

        Assert.Equal(24, pos.Count);
        Assert.Equal(24, nrm.Count);
        Assert.Equal(24, uvs.Count);
        Assert.Equal(36, idx.Count);

        foreach (var p in pos)
        {
            Assert.True(MathF.Abs(p.X) <= 0.501f && MathF.Abs(p.Y) <= 0.501f && MathF.Abs(p.Z) <= 0.501f);
        }
        foreach (var uv in uvs)
        {
            Assert.True(uv.X >= 0f && uv.X <= 1f && uv.Y >= 0f && uv.Y <= 1f);
        }

        // Verify each triangle's Unity LH outer normal matches vertex normals.
        for (int t = 0; t + 2 < idx.Count; t += 3)
        {
            var v0 = pos[idx[t]];
            var v1 = pos[idx[t + 1]];
            var v2 = pos[idx[t + 2]];
            var cross = Vector3.Cross(v1 - v0, v2 - v0);
            Assert.True(cross.LengthSquared() > 1e-6f);
            var triNormal = Vector3.Normalize(cross);
            var vertNormal = nrm[idx[t]];
            Assert.True(Vector3.Dot(triNormal, vertNormal) > 0.99f,
                $"Triangle {t / 3} normal {triNormal} disagrees with vertex normal {vertNormal}");
        }
    }

    [Fact]
    public void CreateSceneObject_WithBuiltInCubeAndExternalMaterial_PersistsAndReloads()
    {
        string grannyDir = @"D:\Steam\steamapps\content\app_962400\depot_962401\Granny_Data";
        string srcLevel = Path.Combine(grannyDir, "level3");
        string srcShared3 = Path.Combine(grannyDir, "sharedassets3.assets");
        string? tpkPath = FindTpkPath();
        if (!File.Exists(srcLevel) || !File.Exists(srcShared3) || tpkPath == null)
            return;

        string tempDir = Path.Combine(Path.GetTempPath(), "AssetSaladCreateObj_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string tempLevel = Path.Combine(tempDir, "level3");
            string tempShared3 = Path.Combine(tempDir, "sharedassets3.assets");
            File.Copy(srcLevel, tempLevel);
            File.Copy(srcShared3, tempShared3);
            string srcResS = Path.Combine(grannyDir, "sharedassets3.assets.resS");
            if (File.Exists(srcResS))
                File.Copy(srcResS, Path.Combine(tempDir, "sharedassets3.assets.resS"));

            var spawnGlPos = new Vector3(4.25f, 2.5f, -3.75f);
            long createdGoId;
            string expectedMatName;

            using (var service = new AssetsFileService())
            {
                service.LoadClassPackage(tpkPath);
                var levelDoc = service.OpenAssetsFile(tempLevel);
                var sharedDoc = service.OpenAssetsFile(tempShared3);
                var docs = new[] { levelDoc, sharedDoc };
                var scene = SceneViewerService.BuildScene(service, docs, targetSceneDoc: levelDoc);

                var meshes = SceneViewerService.CollectAvailableMeshes(service, docs, scene);
                Assert.True(meshes.Count > 0);
                Assert.True(meshes[0].IsBuiltInCube);
                Assert.Equal("Cube", meshes[0].MeshName);

                var materials = SceneViewerService.CollectAvailableMaterials(service, docs, scene);
                var matChoice = materials.First(m => ReferenceEquals(m.Doc, sharedDoc) && !string.IsNullOrEmpty(m.TextureSummary));
                expectedMatName = matChoice.MaterialName;

                // Verify validation rejects missing material
                Assert.False(SceneViewerService.TryCreateSceneObject(
                    service, scene, levelDoc, "BadCube", meshes[0], null, spawnGlPos, out _, out string? valErr));
                Assert.False(string.IsNullOrEmpty(valErr));

                Assert.True(SceneViewerService.TryCreateSceneObject(
                    service, scene, levelDoc, "SaladTestCube", meshes[0], matChoice, spawnGlPos,
                    out var created, out string? err), err);
                Assert.NotNull(created);
                Assert.Equal(12, created!.ActiveTriangleCount);
                Assert.Single(created.SubMeshMaterialKeys);
                Assert.True(levelDoc.IsDirty);
                createdGoId = created.GameObjectPathId;

                // Raycast right at the new cube must pick it!
                var picked = SceneViewerService.TryPickObject(scene, spawnGlPos + new Vector3(0f, 0f, 5f), new Vector3(0f, 0f, -1f));
                Assert.Same(created, picked);

                service.SaveDocument(levelDoc, createBackupOverride: false);
            }

            // Reload from disk in a fresh service and verify full round-trip.
            using (var verify = new AssetsFileService())
            {
                verify.LoadClassPackage(tpkPath);
                var levelDoc2 = verify.OpenAssetsFile(tempLevel);
                var sharedDoc2 = verify.OpenAssetsFile(tempShared3);
                var scene2 = SceneViewerService.BuildScene(verify, new[] { levelDoc2, sharedDoc2 }, targetSceneDoc: levelDoc2);

                var reloaded = scene2.Objects.FirstOrDefault(o => o.GameObjectPathId == createdGoId);
                Assert.NotNull(reloaded);
                Assert.Equal("SaladTestCube", reloaded!.Name);
                Assert.Equal("Cube", reloaded.MeshName);
                Assert.Equal(12, reloaded.ActiveTriangleCount);
                Assert.True(Vector3.Distance(reloaded.TransformPosition, spawnGlPos) < 0.02f,
                    $"Unexpected reloaded GL pos: {reloaded.TransformPosition} vs {spawnGlPos}");
                Assert.Single(reloaded.SubMeshMaterialKeys);
                Assert.NotNull(reloaded.SubMeshMaterialKeys[0]);
                Assert.True(scene2.Materials.TryGetValue(reloaded.SubMeshMaterialKeys[0]!, out var reloadedMat));
                Assert.Equal(expectedMatName, reloadedMat!.Name);
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void LiveObjectEditing_ChangeMeshMaterialTextureDuplicateAndDelete_Persists()
    {
        string grannyDir = @"D:\Steam\steamapps\content\app_962400\depot_962401\Granny_Data";
        string srcLevel = Path.Combine(grannyDir, "level3");
        string srcShared3 = Path.Combine(grannyDir, "sharedassets3.assets");
        string? tpkPath = FindTpkPath();
        if (!File.Exists(srcLevel) || !File.Exists(srcShared3) || tpkPath == null)
            return;

        string tempDir = Path.Combine(Path.GetTempPath(), "AssetSaladEditObj_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string tempLevel = Path.Combine(tempDir, "level3");
            string tempShared3 = Path.Combine(tempDir, "sharedassets3.assets");
            File.Copy(srcLevel, tempLevel);
            File.Copy(srcShared3, tempShared3);
            string srcResS = Path.Combine(grannyDir, "sharedassets3.assets.resS");
            if (File.Exists(srcResS))
                File.Copy(srcResS, Path.Combine(tempDir, "sharedassets3.assets.resS"));

            // Generate a tiny solid bright-green 8x8 PNG for live texture replacement.
            string testPngPath = Path.Combine(tempDir, "test_green.png");
            byte[] rgba = new byte[8 * 8 * 4];
            for (int i = 0; i < rgba.Length; i += 4)
            {
                rgba[i + 0] = 20;  // R
                rgba[i + 1] = 230; // G
                rgba[i + 2] = 60;  // B
                rgba[i + 3] = 255; // A
            }
            using (var fs = File.Create(testPngPath))
            {
                var writer = new StbImageWriteSharp.ImageWriter();
                writer.WritePng(rgba, 8, 8, StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha, fs);
            }

            long editedGoId;
            using (var service = new AssetsFileService())
            {
                service.LoadClassPackage(tpkPath);
                var levelDoc = service.OpenAssetsFile(tempLevel);
                var sharedDoc = service.OpenAssetsFile(tempShared3);
                var docs = new[] { levelDoc, sharedDoc };
                var scene = SceneViewerService.BuildScene(service, docs, targetSceneDoc: levelDoc);

                // Pick a real static-batched object to verify batch slicing clears when swapping mesh!
                var target = scene.Objects.First(o => o.HasMesh && o.IsVisible && o.IsStaticBatched && o.SubMeshMaterialKeys.Count > 0);
                editedGoId = target.GameObjectPathId;

                var meshes = SceneViewerService.CollectAvailableMeshes(service, docs, scene);
                Assert.True(SceneViewerService.TryAssignMeshToObject(service, scene, target, meshes[0], out string? newMeshKey, out string? mErr), mErr);
                Assert.NotNull(newMeshKey);
                Assert.False(target.IsStaticBatched);
                Assert.Equal(12, target.ActiveTriangleCount);

                // Swap material to a textured material in sharedassets3
                var materials = SceneViewerService.CollectAvailableMaterials(service, docs, scene);
                var matChoice = materials.First(m => ReferenceEquals(m.Doc, sharedDoc) && !string.IsNullOrEmpty(m.TextureSummary));
                Assert.True(SceneViewerService.TryAssignMaterialToObject(service, scene, target, 0, matChoice.Doc, matChoice.PathId, out _, out string? matErr), matErr);

                // Replace texture live from test PNG and verify decoded BGRA pixel
                Assert.True(SceneViewerService.TryReplaceObjectTextureFromImage(
                    service, scene, target, 0, testPngPath,
                    out string? updatedTexKey, out var modifiedDocs, out string? texErr), texErr);
                Assert.NotNull(updatedTexKey);
                Assert.True(scene.Textures.TryGetValue(updatedTexKey!, out var td));
                Assert.Equal(8, td!.Width);
                Assert.Equal(8, td.Height);
                // BGRA pixel order: B=60, G=230, R=20, A=255
                Assert.Equal(60, td.BgraBytes[0]);
                Assert.Equal(230, td.BgraBytes[1]);
                Assert.Equal(20, td.BgraBytes[2]);
                Assert.Equal(255, td.BgraBytes[3]);

                // Toggle active off/on
                Assert.True(SceneViewerService.TrySetObjectActive(service, scene, target, false, out string? actErr), actErr);
                Assert.False(target.IsActiveSelf);
                Assert.True(SceneViewerService.TrySetObjectActive(service, scene, target, true, out actErr), actErr);
                Assert.True(target.IsActiveSelf);

                // Duplicate and delete clone
                Assert.True(SceneViewerService.TryDuplicateSceneObject(service, scene, target, new Vector3(2f, 0f, 0f), out var clone, out string? dupErr), dupErr);
                Assert.NotNull(clone);
                Assert.Contains(clone, scene.Objects);
                Assert.True(SceneViewerService.TryRemoveSceneObject(service, scene, clone!, out string? delErr), delErr);
                Assert.DoesNotContain(clone, scene.Objects);

                service.SaveDocument(levelDoc, createBackupOverride: false);
                foreach (var md in modifiedDocs)
                    service.SaveDocument(md, createBackupOverride: false);
            }

            using (var verify = new AssetsFileService())
            {
                verify.LoadClassPackage(tpkPath);
                var levelDoc2 = verify.OpenAssetsFile(tempLevel);
                var sharedDoc2 = verify.OpenAssetsFile(tempShared3);
                var scene2 = SceneViewerService.BuildScene(verify, new[] { levelDoc2, sharedDoc2 }, targetSceneDoc: levelDoc2);
                var reloaded = scene2.Objects.First(o => o.GameObjectPathId == editedGoId);
                Assert.False(reloaded.IsStaticBatched);
                Assert.Equal("Cube", reloaded.MeshName);
                Assert.Equal(12, reloaded.ActiveTriangleCount);
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void ComponentEditService_AddAndRemoveCollidersAndRigidbody_PersistsAcrossSave()
    {
        string grannyDir = @"D:\Steam\steamapps\content\app_962400\depot_962401\Granny_Data";
        string srcLevel = Path.Combine(grannyDir, "level3");
        string srcShared3 = Path.Combine(grannyDir, "sharedassets3.assets");
        string? tpkPath = FindTpkPath();
        if (!File.Exists(srcLevel) || !File.Exists(srcShared3) || tpkPath == null)
            return;

        string tempDir = Path.Combine(Path.GetTempPath(), "AssetSaladCompTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string tempLevel = Path.Combine(tempDir, "level3");
            string tempShared3 = Path.Combine(tempDir, "sharedassets3.assets");
            File.Copy(srcLevel, tempLevel);
            File.Copy(srcShared3, tempShared3);
            string srcResS = Path.Combine(grannyDir, "sharedassets3.assets.resS");
            if (File.Exists(srcResS))
                File.Copy(srcResS, Path.Combine(tempDir, "sharedassets3.assets.resS"));

            long cubeGoId;
            long staticGoId;
            using (var service = new AssetsFileService())
            {
                service.LoadClassPackage(tpkPath);
                var levelDoc = service.OpenAssetsFile(tempLevel);
                var sharedDoc = service.OpenAssetsFile(tempShared3);
                var docs = new[] { levelDoc, sharedDoc };
                var scene = SceneViewerService.BuildScene(service, docs, targetSceneDoc: levelDoc);

                Assert.Empty(service.GetDirtyDocuments());

                var meshes = SceneViewerService.CollectAvailableMeshes(service, docs, scene);
                var materials = SceneViewerService.CollectAvailableMaterials(service, docs, scene);
                var matChoice = materials.First(m => ReferenceEquals(m.Doc, sharedDoc));

                // Create a Cube with default BoxCollider + Rigidbody
                Assert.True(SceneViewerService.TryCreateSceneObject(
                    service, scene, levelDoc, "PhysicsCube", meshes[0], matChoice, new Vector3(1f, 3f, 2f),
                    out var cubeObj, out string? err,
                    initialCollider: EssentialComponentKind.BoxCollider,
                    meshColliderConvex: false,
                    addRigidbody: true), err);
                Assert.NotNull(cubeObj);
                cubeGoId = cubeObj!.GameObjectPathId;

                Assert.Single(service.GetDirtyDocuments());
                Assert.True(cubeObj.HasCollider);
                Assert.True(cubeObj.HasRigidbody);
                var box = cubeObj.AttachedComponents.First(c => c.TypeName == "BoxCollider");
                Assert.NotNull(box.Wireframe);
                Assert.True(MathF.Abs(box.Wireframe!.UnitySize.X - 1f) < 0.05f);
                Assert.True(MathF.Abs(box.Wireframe.UnitySize.Y - 1f) < 0.05f);
                Assert.True(MathF.Abs(box.Wireframe.UnitySize.Z - 1f) < 0.05f);

                // Duplicate Rigidbody must be rejected cleanly
                Assert.False(ComponentEditService.TryAddComponent(
                    service, levelDoc, cubeGoId, EssentialComponentKind.Rigidbody, null,
                    out _, out string? dupErr, cubeObj, scene));
                Assert.False(string.IsNullOrEmpty(dupErr));

                // Cannot mix Rigidbody2D with 3D Rigidbody
                Assert.False(ComponentEditService.TryAddComponent(
                    service, levelDoc, cubeGoId, EssentialComponentKind.Rigidbody2D, null,
                    out _, out string? mixErr, cubeObj, scene));
                Assert.False(string.IsNullOrEmpty(mixErr));

                // Add SphereCollider to a static-batched object and verify auto-fit bounds are NOT house-sized
                var staticObj = scene.Objects.First(o => o.HasMesh && o.IsVisible && o.IsStaticBatched && !o.HasCollider);
                staticGoId = staticObj.GameObjectPathId;
                Assert.True(ComponentEditService.TryAddComponent(
                    service, levelDoc, staticGoId, EssentialComponentKind.BoxCollider, null,
                    out long staticBoxId, out string? sErr, staticObj, scene), sErr);
                var staticBox = staticObj.AttachedComponents.First(c => c.PathId == staticBoxId);
                Assert.NotNull(staticBox.Wireframe);
                Assert.True(staticBox.Wireframe!.UnitySize.Length() < 150f,
                    $"Static-batched auto-fit size looks like Combined Mesh: {staticBox.Wireframe.UnitySize}");

                // Add and remove CapsuleCollider on staticObj
                Assert.True(ComponentEditService.TryAddComponent(
                    service, levelDoc, staticGoId, EssentialComponentKind.CapsuleCollider, null,
                    out long capId, out string? capErr, staticObj, scene), capErr);
                Assert.Contains(staticObj.AttachedComponents, c => c.PathId == capId);
                Assert.True(ComponentEditService.TryRemoveComponent(
                    service, levelDoc, staticGoId, capId, out string? remErr, staticObj), remErr);
                Assert.DoesNotContain(staticObj.AttachedComponents, c => c.PathId == capId);

                // Verify save clears dirty state
                service.SaveDocument(levelDoc, createBackupOverride: false);
                Assert.Empty(service.GetDirtyDocuments());
            }

            // Reload fresh and verify persistence
            using (var verify = new AssetsFileService())
            {
                verify.LoadClassPackage(tpkPath);
                var levelDoc2 = verify.OpenAssetsFile(tempLevel);
                var sharedDoc2 = verify.OpenAssetsFile(tempShared3);
                var scene2 = SceneViewerService.BuildScene(verify, new[] { levelDoc2, sharedDoc2 }, targetSceneDoc: levelDoc2);

                var reloadedCube = scene2.Objects.First(o => o.GameObjectPathId == cubeGoId);
                Assert.True(reloadedCube.HasCollider);
                Assert.True(reloadedCube.HasRigidbody);
                Assert.Contains(reloadedCube.AttachedComponents, c => c.TypeName == "BoxCollider" && c.Wireframe != null);
                Assert.Contains(reloadedCube.AttachedComponents, c => c.TypeName == "Rigidbody");

                var reloadedStatic = scene2.Objects.First(o => o.GameObjectPathId == staticGoId);
                Assert.Contains(reloadedStatic.AttachedComponents, c => c.TypeName == "BoxCollider" && c.Wireframe != null);
                Assert.DoesNotContain(reloadedStatic.AttachedComponents, c => c.TypeName == "CapsuleCollider");
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void FindRootGameObjectIds_And_BuildPrefabScene_IsolatesSinglePrefab()
    {
        const string grannyDataDir = @"C:\Program Files (x86)\Steam\steamapps\common\Granny\Granny_Data";
        string shared3Path = Path.Combine(grannyDataDir, "sharedassets3.assets");
        string tpkPath = Path.Combine(AppContext.BaseDirectory, "classdata.tpk");
        if (!File.Exists(shared3Path) || !File.Exists(tpkPath))
            return;

        using var service = new AssetsFileService();
        service.LoadClassPackage(tpkPath);
        var sharedDoc = service.OpenAssetsFile(shared3Path);
        service.PreloadReferencedExternals(sharedDoc);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var rootIds = SceneViewerService.FindRootGameObjectIds(service, sharedDoc, out bool isPrefabContainer);
        sw.Stop();

        Assert.True(isPrefabContainer);
        Assert.NotEmpty(rootIds);
        Assert.True(sw.ElapsedMilliseconds < 1000, $"Root GameObject scan took too long: {sw.ElapsedMilliseconds} ms");

        // Pick a multi-part prefab (e.g. ShotgunP2 or BirdSeedBox or first root with children)
        var targetEntry = sharedDoc.Entries.FirstOrDefault(e =>
            rootIds.Contains(e.PathId) &&
            (string.Equals(e.Name, "ShotgunP2", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(e.Name, "BirdSeedBox", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(e.Name, "GrannyFreezeDoll", StringComparison.OrdinalIgnoreCase)));
        Assert.NotNull(targetEntry);

        var prefabScene = SceneViewerService.BuildPrefabScene(service, sharedDoc, targetEntry!.PathId);
        Assert.NotEmpty(prefabScene.Objects);
        Assert.True(prefabScene.Objects.Count < 30, $"Expected isolated prefab subtree, got {prefabScene.Objects.Count} objects");
        Assert.Contains(prefabScene.Objects, o => o.GameObjectPathId == targetEntry.PathId);
        Assert.True(prefabScene.RenderableCount >= 1);
    }

    [Fact]
    public void CollectGameObjectScripts_DecompilesMonoAndResolvesIl2CppMetadata()
    {
        string tpkPath = Path.Combine(AppContext.BaseDirectory, "classdata.tpk");
        if (!File.Exists(tpkPath))
            return;

        // 1. Granny 2018 (Mono): resolve class names AND decompile C# source code
        const string grannyDataDir = @"C:\Program Files (x86)\Steam\steamapps\common\Granny\Granny_Data";
        string level1Path = Path.Combine(grannyDataDir, "level1");
        if (File.Exists(level1Path))
        {
            using var service = new AssetsFileService();
            service.LoadClassPackage(tpkPath);
            var levelDoc = service.OpenAssetsFile(level1Path);
            service.PreloadReferencedExternals(levelDoc);

            GameObjectScriptAttachment? foundScript = null;
            foreach (var go in levelDoc.Entries.Where(e => string.Equals(e.TypeName, "GameObject", StringComparison.OrdinalIgnoreCase)).Take(120))
            {
                var scripts = MonoScriptDecompilerService.CollectGameObjectScripts(service, levelDoc, go.PathId, includeChildren: false);
                if (scripts.Count > 0)
                {
                    foundScript = scripts[0];
                    break;
                }
            }

            Assert.NotNull(foundScript);
            Assert.False(string.IsNullOrWhiteSpace(foundScript!.Metadata.ClassName));
            Assert.True(
                MonoScriptDecompilerService.TryDecompileScriptMetadata(foundScript.Metadata, levelDoc.FilePath, out var result, out string? err),
                err);
            Assert.NotNull(result);
            Assert.Contains("class ", result!.SourceCode);
        }

        // 2. Granny Unity 6 (IL2CPP) if present: verify metadata still resolves cleanly without crashing
        const string granny6Dir = @"C:\Program Files (x86)\Steam\steamapps\common\Granny\Granny_Data";
        string[] candidateIl2Cpp =
        {
            @"C:\Program Files (x86)\Steam\steamapps\common\Granny 1.8\Granny_Data\level1",
            @"C:\Program Files (x86)\Steam\steamapps\common\Granny Remake\Granny_Data\level1",
            Path.Combine(granny6Dir, "sharedassets1.assets")
        };
        foreach (string path in candidateIl2Cpp)
        {
            if (!File.Exists(path)) continue;
            using var service = new AssetsFileService();
            service.LoadClassPackage(tpkPath);
            var doc = service.OpenAssetsFile(path);
            service.PreloadReferencedExternals(doc);
            foreach (var go in doc.Entries.Where(e => string.Equals(e.TypeName, "GameObject", StringComparison.OrdinalIgnoreCase)).Take(40))
            {
                var list = MonoScriptDecompilerService.CollectGameObjectScripts(service, doc, go.PathId, includeChildren: false);
                if (list.Count > 0)
                {
                    Assert.False(string.IsNullOrWhiteSpace(list[0].Metadata.ClassName));
                    break;
                }
            }
        }
    }

    [Fact]
    public void StandaloneGameObjectHelpers_AssignMeshMaterialTextureAndDuplicateHierarchy_Persist()
    {
        const string grannyDataDir = @"C:\Program Files (x86)\Steam\steamapps\common\Granny\Granny_Data";
        string level3Src = Path.Combine(grannyDataDir, "level3");
        string shared3Src = Path.Combine(grannyDataDir, "sharedassets3.assets");
        string tpkPath = Path.Combine(AppContext.BaseDirectory, "classdata.tpk");
        if (!File.Exists(level3Src) || !File.Exists(shared3Src) || !File.Exists(tpkPath))
            return;

        string tempDir = Path.Combine(Path.GetTempPath(), "AssetSalad_RegularEditor_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string tempLevel = Path.Combine(tempDir, "level3");
            string tempShared3 = Path.Combine(tempDir, "sharedassets3.assets");
            File.Copy(level3Src, tempLevel);
            File.Copy(shared3Src, tempShared3);
            foreach (string sidecar in Directory.GetFiles(grannyDataDir, "sharedassets3.assets.resS"))
                File.Copy(sidecar, Path.Combine(tempDir, Path.GetFileName(sidecar)));

            // Create a tiny 4x4 red PNG for texture replacement test
            string testPng = Path.Combine(tempDir, "red_test.png");
            byte[] rgba = new byte[4 * 4 * 4];
            for (int i = 0; i < rgba.Length; i += 4)
            {
                rgba[i] = 220; rgba[i + 1] = 40; rgba[i + 2] = 40; rgba[i + 3] = 255;
            }
            using (var fs = File.Create(testPng))
            {
                new StbImageWriteSharp.ImageWriter().WritePng(rgba, 4, 4, StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha, fs);
            }

            long rootId;
            long clonedRootId;
            long matId;

            using (var service = new AssetsFileService())
            {
                service.LoadClassPackage(tpkPath);
                var levelDoc = service.OpenAssetsFile(tempLevel);
                var sharedDoc = service.OpenAssetsFile(tempShared3);
                var mats = SceneViewerService.CollectAvailableMaterials(service, new[] { levelDoc, sharedDoc });
                Assert.NotEmpty(mats);
                matId = mats[0].PathId;

                var cubeChoice = new SceneMeshChoice("Cube (Built-in 1x1x1)", true, null, 0, "Cube");
                Assert.True(SceneViewerService.TryCreateSceneObject(
                    service,
                    new SaladSceneData(),
                    levelDoc,
                    "EditorTestObj",
                    cubeChoice,
                    mats[0],
                    System.Numerics.Vector3.Zero,
                    out var created,
                    out string? createErr,
                    EssentialComponentKind.BoxCollider), createErr);
                rootId = created!.GameObjectPathId;

                // Swap material & mesh via standalone GameObject helpers (no SaladSceneData)
                var altMat = mats.Count > 1 ? mats[1] : mats[0];
                Assert.True(SceneViewerService.TryAssignMaterialToGameObject(
                    service, levelDoc, rootId, 0, altMat.Doc, altMat.PathId, out string? matErr), matErr);
                Assert.True(SceneViewerService.TryAssignMeshToGameObject(
                    service, levelDoc, rootId, cubeChoice, out string? meshErr), meshErr);
                Assert.True(SceneViewerService.TryReplaceGameObjectTextureFromImage(
                    service, levelDoc, rootId, 0, testPng, out var modDocs, out string? texErr), texErr);
                Assert.NotEmpty(modDocs);

                // Duplicate hierarchy via standalone helper
                Assert.True(SceneViewerService.TryDuplicateGameObjectHierarchy(
                    service, levelDoc, rootId, out clonedRootId, out string? dupErr), dupErr);
                Assert.NotEqual(rootId, clonedRootId);

                foreach (var d in service.GetDirtyDocuments())
                    service.SaveDocument(d, createBackupOverride: false);
            }

            // Reload fresh and verify both original and duplicated hierarchy persisted
            using (var verify = new AssetsFileService())
            {
                verify.LoadClassPackage(tpkPath);
                var levelDoc2 = verify.OpenAssetsFile(tempLevel);
                Assert.True(AssetObjectService.TryReadGameObject(verify, levelDoc2, rootId, out var origGo) && origGo != null);
                Assert.True(AssetObjectService.TryReadGameObject(verify, levelDoc2, clonedRootId, out var copyGo) && copyGo != null);
                Assert.Contains("(Copy)", copyGo!.Name);
                Assert.Equal(origGo!.Components.Count, copyGo.Components.Count);
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { /* ignore */ }
        }
    }
}
