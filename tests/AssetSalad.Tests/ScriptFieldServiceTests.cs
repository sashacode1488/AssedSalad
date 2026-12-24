using System.Text;
using AssetSalad.Core.Services;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace AssetSalad.Tests;

public sealed class ScriptFieldServiceTests : IDisposable
{
    private readonly string _tempDir;

    public ScriptFieldServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "ScriptFieldTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private static string CreateMonoProjectAssets(string root)
    {
        string dataDir = Path.Combine(root, "Game_Data");
        string managedDir = Path.Combine(dataDir, "Managed");
        Directory.CreateDirectory(managedDir);
        // Marker DLL so Managed directory is recognized as containing managed assemblies.
        File.WriteAllBytes(Path.Combine(managedDir, "Assembly-CSharp.dll"), new byte[] { 0x4D, 0x5A });
        return BuildMonoAssetsFile(Path.Combine(dataDir, "level0.assets"));
    }

    private static string CreateIl2CppProjectAssets(string root)
    {
        string dataDir = Path.Combine(root, "Game_Data");
        string metaDir = Path.Combine(dataDir, "il2cpp_data", "Metadata");
        Directory.CreateDirectory(metaDir);
        File.WriteAllBytes(Path.Combine(metaDir, "global-metadata.dat"), new byte[] { 0xAF, 0x1B, 0xB1, 0xFA });
        File.WriteAllBytes(Path.Combine(root, "GameAssembly.dll"), new byte[] { 0x4D, 0x5A });
        Directory.CreateDirectory(Path.Combine(dataDir, "Managed"));
        return BuildMonoAssetsFile(Path.Combine(dataDir, "level0.assets"));
    }

    private static string BuildMonoAssetsFile(string path)
    {
        var file = new AssetsFile
        {
            Header = new AssetsFileHeader { Version = 22, Endianness = false },
            Metadata = new AssetsFileMetadata
            {
                UnityVersion = "2022.3.10f1",
                TargetPlatform = 19,
                TypeTreeEnabled = true,
                TypeTreeTypes = new List<TypeTreeType>(),
                AssetInfos = new List<AssetFileInfo>(),
                ScriptTypes = new List<AssetPPtr>
                {
                    new AssetPPtr { FileId = 0, PathId = 50 }
                },
                Externals = new List<AssetsFileExternal>(),
                RefTypes = new List<TypeTreeType>(),
                UserInformation = string.Empty
            }
        };

        file.Metadata.TypeTreeTypes.Add(BuildMonoScriptTypeTree());     // index 0
        file.Metadata.TypeTreeTypes.Add(BuildMonoBehaviourTypeTree());  // index 1
        file.Metadata.TypeTreeTypes.Add(BuildGameObjectTypeTree());     // index 2

        // PathId 50: MonoScript (PlayerController)
        AddAsset(file, pathId: 50, classId: (int)AssetClassID.MonoScript, typeIndex: 0, scriptTypeIndex: 0,
            BuildMonoScriptPayload("PlayerController", "Assembly-CSharp.dll"));

        // PathId 1: GameObject ("Player") with MonoBehaviour component 200
        AddAsset(file, pathId: 1, classId: (int)AssetClassID.GameObject, typeIndex: 2, scriptTypeIndex: ushort.MaxValue,
            BuildGameObjectPayload("Player", 200));

        // PathId 2: GameObject ("TargetCube") without components
        AddAsset(file, pathId: 2, classId: (int)AssetClassID.GameObject, typeIndex: 2, scriptTypeIndex: ushort.MaxValue,
            BuildGameObjectPayload("TargetCube"));

        // PathId 200: MonoBehaviour with PPtr fields
        AddAsset(file, pathId: 200, classId: (int)AssetClassID.MonoBehaviour, typeIndex: 1, scriptTypeIndex: 0,
            BuildMonoBehaviourPayload());

        using (var fs = File.Create(path))
        using (var writer = new AssetsFileWriter(fs))
        {
            file.Write(writer, 0);
        }
        return path;
    }

    private static void AddAsset(AssetsFile file, long pathId, int classId, int typeIndex, ushort scriptTypeIndex, byte[] payload)
    {
        var info = new AssetFileInfo
        {
            PathId = pathId,
            TypeIdOrIndex = typeIndex,
            TypeId = classId,
            ScriptTypeIndex = scriptTypeIndex
        };
        info.SetNewData(payload);
        file.Metadata.AssetInfos.Add(info);
    }

