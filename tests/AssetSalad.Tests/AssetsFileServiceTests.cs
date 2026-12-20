using System.Text;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using AssetSalad.Core.Services;

namespace AssetSalad.Tests;

public sealed class AssetsFileServiceTests : IDisposable
{
    private readonly string _tempDir;

    public AssetsFileServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AssetSaladTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void OpenAssetsFile_ReadsEntriesAndPropertyTree()
    {
        string path = SyntheticAssetsBuilder.CreateSampleAssetsFile(_tempDir);
        using var service = new AssetsFileService();

        var doc = service.OpenAssetsFile(path);

        Assert.Equal("2022.3.10f1", doc.UnityVersion);
        Assert.True(doc.HasTypeTree);
        Assert.Equal(2, doc.Entries.Count);

        var textEntry = doc.Entries.Single(e => e.PathId == 1);
        Assert.Equal("hello_salad", textEntry.Name);
        Assert.Equal("TextAsset", textEntry.TypeName);

        var configEntry = doc.Entries.Single(e => e.PathId == 2);
        Assert.Equal("SaladConfig", configEntry.Name);
        Assert.Equal("GameObject", configEntry.TypeName);

        var rootField = service.GetAssetBaseField(doc, 2);
        Assert.NotNull(rootField);
        var tree = service.BuildPropertyTree(rootField!);
        Assert.Equal("SaladConfig", tree.Children.Single(c => c.FieldName == "m_Name").DisplayValue);
        Assert.Equal("true", tree.Children.Single(c => c.FieldName == "m_IsActive").DisplayValue);
        Assert.Equal("7", tree.Children.Single(c => c.FieldName == "m_Layer").DisplayValue);
    }

    [Fact]
    public void LiveEditPrimitivesAndSave_PersistsAcrossReload()
    {
        string path = SyntheticAssetsBuilder.CreateSampleAssetsFile(_tempDir);
        using var service = new AssetsFileService();

        var doc = service.OpenAssetsFile(path);
        var rootField = service.GetAssetBaseField(doc, 2)!;
        var tree = service.BuildPropertyTree(rootField);

        var nameNode = tree.Children.Single(c => c.FieldName == "m_Name");
        var activeNode = tree.Children.Single(c => c.FieldName == "m_IsActive");
        var layerNode = tree.Children.Single(c => c.FieldName == "m_Layer");
        var speedNode = tree.Children.Single(c => c.FieldName == "m_Speed");

        Assert.True(service.UpdateFieldValue(doc, 2, nameNode.PathIndices, "IcebergSalad", out _));
        Assert.True(service.UpdateFieldValue(doc, 2, activeNode.PathIndices, "false", out _));
        Assert.True(service.UpdateFieldValue(doc, 2, layerNode.PathIndices, "12", out _));
        Assert.True(service.UpdateFieldValue(doc, 2, speedNode.PathIndices, "99.25", out _));

        Assert.True(doc.IsDirty);
        Assert.Equal("IcebergSalad", doc.Entries.Single(e => e.PathId == 2).Name);

        // Save in-place and verify state resets cleanly while edits persist
        service.SaveDocument(doc);
        Assert.False(doc.IsDirty);

        service.CloseDocument(doc);

        using var verifyService = new AssetsFileService();
        var reloaded = verifyService.OpenAssetsFile(path);
        var reloadedField = verifyService.GetAssetBaseField(reloaded, 2)!;
        Assert.Equal("IcebergSalad", reloadedField["m_Name"].AsString);
        Assert.False(reloadedField["m_IsActive"].AsBool);
        Assert.Equal(12, reloadedField["m_Layer"].AsInt);
        Assert.Equal(99.25f, reloadedField["m_Speed"].AsFloat);
    }

    [Fact]
    public void EditTextAssetAndSaveAs_PersistsScriptContent()
    {
        string path = SyntheticAssetsBuilder.CreateSampleAssetsFile(_tempDir);
        string saveAsPath = Path.Combine(_tempDir, "edited_copy.assets");

        using var service = new AssetsFileService();
        var doc = service.OpenAssetsFile(path);

        Assert.True(service.TryGetTextAssetContent(doc, 1, out string original));
        Assert.Equal("Hello from AssetSalad!", original);

        Assert.True(service.UpdateTextAssetContent(doc, 1, "Updated crisp iceberg text!", out string? err), err);
        service.SaveDocument(doc, saveAsPath);

        using var verifyService = new AssetsFileService();
        var reloaded = verifyService.OpenAssetsFile(saveAsPath);
        Assert.True(verifyService.TryGetTextAssetContent(reloaded, 1, out string updated));
        Assert.Equal("Updated crisp iceberg text!", updated);
    }

    [Fact]
    public void RemoveAssetAndSave_RemovesEntryFromSavedFile()
    {
        string path = SyntheticAssetsBuilder.CreateSampleAssetsFile(_tempDir);
        using var service = new AssetsFileService();
        var doc = service.OpenAssetsFile(path);

        service.MarkAssetRemoved(doc, 1);
        Assert.True(doc.Entries.Single(e => e.PathId == 1).IsRemoved);
        service.SaveDocument(doc);

        Assert.DoesNotContain(doc.Entries, e => e.PathId == 1);
        Assert.Single(doc.Entries);
    }

    [Fact]
    public void HexFormatter_FormatsBytesWithAsciiSidebar()
    {
        byte[] sample = "AssetSalad!"u8.ToArray();
        string hex = HexFormatter.Format(sample);

        Assert.Contains("00000000", hex);
        Assert.Contains("41 73 73 65 74 53 61 6C", hex);
        Assert.Contains("|AssetSalad!|", hex);
    }