    private static byte[] BuildMonoScriptPayload(string className, string assemblyName)
    {
        using var ms = new MemoryStream();
        using var w = new AssetsFileWriter(ms);
        WriteString(w, className);       // m_Name
        w.Write(0);                      // m_ExecutionOrder? keep minimal TypeTree matching below
        w.Align();
        WriteString(w, className);       // m_ClassName
        WriteString(w, "");              // m_Namespace
        WriteString(w, assemblyName);    // m_AssemblyName
        return ms.ToArray();
    }

    private static TypeTreeType BuildMonoScriptTypeTree()
    {
        var sb = new StringTableBuilder();
        var nodes = new List<TypeTreeNode>
        {
            Node(0, "MonoScript", "Base", sb, -1),
            Node(1, "string", "m_Name", sb, -1, metaFlags: 0x4000),
            Node(2, "Array", "Array", sb, -1, TypeTreeNodeFlags.Array, 0x4000),
            Node(3, "int", "size", sb, 4),
            Node(3, "char", "data", sb, 1),
            Node(1, "int", "m_ExecutionOrder", sb, 4),
            Node(1, "string", "m_ClassName", sb, -1, metaFlags: 0x4000),
            Node(2, "Array", "Array", sb, -1, TypeTreeNodeFlags.Array, 0x4000),
            Node(3, "int", "size", sb, 4),
            Node(3, "char", "data", sb, 1),
            Node(1, "string", "m_Namespace", sb, -1, metaFlags: 0x4000),
            Node(2, "Array", "Array", sb, -1, TypeTreeNodeFlags.Array, 0x4000),
            Node(3, "int", "size", sb, 4),
            Node(3, "char", "data", sb, 1),
            Node(1, "string", "m_AssemblyName", sb, -1, metaFlags: 0x4000),
            Node(2, "Array", "Array", sb, -1, TypeTreeNodeFlags.Array, 0x4000),
            Node(3, "int", "size", sb, 4),
            Node(3, "char", "data", sb, 1)
        };
        return MakeTypeTree(115, 0, nodes, sb);
    }

    private static TypeTreeType BuildGameObjectTypeTree()
    {
        var sb = new StringTableBuilder();
        var nodes = new List<TypeTreeNode>
        {
            Node(0, "GameObject", "Base", sb, -1),
            Node(1, "vector", "m_Component", sb, -1),
            Node(2, "Array", "Array", sb, -1, TypeTreeNodeFlags.Array),
            Node(3, "int", "size", sb, 4),
            Node(3, "ComponentPair", "data", sb, -1),
            Node(4, "PPtr<Component>", "component", sb, -1),
            Node(5, "int", "m_FileID", sb, 4),
            Node(5, "SInt64", "m_PathID", sb, 8),
            Node(1, "string", "m_Name", sb, -1, metaFlags: 0x4000),
            Node(2, "Array", "Array", sb, -1, TypeTreeNodeFlags.Array, 0x4000),
            Node(3, "int", "size", sb, 4),
            Node(3, "char", "data", sb, 1)
        };
        return MakeTypeTree(1, 0, nodes, sb);
    }

    private static byte[] BuildGameObjectPayload(string name, long componentPathId = 0)
    {
        using var ms = new MemoryStream();
        using var w = new AssetsFileWriter(ms);
        if (componentPathId != 0)
        {
            w.Write(1);
            WritePPtr(w, 0, componentPathId);
        }
        else
        {
            w.Write(0);
        }
        WriteString(w, name);
        return ms.ToArray();
    }

    private static void AddPPtrNodes(List<TypeTreeNode> nodes, StringTableBuilder sb, byte level, string ptrType, string fieldName)
    {
        nodes.Add(Node(level, ptrType, fieldName, sb, -1));
        nodes.Add(Node((byte)(level + 1), "int", "m_FileID", sb, 4));
        nodes.Add(Node((byte)(level + 1), "SInt64", "m_PathID", sb, 8));
    }

    private static void AddStringNodes(List<TypeTreeNode> nodes, StringTableBuilder sb, byte level, string name)
    {
        nodes.Add(Node(level, "string", name, sb, -1, metaFlags: 0x4000));
        nodes.Add(Node((byte)(level + 1), "Array", "Array", sb, -1, TypeTreeNodeFlags.Array, 0x4000));
        nodes.Add(Node((byte)(level + 2), "int", "size", sb, 4));
        nodes.Add(Node((byte)(level + 2), "char", "data", sb, 1));
    }

    private static TypeTreeType BuildMonoBehaviourTypeTree()
    {
        var sb = new StringTableBuilder();
        var nodes = new List<TypeTreeNode>
        {
            Node(0, "MonoBehaviour", "Base", sb, -1),
            Node(1, "UInt8", "m_Enabled", sb, 1, metaFlags: 0x4000),
            Node(1, "string", "m_Name", sb, -1, metaFlags: 0x4000)
        };
        // Reorder to m_GameObject, m_Enabled, m_Script, m_Name like Unity
        nodes.Clear();
        nodes.Add(Node(0, "MonoBehaviour", "Base", sb, -1));
        AddPPtrNodes(nodes, sb, 1, "PPtr<GameObject>", "m_GameObject");
        nodes.Add(Node(1, "UInt8", "m_Enabled", sb, 1, metaFlags: 0x4000));
        AddPPtrNodes(nodes, sb, 1, "PPtr<MonoScript>", "m_Script");
        AddStringNodes(nodes, sb, 1, "m_Name");

        AddPPtrNodes(nodes, sb, 1, "PPtr<GameObject>", "targetObject");
        nodes.Add(Node(1, "float", "speed", sb, 4));
        nodes.Add(Node(1, "vector", "targetList", sb, -1));
        nodes.Add(Node(2, "Array", "Array", sb, -1, TypeTreeNodeFlags.Array, 0x4000));
        nodes.Add(Node(3, "int", "size", sb, 4));
        nodes.Add(Node(3, "PPtr<GameObject>", "data", sb, -1));
        nodes.Add(Node(4, "int", "m_FileID", sb, 4));
        nodes.Add(Node(4, "SInt64", "m_PathID", sb, 8));

        return MakeTypeTree(114, 0, nodes, sb);
    }

    private static byte[] BuildMonoBehaviourPayload()
    {
        using var ms = new MemoryStream();
        using var w = new AssetsFileWriter(ms);
        WritePPtr(w, 0, 1);          // m_GameObject
        w.Write((byte)1);            // m_Enabled
        w.Align();
        WritePPtr(w, 0, 50);         // m_Script
        WriteString(w, string.Empty);// m_Name
        WritePPtr(w, 0, 0);          // targetObject (initially None)
        w.Write(5.5f);               // speed
        w.Write(2);                  // targetList.size
        WritePPtr(w, 0, 0);          // [0] None
        WritePPtr(w, 0, 1);          // [1] Player GameObject
        return ms.ToArray();
    }

    private static void WritePPtr(AssetsFileWriter w, int fileId, long pathId)
    {
        w.Write(fileId);
        w.Write(pathId);
    }

    private static void WriteString(AssetsFileWriter w, string value)
    {
        w.WriteCountStringInt32(value);
        w.Align();
    }

    private static TypeTreeType MakeTypeTree(int typeId, ushort scriptIndex, List<TypeTreeNode> nodes, StringTableBuilder sb)
        => new()
        {
            TypeId = typeId,
            ScriptTypeIndex = scriptIndex,
            TypeHash = new Hash128(new byte[16]),
            ScriptIdHash = new Hash128(new byte[16]),
            ExtTypeHash = new Hash128(new byte[16]),
            TypeDependencies = Array.Empty<int>(),
            TypeBlob = new TypeTreeBlob(),
            Nodes = nodes,
            StringBufferBytes = sb.ToArray()
        };

    private static TypeTreeNode Node(
        byte level, string typeName, string fieldName, StringTableBuilder sb,
        int byteSize, TypeTreeNodeFlags flags = TypeTreeNodeFlags.None, uint metaFlags = 0)
        => new()
        {
            Version = 1,
            Level = level,
            TypeFlags = flags,
            TypeStrOffset = sb.Add(typeName),
            NameStrOffset = sb.Add(fieldName),
            ByteSize = byteSize,
            MetaFlags = metaFlags
        };

    private sealed class StringTableBuilder
    {
        private readonly MemoryStream _ms = new();
        private readonly Dictionary<string, uint> _offsets = new(StringComparer.Ordinal);

        public uint Add(string value)
        {
            if (_offsets.TryGetValue(value, out uint existing)) return existing;
            uint offset = (uint)_ms.Position;
            byte[] utf8 = Encoding.UTF8.GetBytes(value);
            _ms.Write(utf8, 0, utf8.Length);
            _ms.WriteByte(0);
            _offsets[value] = offset;
            return offset;
        }