    [Fact]
    public void BuildFsb5Pcm16_RoundTripsBackToValidWav()
    {
        // Generate 0.1s 440Hz sine wave at 44100 Hz stereo PCM16
        int sampleRate = 44100;
        int channels = 2;
        int frames = sampleRate / 10;
        byte[] pcm = new byte[frames * channels * 2];
        for (int i = 0; i < frames; i++)
        {
            short s = (short)(Math.Sin(2 * Math.PI * 440.0 * i / sampleRate) * 16000);
            for (int c = 0; c < channels; c++)
            {
                int idx = (i * channels + c) * 2;
                pcm[idx] = (byte)(s & 0xFF);
                pcm[idx + 1] = (byte)((s >> 8) & 0xFF);
            }
        }

        byte[] fsb5 = AudioImportService.BuildFsb5Pcm16(pcm, sampleRate, channels);
        Assert.Equal((byte)'F', fsb5[0]);
        Assert.Equal((byte)'S', fsb5[1]);
        Assert.Equal((byte)'B', fsb5[2]);
        Assert.Equal((byte)'5', fsb5[3]);

        bool ok = AudioExportService.TryDecodeFsb5ToWav(fsb5, out byte[] wavBytes, out string? err);
        Assert.True(ok, err);
        Assert.True(wavBytes.Length > pcm.Length);
        Assert.Equal((byte)'R', wavBytes[0]);
        Assert.Equal((byte)'I', wavBytes[1]);
        Assert.Equal((byte)'F', wavBytes[2]);
        Assert.Equal((byte)'F', wavBytes[3]);
    }

    [Fact]
    public void GameObjectObjectService_ReadsAndUpdatesAndPersists()
    {
        string path = SyntheticAssetsBuilder.CreateSampleAssetsFile(_tempDir);
        using var service = new AssetsFileService();
        var doc = service.OpenAssetsFile(path);

        Assert.True(AssetObjectService.TryReadGameObject(service, doc, 2, out var goInfo));
        Assert.NotNull(goInfo);
        Assert.Equal("SaladConfig", goInfo!.Name);
        Assert.True(goInfo.IsActive);
        Assert.Equal(7u, goInfo.Layer);

        Assert.True(AssetObjectService.UpdateGameObject(service, doc, 2, "CrispLettuce", false, 9u, 0, out string? err), err);
        service.SaveDocument(doc);
        service.CloseDocument(doc);

        using var verifyService = new AssetsFileService();
        var reloaded = verifyService.OpenAssetsFile(path);
        Assert.True(AssetObjectService.TryReadGameObject(verifyService, reloaded, 2, out var updated));
        Assert.Equal("CrispLettuce", updated!.Name);
        Assert.False(updated.IsActive);
        Assert.Equal(9u, updated.Layer);
    }