        public byte[] ToArray() => _ms.ToArray();
    }

    [Fact]
    public void GetGameObjectComponents_FindsMonoBehaviourWithMetadata()
    {
        string root = Path.Combine(_tempDir, "MonoComponents");
        string path = CreateMonoProjectAssets(root);
        using var service = new AssetsFileService();
        var doc = service.OpenAssetsFile(path);

        var comps = ScriptFieldService.GetGameObjectComponents(service, doc, 1);
        Assert.Single(comps);
        Assert.Equal("MonoBehaviour", comps[0].TypeName);
        Assert.Equal(200L, comps[0].PathId);
        Assert.False(comps[0].IsUnresolved);
        Assert.Equal("PlayerController", comps[0].ScriptMetadata?.ClassName);
        Assert.True(comps[0].IsEnabled);
    }

    [Fact]
    public void MonoProject_ReadsCustomScriptFieldsAndMetadata()
    {
        string root = Path.Combine(_tempDir, "MonoGame");
        string path = CreateMonoProjectAssets(root);
        using var service = new AssetsFileService();
        var doc = service.OpenAssetsFile(path);

        Assert.True(MonoScriptDecompilerService.TryReadMonoScriptMetadata(
            service, doc, 200, "MonoBehaviour", out var meta, out _));
        Assert.Equal("PlayerController", meta!.ClassName);
        Assert.True(meta.IsEnabled);

        var status = ScriptFieldService.GetScriptBackendStatus(service, doc, meta);
        Assert.Equal(ScriptBackendKind.Mono, status.Kind);
        Assert.True(status.CanEditReferences);

        var fields = ScriptFieldService.ReadScriptFields(service, doc, 200, ensureMonoSchema: true);
        Assert.Equal(3, fields.Count);
        Assert.DoesNotContain(fields, f => f.FieldName is "m_Script" or "m_GameObject");

        var targetField = fields.Single(f => f.FieldName == "targetObject");
        Assert.True(targetField.IsPPtr);
        Assert.Equal("GameObject", targetField.ExpectedTypeName);
        Assert.Equal("None", targetField.ValueText);

        var listField = fields.Single(f => f.FieldName == "targetList");
        Assert.Equal(2, listField.Children.Count(c => c.IsPPtr));
        Assert.Equal("Player", listField.Children.Last(f => f.IsPPtr).ValueText);

        Assert.Contains("speed", MonoScriptDecompilerService.FormatMonoBehaviourFieldsSummary(service, doc, 200));
    }

    [Fact]
    public void MonoProject_AssignClearAndPersistPPtrReferences()
    {
        string root = Path.Combine(_tempDir, "MonoGame");
        string path = CreateMonoProjectAssets(root);
        using var service = new AssetsFileService();
        var doc = service.OpenAssetsFile(path);

        var fields = ScriptFieldService.ReadScriptFields(service, doc, 200, ensureMonoSchema: true);
        var target = fields.Single(f => f.FieldName == "targetObject");

        Assert.True(ScriptFieldService.TryAssignScriptPPtrReference(
            service, doc, 200, target.PathIndices, doc, 1, out string? err), err);
        Assert.True(doc.IsDirty);

        var updated = ScriptFieldService.ReadScriptFields(service, doc, 200, ensureMonoSchema: true)
            .Single(f => f.FieldName == "targetObject");
        Assert.Equal(1L, updated.Reference!.TargetPathId);
        Assert.Equal("Player", updated.Reference.TargetName);

        // Array element PPtr assignment (index 0)
        var arr = updatedList(service, doc);
        var firstElem = arr.Children.First(c => c.IsPPtr);
        Assert.True(ScriptFieldService.TryAssignScriptPPtrReference(
            service, doc, 200, firstElem.PathIndices, doc, 1, out err), err);

        // Built-in m_Script must be rejected
        var rootField = service.GetAssetBaseField(doc, 200)!;
        int scriptIdx = rootField.Children.FindIndex(c => c.FieldName == "m_Script");
        Assert.True(scriptIdx >= 0);
        Assert.False(ScriptFieldService.TryAssignScriptPPtrReference(
            service, doc, 200, new[] { scriptIdx }, doc, 1, out _));

        service.SaveDocument(doc);
        Assert.False(doc.IsDirty);
        service.CloseDocument(doc);

        using var verify = new AssetsFileService();
        var reloaded = verify.OpenAssetsFile(path);
        var reloadedMb = verify.GetAssetBaseField(reloaded, 200)!;
        Assert.Equal(0, reloadedMb["targetObject"]["m_FileID"].AsInt);
        Assert.Equal(1L, reloadedMb["targetObject"]["m_PathID"].AsLong);
        Assert.Equal(1L, reloadedMb["targetList"]["Array"].Children[0]["m_PathID"].AsLong);
        Assert.Equal(1L, reloadedMb["targetList"]["Array"].Children[1]["m_PathID"].AsLong);
        Assert.Equal(5.5f, reloadedMb["speed"].AsFloat);

        // Clear back to None
        var rf2 = verify.GetAssetBaseField(reloaded, 200)!;
        int targetIdx = rf2.Children.FindIndex(c => c.FieldName == "targetObject");
        Assert.True(ScriptFieldService.TryAssignScriptPPtrReference(
            verify, reloaded, 200, new[] { targetIdx }, null, 0, out _));
        var afterClear = verify.GetAssetBaseField(reloaded, 200)!;
        Assert.Equal(0L, afterClear["targetObject"]["m_PathID"].AsLong);
    }

    private static ScriptFieldEntry updatedList(AssetsFileService service, AssetSalad.Core.Models.OpenAssetsDocument doc)
        => ScriptFieldService.ReadScriptFields(service, doc, 200, true).Single(f => f.FieldName == "targetList");

    [Fact]
    public void MonoProject_CrossFileAssignmentUsesExternalFileId()
    {
        string root = Path.Combine(_tempDir, "MonoCrossFile");
        string path = CreateMonoProjectAssets(root);
        string targetPath = Path.Combine(Path.GetDirectoryName(path)!, "sharedassets0.assets");

        // Write a second assets file with GameObject PathId 500
        var targetFile = new AssetsFile
        {
            Header = new AssetsFileHeader { Version = 22, Endianness = false },
            Metadata = new AssetsFileMetadata
            {
                UnityVersion = "2022.3.10f1",
                TargetPlatform = 19,
                TypeTreeEnabled = true,
                TypeTreeTypes = new List<TypeTreeType> { BuildGameObjectTypeTree() },
                AssetInfos = new List<AssetFileInfo>(),
                ScriptTypes = new List<AssetPPtr>(),
                Externals = new List<AssetsFileExternal>(),
                RefTypes = new List<TypeTreeType>(),
                UserInformation = string.Empty
            }
        };
        var goInfo = new AssetFileInfo
        {
            PathId = 500,
            TypeId = (int)AssetClassID.GameObject,
            TypeIdOrIndex = 0,
            ScriptTypeIndex = ushort.MaxValue
        };
        goInfo.SetNewData(BuildGameObjectPayload("CrossTarget"));
        targetFile.Metadata.AssetInfos.Add(goInfo);
        using (var fs = File.Create(targetPath))
        using (var writer = new AssetsFileWriter(fs))
            targetFile.Write(writer, 0);

        using var service = new AssetsFileService();
        var doc = service.OpenAssetsFile(path);
        var targetDoc = service.OpenAssetsFile(targetPath);

        var targetField = ScriptFieldService.ReadScriptFields(service, doc, 200, true)
            .Single(f => f.FieldName == "targetObject");

        Assert.True(ScriptFieldService.TryAssignScriptPPtrReference(
            service, doc, 200, targetField.PathIndices, targetDoc, 500, out string? err), err);

        var mb = service.GetAssetBaseField(doc, 200)!;
        int fileId = mb["targetObject"]["m_FileID"].AsInt;
        Assert.True(fileId > 0);
        Assert.Equal(500L, mb["targetObject"]["m_PathID"].AsLong);

        var desc = ScriptFieldService.DescribePPtr(service, doc, fileId, 500);
        Assert.Equal("CrossTarget", desc.TargetName);
        Assert.Same(targetDoc, desc.TargetDoc);
    }

    [Fact]
    public void Il2CppProject_RejectsScriptReferenceAssignmentEvenWithManagedFolder()
    {
        string root = Path.Combine(_tempDir, "Il2CppGame");
        string path = CreateIl2CppProjectAssets(root);
        using var service = new AssetsFileService();
        var doc = service.OpenAssetsFile(path);

        var status = ScriptFieldService.GetScriptBackendStatus(service, doc, null);
        Assert.Equal(ScriptBackendKind.IL2Cpp, status.Kind);
        Assert.False(status.CanEditReferences);

        var target = ScriptFieldService.ReadScriptFields(service, doc, 200, ensureMonoSchema: false)
            .Single(f => f.FieldName == "targetObject");

        Assert.False(ScriptFieldService.TryAssignScriptPPtrReference(
            service, doc, 200, target.PathIndices, doc, 1, out string? error));
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.False(doc.IsDirty);
        Assert.Equal(0L, service.GetAssetBaseField(doc, 200)!["targetObject"]["m_PathID"].AsLong);
    }