    [Fact]
    public void GrannySharedAssets3_ReadsCoreUnityObjectTypes()
    {
        string grannyAssets3 = @"D:\Soft\Granny 1.2.1\Granny_Data\sharedassets3.assets";
        string tpkPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "AssetSalad.App", "Resources", "classdata.tpk"));
        if (!File.Exists(grannyAssets3) || !File.Exists(tpkPath))
            return;

        using var service = new AssetsFileService();
        service.LoadClassPackage(tpkPath);
        var doc = service.OpenAssetsFile(grannyAssets3);

        var spriteEntry = doc.Entries.First(e => e.TypeName == "Sprite");
        Assert.True(AssetObjectService.TryReadSprite(service, doc, spriteEntry.PathId, out var spriteInfo, out string? spriteErr), spriteErr);
        Assert.NotNull(spriteInfo);
        Assert.True(spriteInfo!.RectW > 0 && spriteInfo.RectH > 0);
        Assert.NotNull(spriteInfo.CroppedPngBytes);

        var matEntry = doc.Entries.First(e => e.TypeName == "Material");
        Assert.True(AssetObjectService.TryReadMaterial(service, doc, matEntry.PathId, out var matInfo));
        Assert.NotNull(matInfo);

        var animEntry = doc.Entries.First(e => e.TypeName == "AnimationClip");
        Assert.True(AssetObjectService.TryReadAnimationClip(service, doc, animEntry.PathId, out var animInfo));
        Assert.NotNull(animInfo);
        Assert.False(string.IsNullOrWhiteSpace(animInfo!.SummaryJson));

        var goEntry = doc.Entries.First(e => e.TypeName == "GameObject");
        Assert.True(AssetObjectService.TryReadGameObject(service, doc, goEntry.PathId, out var goInfo));
        Assert.NotNull(goInfo);
        Assert.NotEmpty(goInfo!.Components);

        var trEntry = doc.Entries.First(e => e.TypeName == "Transform");
        Assert.True(AssetObjectService.TryReadTransform(service, doc, trEntry.PathId, out var trInfo));
        Assert.NotNull(trInfo);

        var shaderEntry = doc.Entries.First(e => e.TypeName == "Shader");
        Assert.True(AssetObjectService.TryReadShader(service, doc, shaderEntry.PathId, out var shaderInfo));
        Assert.NotNull(shaderInfo);
        Assert.False(string.IsNullOrWhiteSpace(shaderInfo!.SummaryText));
    }

    [Fact]
    public void RevertAssetAndRevertAll_RestoresOriginalValuesAndClearsDirty()
    {
        string path = SyntheticAssetsBuilder.CreateSampleAssetsFile(_tempDir);
        using var service = new AssetsFileService();
        var doc = service.OpenAssetsFile(path);

        var textEntry = doc.Entries.Single(e => e.PathId == 1);
        var goEntry = doc.Entries.Single(e => e.PathId == 2);
        uint origTextSize = textEntry.OriginalByteSize;
        string origGoName = goEntry.OriginalName;

        Assert.True(service.UpdateTextAssetContent(doc, 1, "Completely different long text!", out _));
        service.MarkAssetRemoved(doc, 2);
        Assert.True(doc.IsDirty);
        Assert.True(textEntry.IsModified);
        Assert.True(goEntry.IsRemoved);

        // Revert single asset (#1) — doc stays dirty because #2 is still removed
        Assert.True(service.RevertAsset(doc, 1));
        Assert.False(textEntry.IsModified);
        Assert.Equal(origTextSize, textEntry.ByteSize);
        Assert.True(service.TryGetTextAssetContent(doc, 1, out string restoredText));
        Assert.Equal("Hello from AssetSalad!", restoredText);
        Assert.True(doc.IsDirty);

        // Re-edit #1, then RevertAll — restores both #1 and #2 and clears IsDirty
        Assert.True(AssetObjectService.UpdateGameObject(service, doc, 1, "Temp", true, 0, 0, out _));
        service.RevertAll(doc);
        Assert.False(doc.IsDirty);
        Assert.False(textEntry.IsModified);
        Assert.False(goEntry.IsRemoved);
        Assert.Equal(origGoName, goEntry.Name);
        Assert.True(AssetObjectService.TryReadGameObject(service, doc, 2, out var restoredGo));
        Assert.Equal("SaladConfig", restoredGo!.Name);
    }

    [Fact]
    public void FontObjectService_ReadsAndReplacesInt8ArrayFontData()
    {
        // Build a synthetic .assets file with Font (ClassID 128) where m_FontData.Array uses SInt8 elements
        string fontAssetsPath = Path.Combine(_tempDir, "font_test.assets");
        byte[] ttfHeader = { 0x00, 0x01, 0x00, 0x00, 0x41, 0x42 };
        byte[] otfHeader = { (byte)'O', (byte)'T', (byte)'T', (byte)'O', 0x55, 0x66 };

        var strBuf = new MemoryStream();
        var offsets = new Dictionary<string, uint>();
        uint AddStr(string s)
        {
            if (offsets.TryGetValue(s, out uint existing)) return existing;
            uint off = (uint)strBuf.Position;
            byte[] b = Encoding.UTF8.GetBytes(s);
            strBuf.Write(b, 0, b.Length);
            strBuf.WriteByte(0);
            offsets[s] = off;
            return off;
        }

        TypeTreeNode Node(byte lvl, string t, string n, int size, TypeTreeNodeFlags flags = TypeTreeNodeFlags.None, uint meta = 0) => new()
        {
            Version = 1,
            Level = lvl,
            TypeFlags = flags,
            TypeStrOffset = AddStr(t),
            NameStrOffset = AddStr(n),
            ByteSize = size,
            MetaFlags = meta
        };

        var nodes = new List<TypeTreeNode>
        {
            Node(0, "Font", "Base", -1),
            Node(1, "string", "m_Name", -1, meta: 0x4000),
            Node(2, "Array", "Array", -1, TypeTreeNodeFlags.Array, 0x4000),
            Node(3, "int", "size", 4),
            Node(3, "char", "data", 1),
            Node(1, "int", "m_FontSize", 4),
            Node(1, "vector", "m_FontData", -1),
            Node(2, "Array", "Array", -1, TypeTreeNodeFlags.Array, 0x4000),
            Node(3, "int", "size", 4),
            Node(3, "SInt8", "data", 1)
        };

        byte[] payload;
        using (var ms = new MemoryStream())
        using (var w = new AssetsFileWriter(ms))
        {
            w.WriteCountStringInt32("TestFont");
            w.Align();
            w.Write(16); // m_FontSize
            w.Write(ttfHeader.Length);
            foreach (byte b in ttfHeader) w.Write(unchecked((sbyte)b));
            w.Align();
            payload = ms.ToArray();
        }

        var file = new AssetsFile
        {
            Header = new AssetsFileHeader { Version = 22, Endianness = false },
            Metadata = new AssetsFileMetadata
            {
                UnityVersion = "2019.2.11f1",
                TargetPlatform = 19,
                TypeTreeEnabled = true,
                TypeTreeTypes = new List<TypeTreeType>
                {
                    new()
                    {
                        TypeId = (int)AssetClassID.Font,
                        ScriptTypeIndex = ushort.MaxValue,
                        TypeHash = new Hash128(new byte[16]),
                        TypeDependencies = Array.Empty<int>(),
                        TypeBlob = new TypeTreeBlob(),
                        Nodes = nodes,
                        StringBufferBytes = strBuf.ToArray()
                    }
                },
                AssetInfos = new List<AssetFileInfo>(),
                ScriptTypes = new List<AssetPPtr>(),
                Externals = new List<AssetsFileExternal>(),
                RefTypes = new List<TypeTreeType>(),
                UserInformation = string.Empty
            }
        };

        var fontInfoEntry = new AssetFileInfo
        {
            PathId = 10,
            TypeIdOrIndex = 0,
            TypeId = (int)AssetClassID.Font,
            ScriptTypeIndex = ushort.MaxValue
        };
        fontInfoEntry.SetNewData(payload);
        file.Metadata.AssetInfos.Add(fontInfoEntry);

        using (var fs = File.Create(fontAssetsPath))
        using (var writer = new AssetsFileWriter(fs))
            file.Write(writer, 0);

        using var service = new AssetsFileService();
        var doc = service.OpenAssetsFile(fontAssetsPath);

        Assert.True(AssetObjectService.TryReadFont(service, doc, 10, out var info, out byte[] readBytes));
        Assert.NotNull(info);
        Assert.Equal("TestFont", info!.Name);
        Assert.Equal(16, info.FontSize);
        Assert.Equal(".ttf", info.Extension);
        Assert.Equal(ttfHeader, readBytes);

        Assert.True(AssetObjectService.ReplaceFontBytes(service, doc, 10, otfHeader, out string? err), err);
        service.SaveDocument(doc);
        service.CloseDocument(doc);

        using var verifyService = new AssetsFileService();
        var reloaded = verifyService.OpenAssetsFile(fontAssetsPath);
        Assert.True(AssetObjectService.TryReadFont(verifyService, reloaded, 10, out var updatedInfo, out byte[] updatedBytes));
        Assert.Equal(".otf", updatedInfo!.Extension);
        Assert.Equal(otfHeader, updatedBytes);
    }

    [Fact]
    public void GrannyData_ReadsAllFontsWithoutCastError()
    {
        string grannyDir = @"D:\Soft\Granny 1.2.1\Granny_Data";
        string tpkPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "AssetSalad.App", "Resources", "classdata.tpk"));
        if (!Directory.Exists(grannyDir) || !File.Exists(tpkPath))
            return;

        using var service = new AssetsFileService();
        service.LoadClassPackage(tpkPath);

        foreach (string file in Directory.GetFiles(grannyDir, "*.assets"))
        {
            var doc = service.OpenAssetsFile(file);
            foreach (var fontEntry in doc.Entries.Where(e => e.TypeName == "Font"))
            {
                Assert.True(AssetObjectService.TryReadFont(service, doc, fontEntry.PathId, out var fontInfo, out _));
                Assert.NotNull(fontInfo);
            }
            service.CloseDocument(doc);
        }
    }

    [Fact]
    public void ExportAllMedia_ExportsEveryAssetIncludingJsonAndRawFallback()
    {
        string path = SyntheticAssetsBuilder.CreateSampleAssetsFile(_tempDir);
        string outDir = Path.Combine(_tempDir, "all_export");
        using var service = new AssetsFileService();
        var doc = service.OpenAssetsFile(path);

        var res = service.ExportAllMedia(doc, outDir);

        Assert.Equal(2, res.TotalAssets);
        Assert.Equal(2, res.ExportedAssets);
        Assert.Equal(1, res.TextsExported);
        Assert.Equal(1, res.OtherExported);
        Assert.Empty(res.Errors);

        string txtFile = Path.Combine(outDir, "TextAssets", "hello_salad_1.txt");
        string goFile = Path.Combine(outDir, "GameObject", "SaladConfig_2.json");
        Assert.True(File.Exists(txtFile));
        Assert.True(File.Exists(goFile));
        Assert.Equal("Hello from AssetSalad!", File.ReadAllText(txtFile));
        Assert.Contains("\"m_Name\": \"SaladConfig\"", File.ReadAllText(goFile));
    }

    [Fact]
    public void AnimationClip_ExportsFullJsonFromGranny()
    {
        string grannyAssets3 = @"D:\Soft\Granny 1.2.1\Granny_Data\sharedassets3.assets";
        string tpkPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "AssetSalad.App", "Resources", "classdata.tpk"));
        if (!File.Exists(grannyAssets3) || !File.Exists(tpkPath))
            return;

        using var service = new AssetsFileService();
        service.LoadClassPackage(tpkPath);
        var doc = service.OpenAssetsFile(grannyAssets3);

        var animEntry = doc.Entries.First(e => e.TypeName == "AnimationClip");
        Assert.True(service.TryExportSingleAsset(doc, animEntry, out byte[] animBytes, out string animExt, out string animFolder, out bool animRaw));
        Assert.Equal(".anim.json", animExt);
        Assert.Equal("Animations", animFolder);
        Assert.False(animRaw);
        string animJson = Encoding.UTF8.GetString(animBytes);
        Assert.Contains("m_SampleRate", animJson);
        Assert.Contains("m_Name", animJson);

        var mbEntry = doc.Entries.First(e => e.TypeName == "MonoBehaviour");
        Assert.True(service.TryExportSingleAsset(doc, mbEntry, out byte[] mbBytes, out string mbExt, out _, out _));
        Assert.True(mbBytes.Length > 0);
        Assert.True(mbExt == ".json" || mbExt == ".bin");
    }

    [Fact]
    public void FbxBinaryWriter_ProducesValidFbx74HeaderAndFooter()
    {
        var ext = new FbxNode("FBXHeaderExtension");
        ext.Child("FBXHeaderVersion", 1003);
        ext.Child("FBXVersion", 7400);

        byte[] fbx = FbxBinaryWriter.Write(new[] { ext });

        Assert.True(fbx.Length > 180);
        Assert.Equal("Kaydara FBX Binary  \0", Encoding.ASCII.GetString(fbx, 0, 21));
        Assert.Equal(0x1A, fbx[21]);
        Assert.Equal(0x00, fbx[22]);
        Assert.Equal(7400u, BitConverter.ToUInt32(fbx, 23));

        byte[] expectedFooterMagic =
        {
            0xF8, 0x5A, 0x8C, 0x6A, 0xDE, 0xF5, 0xD9, 0x7E,
            0xEC, 0xE9, 0x0C, 0xE3, 0x75, 0x8F, 0x29, 0x0B
        };
        Assert.Equal(expectedFooterMagic, fbx[^16..]);
    }

    [Fact]
    public void FbxExportService_ExportsGrannyGameObjectsWithMeshesMaterialsAndBones()
    {
        string grannyAssets3 = @"D:\Soft\Granny 1.2.1\Granny_Data\sharedassets3.assets";
        string tpkPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "AssetSalad.App", "Resources", "classdata.tpk"));
        if (!File.Exists(grannyAssets3) || !File.Exists(tpkPath))
            return;

        using var service = new AssetsFileService();
        service.LoadClassPackage(tpkPath);
        var doc = service.OpenAssetsFile(grannyAssets3);

        // 1. SkinnedMeshRenderer GameObject: Plane001 (#1922, 7 bones + bindposes)
        string skinnedFbx = Path.Combine(_tempDir, "plane001_skinned.fbx");
        Assert.True(FbxExportService.ExportGameObjectToFbx(service, doc, 1922, skinnedFbx, out var skinnedRes, out string? err1), err1);
        Assert.True(File.Exists(skinnedFbx));
        byte[] skinnedBytes = File.ReadAllBytes(skinnedFbx);
        Assert.Equal("Kaydara FBX Binary  \0", Encoding.ASCII.GetString(skinnedBytes, 0, 21));
        Assert.True(skinnedRes.MeshesExported >= 1);
        Assert.True(skinnedRes.BonesExported >= 7);
        Assert.True(skinnedRes.MaterialsExported >= 1);
        if (skinnedRes.TexturesExported > 0)
        {
            Assert.True(Directory.Exists(Path.Combine(_tempDir, "Textures")));
            Assert.NotEmpty(Directory.GetFiles(Path.Combine(_tempDir, "Textures"), "*.png"));
        }

        // 2. MeshRenderer GameObject (find first GameObject with a MeshFilter + MeshRenderer)
        long mrGoId = 0;
        foreach (var entry in doc.Entries.Where(e => e.TypeName == "MeshFilter"))
        {
            var mf = service.GetAssetBaseField(doc, entry.PathId);
            if (mf != null && mf["m_GameObject"]["m_FileID"].AsInt == 0 && mf["m_Mesh"]["m_PathID"].AsLong != 0)
            {
                mrGoId = mf["m_GameObject"]["m_PathID"].AsLong;
                break;
            }
        }
        Assert.NotEqual(0L, mrGoId);

        string staticFbx = Path.Combine(_tempDir, "static_mesh.fbx");
        Assert.True(FbxExportService.ExportGameObjectToFbx(service, doc, mrGoId, staticFbx, out var staticRes, out string? err2), err2);
        Assert.True(File.Exists(staticFbx));
        Assert.True(staticRes.NodesExported >= 1);
        Assert.True(staticRes.MeshesExported >= 1);
    }

    [Fact]
    public void ImportAssetJson_UpdatesFieldsAndResizesArray()
    {
        string path = SyntheticAssetsBuilder.CreateSampleAssetsFile(_tempDir);
        using (var service = new AssetsFileService())
        {
            var doc = service.OpenAssetsFile(path);
            var root = service.GetAssetBaseField(doc, 2);
            Assert.NotNull(root);

            string json = AssetJsonExporter.SerializeToJson(root!);
            var node = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
            node["m_Name"] = "JsonSalad";
            node["m_Layer"] = 12;
            node["m_IsActive"] = false;

            Assert.True(service.ImportAssetJson(doc, 2, node.ToJsonString(), out string? error), error);
            service.SaveDocument(doc);
        }

        using (var verifyService = new AssetsFileService())
        {
            var doc2 = verifyService.OpenAssetsFile(path);
            var root2 = verifyService.GetAssetBaseField(doc2, 2);
            Assert.NotNull(root2);
            Assert.Equal("JsonSalad", root2!["m_Name"].AsString);
            Assert.Equal(12, root2["m_Layer"].AsInt);
            Assert.False(root2["m_IsActive"].AsBool);
        }

        // Also verify dynamic Array resizing on a real GameObject if Granny_Data is available
        string grannyAssets3 = @"D:\Soft\Granny 1.2.1\Granny_Data\sharedassets3.assets";
        string tpkPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "AssetSalad.App", "Resources", "classdata.tpk"));
        if (File.Exists(grannyAssets3) && File.Exists(tpkPath))
        {
            using var gService = new AssetsFileService();
            gService.LoadClassPackage(tpkPath);
            var gDoc = gService.OpenAssetsFile(grannyAssets3);
            var goRoot = gService.GetAssetBaseField(gDoc, 1922);
            Assert.NotNull(goRoot);
            int origCount = goRoot!["m_Component"]["Array"].Children.Count;

            string gJson = AssetJsonExporter.SerializeToJson(goRoot);
            var gNode = System.Text.Json.Nodes.JsonNode.Parse(gJson)!.AsObject();
            gNode["m_Component"]!["Array"]!.AsArray().Add(new System.Text.Json.Nodes.JsonObject
            {
                ["component"] = new System.Text.Json.Nodes.JsonObject
                {
                    ["m_FileID"] = 0,
                    ["m_PathID"] = 999999L
                }
            });

            Assert.True(gService.ImportAssetJson(gDoc, 1922, gNode.ToJsonString(), out string? gErr), gErr);
            var updated = gService.GetAssetBaseField(gDoc, 1922)!;
            Assert.Equal(origCount + 1, updated["m_Component"]["Array"].Children.Count);
            Assert.Equal(999999L, updated["m_Component"]["Array"][origCount]["component"]["m_PathID"].AsLong);
        }
    }

    [Fact]
    public void CloneAsset_DuplicatesAssetAndPersistsOnSave()
    {
        string path = SyntheticAssetsBuilder.CreateSampleAssetsFile(_tempDir);
        long newPathId;
        using (var service = new AssetsFileService())
        {
            var doc = service.OpenAssetsFile(path);
            Assert.True(service.CloneAsset(doc, 1, out newPathId, out string? error), error);
            Assert.True(newPathId > 2);
            service.SaveDocument(doc);
        }

        using (var verifyService = new AssetsFileService())
        {
            var doc2 = verifyService.OpenAssetsFile(path);
            Assert.Equal(3, doc2.Entries.Count);
            var cloned = doc2.Entries.SingleOrDefault(e => e.PathId == newPathId);
            Assert.NotNull(cloned);
            Assert.Equal("TextAsset", cloned!.TypeName);
            Assert.Equal("hello_salad", cloned.Name);
        }
    }

    [Fact]
    public void OpenAnyFile_ReadsAndSavesUnity3dBundle()
    {
        string assetsPath = SyntheticAssetsBuilder.CreateSampleAssetsFile(_tempDir);
        byte[] assetsBytes = File.ReadAllBytes(assetsPath);
        string bundlePath = Path.Combine(_tempDir, "sample.unity3d");

        // Build a minimal uncompressed UnityFS bundle, then pack with LZ4
        var bun = new AssetBundleFile();
        bun.Header = new AssetBundleHeader
        {
            Signature = "UnityFS",
            Version = 7,
            GenerationVersion = "5.x.x",
            EngineVersion = "2022.3.10f1",
            FileStreamHeader = new AssetBundleFSHeader
            {
                TotalFileSize = 0,
                CompressedSize = 0,
                DecompressedSize = 0,
                Flags = AssetBundleFSHeaderFlags.HasDirectoryInfo | AssetBundleFSHeaderFlags.BlockInfoNeedPaddingAtStart
            }
        };
        bun.BlockAndDirInfo = new AssetBundleBlockAndDirInfo
        {
            Hash = default,
            BlockInfos = new[]
            {
                new AssetBundleBlockInfo
                {
                    DecompressedSize = (uint)assetsBytes.Length,
                    CompressedSize = (uint)assetsBytes.Length,
                    Flags = 0
                }
            },
            DirectoryInfos = new List<AssetBundleDirectoryInfo>
            {
                new AssetBundleDirectoryInfo
                {
                    Offset = 0,
                    DecompressedSize = assetsBytes.Length,
                    Flags = 4,
                    Name = "CAB-test123"
                }
            }
        };
        bun.DataIsCompressed = false;
        bun.BlockAndDirInfo.DirectoryInfos[0].SetNewData(assetsBytes);

        string rawBundle = Path.Combine(_tempDir, "raw.unity3d");
        using (var fs = File.Create(rawBundle))
        using (var writer = new AssetsFileWriter(fs))
        {
            bun.Write(writer, 0);
        }

        using (var rfs = File.OpenRead(rawBundle))
        using (var reader = new AssetsFileReader(rfs))
        {
            var rawBun = new AssetBundleFile();
            rawBun.Read(reader);
            using var pfs = File.Create(bundlePath);
            using var pwriter = new AssetsFileWriter(pfs);
            rawBun.Pack(pwriter, AssetBundleCompressionType.LZ4, true, null);
            rawBun.Close();
        }

        Assert.True(AssetsFileService.IsAssetBundleFile(bundlePath));

        using (var service = new AssetsFileService())
        {
            var docs = service.OpenAnyFile(bundlePath);
            Assert.Single(docs);
            var doc = docs[0];
            Assert.Equal("CAB-test123", doc.BundleEntryName);

            var root = service.GetAssetBaseField(doc, 2)!;
            root["m_Name"].AsString = "BundledSalad";
            service.CommitBaseField(doc, 2, root);
            service.SaveDocument(doc);
        }

        using (var verifyService = new AssetsFileService())
        {
            var docs2 = verifyService.OpenAnyFile(bundlePath);
            Assert.Single(docs2);
            var root2 = verifyService.GetAssetBaseField(docs2[0], 2);
            Assert.NotNull(root2);
            Assert.Equal("BundledSalad", root2!["m_Name"].AsString);
        }
    }

    [Fact]
    public void MonoCecil_ReadsMonoBehaviourFieldsOnGranny()
    {
        string grannyAssets3 = @"D:\Soft\Granny 1.2.1\Granny_Data\sharedassets3.assets";
        string tpkPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "AssetSalad.App", "Resources", "classdata.tpk"));
        if (!File.Exists(grannyAssets3) || !File.Exists(tpkPath))
            return;

        using var service = new AssetsFileService();
        service.LoadClassPackage(tpkPath);
        var doc = service.OpenAssetsFile(grannyAssets3);

        var monoEntries = doc.Entries.Where(e => e.TypeName == "MonoBehaviour").Take(20).ToList();
        Assert.NotEmpty(monoEntries);

        bool foundWithCustomFields = false;
        foreach (var entry in monoEntries)
        {
            var field = service.GetAssetBaseField(doc, entry.PathId);
            if (field != null && field.Children.Count > 4)
            {
                foundWithCustomFields = true;
                break;
            }
        }
        Assert.True(foundWithCustomFields, "Expected at least one MonoBehaviour with custom Managed DLL fields.");
    }

    [Fact]
    public void AddAndRemoveArrayElement_UpdatesTagManagerSafely()
    {
        string grannyGgm = @"D:\Soft\Granny 1.2.1\Granny_Data\globalgamemanagers";
        string tpkPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "AssetSalad.App", "Resources", "classdata.tpk"));
        if (!File.Exists(grannyGgm) || !File.Exists(tpkPath))
            return;

        string tempGgm = Path.Combine(_tempDir, "globalgamemanagers");
        File.Copy(grannyGgm, tempGgm);

        long tagMgrId;
        int origCount;
        int[] tagsArrayPath;
        using (var service = new AssetsFileService())
        {
            service.LoadClassPackage(tpkPath);
            var doc = service.OpenAssetsFile(tempGgm);
            var tagEntry = doc.Entries.First(e => e.TypeName == "TagManager");
            tagMgrId = tagEntry.PathId;

            var root = service.GetAssetBaseField(doc, tagMgrId)!;
            var tree = service.BuildPropertyTree(root);
            var tagsArrayNode = tree.Children.First(c => c.FieldName == "tags").Children.First(c => c.IsArray);
            tagsArrayPath = tagsArrayNode.PathIndices;
            origCount = tagsArrayNode.Children.Count;

            Assert.True(service.AddArrayElement(doc, tagMgrId, tagsArrayPath, "SaladTag", out string? err1), err1);
            service.SaveDocument(doc);
        }

        using (var verifyService = new AssetsFileService())
        {
            verifyService.LoadClassPackage(tpkPath);
            var doc2 = verifyService.OpenAssetsFile(tempGgm);
            var root2 = verifyService.GetAssetBaseField(doc2, tagMgrId)!;
            var tagsArr = root2["tags"]["Array"];
            Assert.Equal(origCount + 1, tagsArr.Children.Count);
            Assert.Equal("SaladTag", tagsArr[origCount].AsString);

            Assert.True(verifyService.RemoveArrayElement(doc2, tagMgrId, tagsArrayPath, origCount, out string? err2), err2);
            verifyService.SaveDocument(doc2);
        }

        using (var verifyService2 = new AssetsFileService())
        {
            verifyService2.LoadClassPackage(tpkPath);
            var doc3 = verifyService2.OpenAssetsFile(tempGgm);
            var root3 = verifyService2.GetAssetBaseField(doc3, tagMgrId)!;
            Assert.Equal(origCount, root3["tags"]["Array"].Children.Count);
        }
    }

    [Fact]
    public void SaveDocument_CreatesOriginalBakWhenAutoBackupEnabled()
    {
        string path = SyntheticAssetsBuilder.CreateSampleAssetsFile(_tempDir);
        byte[] originalBytes = File.ReadAllBytes(path);
        string bakPath = path + ".bak";

        using (var service = new AssetsFileService())
        {
            Assert.True(service.AutoBackupOnSave);
            var doc = service.OpenAssetsFile(path);
            var root = service.GetAssetBaseField(doc, 2)!;
            root["m_Name"].AsString = "EditedOnce";
            service.CommitBaseField(doc, 2, root);
            service.SaveDocument(doc);

            Assert.True(File.Exists(bakPath));
            Assert.Equal(originalBytes, File.ReadAllBytes(bakPath));

            // Second save must preserve original .bak instead of overwriting it
            var root2 = service.GetAssetBaseField(doc, 2)!;
            root2["m_Name"].AsString = "EditedTwice";
            service.CommitBaseField(doc, 2, root2);
            service.SaveDocument(doc);
            Assert.Equal(originalBytes, File.ReadAllBytes(bakPath));
        }

        // Verify disabling AutoBackupOnSave does not create .bak
        string path2 = Path.Combine(_tempDir, "nobak.assets");
        File.Copy(path, path2);
        using (var service2 = new AssetsFileService { AutoBackupOnSave = false })
        {
            var doc = service2.OpenAssetsFile(path2);
            var root = service2.GetAssetBaseField(doc, 2)!;
            root["m_Name"].AsString = "NoBakEdit";
            service2.CommitBaseField(doc, 2, root);
            service2.SaveDocument(doc);
            Assert.False(File.Exists(path2 + ".bak"));
        }
    }

    [Fact]
    public void MeshImportService_ReplacesMeshFromObjAndPersists()
    {
        string grannyAssets3 = @"D:\Soft\Granny 1.2.1\Granny_Data\sharedassets3.assets";
        string tpkPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "AssetSalad.App", "Resources", "classdata.tpk"));
        if (!File.Exists(grannyAssets3) || !File.Exists(tpkPath))
            return;

        string tempAssets = Path.Combine(_tempDir, "mesh_import_test.assets");
        File.Copy(grannyAssets3, tempAssets);

        string objPath = Path.Combine(_tempDir, "quad.obj");
        File.WriteAllText(objPath, """
            v -1 -1 0
            v  1 -1 0
            v  1  1 0
            v -1  1 0
            vt 0 0
            vt 1 0
            vt 1 1
            vt 0 1
            f 1/1 2/2 3/3 4/4
            """);

        long meshId;
        using (var service = new AssetsFileService())
        {
            service.LoadClassPackage(tpkPath);
            var doc = service.OpenAssetsFile(tempAssets);
            meshId = doc.Entries.First(e => e.TypeName == "Mesh").PathId;

            Assert.True(MeshImportService.TryReplaceMeshFromObj(service, doc, meshId, objPath, out string? err), err);
            service.SaveDocument(doc);
        }

        using (var verify = new AssetsFileService())
        {
            verify.LoadClassPackage(tpkPath);
            var doc2 = verify.OpenAssetsFile(tempAssets);
            var field = verify.GetAssetBaseField(doc2, meshId)!;
            Assert.True(MeshExportService.TryExtractPreviewData(doc2, field, out var preview, out string? pErr), pErr);
            Assert.Equal(4, preview!.Vertices.Length);
            Assert.Equal(6, preview.TriangleIndices.Length);
            Assert.NotNull(preview.Uv0);
            Assert.Equal(4, preview.Uv0!.Length);
        }
    }

    [Fact]
    public void UpdateMaterialTextureSlot_UpdatesPPtrAndPersists()
    {
        string grannyAssets3 = @"D:\Soft\Granny 1.2.1\Granny_Data\sharedassets3.assets";
        string tpkPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "AssetSalad.App", "Resources", "classdata.tpk"));
        if (!File.Exists(grannyAssets3) || !File.Exists(tpkPath))
            return;

        string tempAssets = Path.Combine(_tempDir, "mat_swap_test.assets");
        File.Copy(grannyAssets3, tempAssets);

        long matId = 0;
        string? slotName = null;
        const long newTexPathId = 424242L;

        using (var service = new AssetsFileService())
        {
            service.LoadClassPackage(tpkPath);
            var doc = service.OpenAssetsFile(tempAssets);
            foreach (var entry in doc.Entries.Where(e => e.TypeName == "Material"))
            {
                if (AssetObjectService.TryReadMaterial(service, doc, entry.PathId, out var mat) &&
                    mat != null && mat.Textures.Count > 0)
                {
                    matId = entry.PathId;
                    slotName = mat.Textures[0].SlotName;
                    break;
                }
            }
            Assert.NotEqual(0L, matId);
            Assert.NotNull(slotName);

            Assert.True(AssetObjectService.UpdateMaterialTextureSlot(service, doc, matId, slotName!, 0, newTexPathId, out string? err), err);
            service.SaveDocument(doc);
        }

        using (var verify = new AssetsFileService())
        {
            verify.LoadClassPackage(tpkPath);
            var doc2 = verify.OpenAssetsFile(tempAssets);
            Assert.True(AssetObjectService.TryReadMaterial(verify, doc2, matId, out var mat2) && mat2 != null);
            var slot = mat2!.Textures.First(t => t.SlotName == slotName);
            Assert.Equal(0, slot.FileId);
            Assert.Equal(newTexPathId, slot.PathId);
        }
    }

    [Fact]
    public void TryResolveExternalDocument_WhenTargetAlreadyOpen_DoesNotDisposeOpenDocument()
    {
        string targetPath = Path.Combine(_tempDir, "sharedassets0.assets");
        string referrerPath = Path.Combine(_tempDir, "level0.assets");
        File.Copy(SyntheticAssetsBuilder.CreateSampleAssetsFile(_tempDir), targetPath);
        File.Copy(targetPath, referrerPath);

        using var service = new AssetsFileService();
        var openTarget = service.OpenAssetsFile(targetPath);
        var openReferrer = service.OpenAssetsFile(referrerPath);

        openReferrer.Instance.file.Metadata.Externals.Add(new AssetsFileExternal
        {
            VirtualAssetPathName = string.Empty,
            Guid = new GUID128(),
            Type = AssetsFileExternalType.Normal,
            PathName = Path.GetFileName(targetPath)
        });

        Assert.True(service.TryResolveExternalDocument(openReferrer, 1, out var resolved));
        Assert.Same(openTarget, resolved);
        Assert.True(openTarget.Instance.file.Reader.BaseStream.CanRead);

        var field = service.GetAssetBaseField(openTarget, 2);
        Assert.NotNull(field);
        Assert.Equal("SaladConfig", field!["m_Name"].AsString);
    }

    [Fact]
    public void BuiltInApkAlignAndSignV2_ProducesValidReadableV2SignedApk()
    {
        string rawApk = Path.Combine(_tempDir, "raw.apk");
        string alignedApk = Path.Combine(_tempDir, "aligned.apk");
        string signedApk = Path.Combine(_tempDir, "signed.apk");

        using (var zip = System.IO.Compression.ZipFile.Open(rawApk, System.IO.Compression.ZipArchiveMode.Create))
        {
            var e1 = zip.CreateEntry("a.txt", System.IO.Compression.CompressionLevel.NoCompression);
            using (var s = e1.Open()) s.Write("hi"u8);

            var e2 = zip.CreateEntry("resources.arsc", System.IO.Compression.CompressionLevel.NoCompression);
            using (var s = e2.Open()) s.Write(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });

            var e3 = zip.CreateEntry("lib/arm64-v8a/libtest.so", System.IO.Compression.CompressionLevel.NoCompression);
            using (var s = e3.Open()) s.Write(new byte[128]);
        }

        ApkSignerService.AlignApk(rawApk, alignedApk);
        ApkSignerService.SignApkV2(alignedApk, signedApk);

        Assert.True(ApkSignerService.HasV2Signature(signedApk));

        // Verify the resulting APK is still a completely valid ZIP with all entries intact
        using (var checkZip = System.IO.Compression.ZipFile.OpenRead(signedApk))
        {
            Assert.Equal(3, checkZip.Entries.Count);
            Assert.NotNull(checkZip.GetEntry("resources.arsc"));
            Assert.NotNull(checkZip.GetEntry("lib/arm64-v8a/libtest.so"));
        }

        // Verify 4-byte alignment on resources.arsc and 4096-byte alignment on *.so
        using var fs = File.OpenRead(signedApk);
        var buf = new byte[fs.Length];
        fs.ReadExactly(buf);
        AssertEntryDataAligned(buf, "resources.arsc", 4);
        AssertEntryDataAligned(buf, "lib/arm64-v8a/libtest.so", 4096);
    }

    private static void AssertEntryDataAligned(byte[] zipBytes, string entryName, int alignment)
    {
        byte[] nameBytes = Encoding.UTF8.GetBytes(entryName);
        for (int i = 0; i + 30 + nameBytes.Length <= zipBytes.Length; i++)
        {
            if (zipBytes[i] == 0x50 && zipBytes[i + 1] == 0x4B && zipBytes[i + 2] == 0x03 && zipBytes[i + 3] == 0x04)
            {
                int nameLen = BitConverter.ToUInt16(zipBytes, i + 26);
                int extraLen = BitConverter.ToUInt16(zipBytes, i + 28);
                if (nameLen == nameBytes.Length && zipBytes.AsSpan(i + 30, nameLen).SequenceEqual(nameBytes))
                {
                    int dataOffset = i + 30 + nameLen + extraLen;
                    Assert.Equal(0, dataOffset % alignment);
                    return;
                }
            }
        }
        Assert.Fail($"Entry '{entryName}' not found in ZIP.");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { /* ignore */ }
        }
    }
}