    [Fact]
    public void AndroidIl2CppLayout_WithManagedMetadataFolderAndNoDlls_IsDetectedAsIl2Cpp()
    {
        string apkRoot = Path.Combine(_tempDir, "AndroidIl2CppApk");
        string dataDir = Path.Combine(apkRoot, "assets", "bin", "Data");
        string metaDir = Path.Combine(dataDir, "Managed", "Metadata");
        string resDir = Path.Combine(dataDir, "Managed", "Resources");
        Directory.CreateDirectory(metaDir);
        Directory.CreateDirectory(resDir);
        File.WriteAllBytes(Path.Combine(metaDir, "global-metadata.dat"), new byte[] { 0xAF, 0x1B, 0xB1, 0xFA });
        File.WriteAllBytes(Path.Combine(resDir, "mscorlib.dll-resources.dat"), new byte[] { 1, 2, 3 });
        string abiDir = Path.Combine(apkRoot, "lib", "arm64-v8a");
        Directory.CreateDirectory(abiDir);
        File.WriteAllBytes(Path.Combine(abiDir, "libil2cpp.so"), new byte[] { 0x7F, 0x45, 0x4C, 0x46 });

        string path = BuildMonoAssetsFile(Path.Combine(dataDir, "level3.assets"));

        Assert.True(Il2CppDecompilerService.TryFindIl2CppFiles(path, out var bin, out var meta));
        Assert.Equal(Path.Combine(abiDir, "libil2cpp.so"), bin);
        Assert.Equal(Path.Combine(metaDir, "global-metadata.dat"), meta);

        using var service = new AssetsFileService();
        var doc = service.OpenAssetsFile(path);
        var status = ScriptFieldService.GetScriptBackendStatus(service, doc, null);
        Assert.Equal(ScriptBackendKind.IL2Cpp, status.Kind);
        Assert.False(status.CanEditReferences);

        var target = ScriptFieldService.ReadScriptFields(service, doc, 200, false)
            .Single(f => f.FieldName == "targetObject");
        Assert.False(ScriptFieldService.TryAssignScriptPPtrReference(
            service, doc, 200, target.PathIndices, doc, 1, out _));
        Assert.False(doc.IsDirty);
    }

    [Fact]
    public void PartialAndroidIl2CppWithoutLibSo_StillDetectedAsIl2CppFromMetadata()
    {
        string dataDir = Path.Combine(_tempDir, "PartialAndroid", "assets", "bin", "Data");
        string metaDir = Path.Combine(dataDir, "Managed", "Metadata");
        Directory.CreateDirectory(metaDir);
        File.WriteAllBytes(Path.Combine(metaDir, "global-metadata.dat"), new byte[] { 0xAF, 0x1B });
        string path = BuildMonoAssetsFile(Path.Combine(dataDir, "level0.assets"));

        using var service = new AssetsFileService();
        var doc = service.OpenAssetsFile(path);
        var status = ScriptFieldService.GetScriptBackendStatus(service, doc, null);
        Assert.Equal(ScriptBackendKind.IL2Cpp, status.Kind);
        Assert.False(status.CanEditReferences);
    }

    [Fact]
    public void MonoProject_TrailingFieldsMissingFromSavedAsset_ReadsWithDefaultsAndMarker()
    {
        string root = Path.Combine(_tempDir, "TrailingFields");
        string dataDir = Path.Combine(root, "Game_Data");
        Directory.CreateDirectory(dataDir);
        string path = Path.Combine(dataDir, "level0.assets");

        var file = new AssetsFile
        {
            Header = new AssetsFileHeader { Version = 22, Endianness = false },
            Metadata = new AssetsFileMetadata
            {
                UnityVersion = "2018.2.5f1",
                TargetPlatform = 19,
                TypeTreeEnabled = true,
                TypeTreeTypes = new List<TypeTreeType>(),
                AssetInfos = new List<AssetFileInfo>(),
                ScriptTypes = new List<AssetPPtr>(),
                Externals = new List<AssetsFileExternal>(),
                RefTypes = new List<TypeTreeType>(),
                UserInformation = string.Empty
            }
        };

        file.Metadata.TypeTreeTypes.Add(BuildTrailingTestTypeTree());
        AddAsset(file, pathId: 300, classId: (int)AssetClassID.MonoBehaviour, typeIndex: 0,
            scriptTypeIndex: 0, BuildTrailingTestMonoBehaviourPayload());

        using (var fs = File.Create(path))
        using (var writer = new AssetsFileWriter(fs))
            file.Write(writer, 0);

        using var service = new AssetsFileService();
        var doc = service.OpenAssetsFile(path);

        // Asset bytes stop after "speed"; "label" and "flag" declared in the schema are missing.
        var rootField = service.GetAssetBaseField(doc, 300, out int missingTrailingFields);
        Assert.NotNull(rootField);
        Assert.Equal(2, missingTrailingFields);

        var fields = ScriptFieldService.ReadScriptFields(
            service, doc, 300, ensureMonoSchema: false, out int missingFromFields);
        Assert.Equal(2, missingFromFields);
        Assert.Equal(new[] { "hp", "speed", "label", "flag" }, fields.Select(f => f.FieldName).ToArray());

        Assert.Equal("42", fields.Single(f => f.FieldName == "hp").ValueText);
        Assert.Equal(3.5f.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture),
            fields.Single(f => f.FieldName == "speed").ValueText);
        var label = fields.Single(f => f.FieldName == "label");
        Assert.Equal("\"\"", label.ValueText);
        Assert.True(label.IsNotStoredInAsset);
        var flag = fields.Single(f => f.FieldName == "flag");
        Assert.Equal("false", flag.ValueText);
        Assert.True(flag.IsNotStoredInAsset);
        Assert.False(fields.Single(f => f.FieldName == "hp").IsNotStoredInAsset);
        Assert.False(fields.Single(f => f.FieldName == "speed").IsNotStoredInAsset);

        // Existing summary helper also survives the shorter payload.
        string summary = MonoScriptDecompilerService.FormatMonoBehaviourFieldsSummary(service, doc, 300);
        Assert.Contains("hp", summary);
    }

    private static TypeTreeType BuildTrailingTestTypeTree()
    {
        var sb = new StringTableBuilder();
        var nodes = new List<TypeTreeNode>
        {
            Node(0, "MonoBehaviour", "Base", sb, -1)
        };
        AddPPtrNodes(nodes, sb, 1, "PPtr<GameObject>", "m_GameObject");
        nodes.Add(Node(1, "UInt8", "m_Enabled", sb, 1, metaFlags: 0x4000));
        AddPPtrNodes(nodes, sb, 1, "PPtr<MonoScript>", "m_Script");
        AddStringNodes(nodes, sb, 1, "m_Name");
        nodes.Add(Node(1, "int", "hp", sb, 4));
        nodes.Add(Node(1, "float", "speed", sb, 4));
        AddStringNodes(nodes, sb, 1, "label");
        nodes.Add(Node(1, "bool", "flag", sb, 1));
        return MakeTypeTree(114, 0, nodes, sb);
    }

    private static byte[] BuildTrailingTestMonoBehaviourPayload()
    {
        using var ms = new MemoryStream();
        using var w = new AssetsFileWriter(ms);
        WritePPtr(w, 0, 0);
        w.Write((byte)1);
        w.Align();
        WritePPtr(w, 0, 0);
        WriteString(w, string.Empty);
        w.Write(42);
        w.Write(3.5f);
        return ms.ToArray();
    }

    [Fact]
    public void ProjectWithoutManaged_RejectsScriptReferenceAssignment()
    {
        string plainDir = Path.Combine(_tempDir, "PlainAssets");
        Directory.CreateDirectory(plainDir);
        string path = BuildMonoAssetsFile(Path.Combine(plainDir, "bundle.assets"));

        using var service = new AssetsFileService();
        var doc = service.OpenAssetsFile(path);
        var status = ScriptFieldService.GetScriptBackendStatus(service, doc, null);
        Assert.Equal(ScriptBackendKind.Unknown, status.Kind);
        Assert.False(status.CanEditReferences);

        var target = ScriptFieldService.ReadScriptFields(service, doc, 200, false)
            .Single(f => f.FieldName == "targetObject");
        Assert.False(ScriptFieldService.TryAssignScriptPPtrReference(
            service, doc, 200, target.PathIndices, doc, 1, out string? error));
        Assert.False(doc.IsDirty);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void ResolveGameObjectForExpectedType_PicksGameObjectOrComponent()
    {
        string root = Path.Combine(_tempDir, "MonoResolve");
        string path = CreateMonoProjectAssets(root);
        using var service = new AssetsFileService();
        var doc = service.OpenAssetsFile(path);

        Assert.True(ScriptFieldService.ResolveGameObjectForExpectedType(
            service, doc, 1, "GameObject", out var doc1, out long id1, out string? err1), err1);
        Assert.Same(doc, doc1);
        Assert.Equal(1L, id1);

        Assert.True(ScriptFieldService.ResolveGameObjectForExpectedType(
            service, doc, 1, "Object", out _, out long id2, out _), "Object expected type failed");
        Assert.Equal(1L, id2);

        // Custom script field must resolve to the component PathId (200), not GameObject PathId (1).
        Assert.True(ScriptFieldService.ResolveGameObjectForExpectedType(
            service, doc, 1, "PlayerController", out var compDoc, out long compId, out string? compErr), compErr);
        Assert.Same(doc, compDoc);
        Assert.Equal(200L, compId);

        Assert.True(ScriptFieldService.ResolveGameObjectForExpectedType(
            service, doc, 1, "MonoBehaviour", out _, out long mbId, out _));
        Assert.Equal(200L, mbId);

        // Missing component returns clear error and leaves outputs safe.
        Assert.False(ScriptFieldService.ResolveGameObjectForExpectedType(
            service, doc, 1, "Camera", out _, out _, out string? missingErr));
        Assert.False(string.IsNullOrWhiteSpace(missingErr));
    }

    [Fact]
    public void BuildReferenceCandidates_FiltersSceneAndAssetListsByExpectedType()
    {
        string root = Path.Combine(_tempDir, "MonoCandidates");
        string path = CreateMonoProjectAssets(root);
        using var service = new AssetsFileService();
        var doc = service.OpenAssetsFile(path);

        var sceneObjects = new List<SceneRenderObject>
        {
            new SceneRenderObject { SourceDoc = doc, GameObjectPathId = 1, TransformPathId = 9, Name = "Player" }
        };

        var sceneCands = ScriptFieldService.BuildReferenceCandidates(
            service, sceneObjects, new[] { doc }, "GameObject", ScriptCandidateSource.SceneGameObjects, true);
        Assert.Single(sceneCands);
        Assert.Equal("GameObject", sceneCands[0].Kind);
        Assert.Equal(1L, sceneCands[0].PathId);

        var goCands = ScriptFieldService.BuildReferenceCandidates(
            service, sceneObjects, new[] { doc }, "GameObject", ScriptCandidateSource.Assets, true);
        Assert.Equal(2, goCands.Count);
        Assert.Contains(goCands, c => c.PathId == 1L);
        Assert.Contains(goCands, c => c.PathId == 2L);

        var scriptCands = ScriptFieldService.BuildReferenceCandidates(
            service, sceneObjects, new[] { doc }, "PlayerController", ScriptCandidateSource.Assets, true);
        Assert.Single(scriptCands);
        Assert.Equal(200L, scriptCands[0].PathId);
        Assert.Equal("Asset", scriptCands[0].Kind);
    }

    [Fact]
    public void ExtractAndCompatibilityRules_HandleMonoCecilDollarTypes()
    {
        Assert.Equal("GameObject", ScriptFieldService.ExtractPPtrTargetType("PPtr<$GameObject>"));
        Assert.Equal("GameObject", ScriptFieldService.ExtractPPtrTargetType("PPtr<GameObject>"));
        Assert.Equal("PlayerHealth", ScriptFieldService.ExtractPPtrTargetType("PPtr<$PlayerHealth>"));

        Assert.True(ScriptFieldService.IsComponentTypeCompatible("MonoBehaviour", "Game.PlayerHealth", "PlayerHealth"));
        Assert.False(ScriptFieldService.IsComponentTypeCompatible("MonoBehaviour", "Game.EnemyHealth", "PlayerHealth"));
        Assert.True(ScriptFieldService.IsComponentTypeCompatible("MonoBehaviour", "Game.PlayerHealth", "MonoBehaviour"));
        Assert.True(ScriptFieldService.IsAssetTypeCompatible("Transform", null, "Transform"));
        Assert.False(ScriptFieldService.IsAssetTypeCompatible("Texture2D", null, "GameObject"));
    }
}
