using System.Text;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace AssetSalad.Tests;

internal static class SyntheticAssetsBuilder
{
    public static string CreateSampleAssetsFile(string directory)
    {
        string path = Path.Combine(directory, $"sample_{Guid.NewGuid():N}.assets");

        var file = new AssetsFile();
        file.Header = new AssetsFileHeader
        {
            Version = 22,
            Endianness = false
        };
        file.Metadata = new AssetsFileMetadata
        {
            UnityVersion = "2022.3.10f1",
            TargetPlatform = 19, // StandaloneWindows64
            TypeTreeEnabled = true,
            TypeTreeTypes = new List<TypeTreeType>(),
            AssetInfos = new List<AssetFileInfo>(),
            ScriptTypes = new List<AssetPPtr>(),
            Externals = new List<AssetsFileExternal>(),
            RefTypes = new List<TypeTreeType>(),
            UserInformation = string.Empty
        };

        // 1. Add TextAsset (ClassID 49) TypeTree
        var textAssetType = BuildTextAssetTypeTree();
        file.Metadata.TypeTreeTypes.Add(textAssetType);

        // 2. Add custom PlayerSettings-like MonoBehaviour/GameObject-style TypeTree (ClassID 1 = GameObject for simplicity)
        var configType = BuildSampleConfigTypeTree();
        file.Metadata.TypeTreeTypes.Add(configType);

        // Build TextAsset binary payload
        byte[] textBytes = BuildTextAssetPayload("hello_salad", "Hello from AssetSalad!");
        var textInfo = new AssetFileInfo
        {
            PathId = 1,
            TypeIdOrIndex = 0,
            TypeId = (int)AssetClassID.TextAsset,
            ScriptTypeIndex = ushort.MaxValue
        };
        textInfo.SetNewData(textBytes);
        file.Metadata.AssetInfos.Add(textInfo);

        // Build SampleConfig binary payload
        byte[] configBytes = BuildSampleConfigPayload("SaladConfig", isActive: true, level: 7, speed: 12.5f);
        var configInfo = new AssetFileInfo
        {
            PathId = 2,
            TypeIdOrIndex = 1,
            TypeId = (int)AssetClassID.GameObject,
            ScriptTypeIndex = ushort.MaxValue
        };
        configInfo.SetNewData(configBytes);
        file.Metadata.AssetInfos.Add(configInfo);

        using (var fs = File.Create(path))
        using (var writer = new AssetsFileWriter(fs))
        {
            file.Write(writer, 0);
        }

        return path;
    }

    private static TypeTreeType BuildTextAssetTypeTree()
    {
        var sb = new StringTableBuilder();
        var nodes = new List<TypeTreeNode>
        {
            MakeNode(0, "TextAsset", "Base", sb, byteSize: -1, metaFlags: 0),
            MakeNode(1, "string", "m_Name", sb, byteSize: -1, metaFlags: 0x4000),
            MakeNode(2, "Array", "Array", sb, byteSize: -1, TypeTreeNodeFlags.Array, metaFlags: 0x4000),
            MakeNode(3, "int", "size", sb, byteSize: 4),
            MakeNode(3, "char", "data", sb, byteSize: 1),
            MakeNode(1, "string", "m_Script", sb, byteSize: -1, metaFlags: 0x4000),
            MakeNode(2, "Array", "Array", sb, byteSize: -1, TypeTreeNodeFlags.Array, metaFlags: 0x4000),
            MakeNode(3, "int", "size", sb, byteSize: 4),
            MakeNode(3, "char", "data", sb, byteSize: 1)
        };

        return new TypeTreeType
        {
            TypeId = (int)AssetClassID.TextAsset,
            ScriptTypeIndex = ushort.MaxValue,
            TypeHash = new Hash128(new byte[16]),
            TypeDependencies = Array.Empty<int>(),
            TypeBlob = new TypeTreeBlob(),
            Nodes = nodes,
            StringBufferBytes = sb.ToArray()
        };
    }

    private static TypeTreeType BuildSampleConfigTypeTree()
    {
        var sb = new StringTableBuilder();
        var nodes = new List<TypeTreeNode>
        {
            MakeNode(0, "GameObject", "Base", sb, byteSize: -1),
            MakeNode(1, "string", "m_Name", sb, byteSize: -1, metaFlags: 0x4000),
            MakeNode(2, "Array", "Array", sb, byteSize: -1, TypeTreeNodeFlags.Array, metaFlags: 0x4000),
            MakeNode(3, "int", "size", sb, byteSize: 4),
            MakeNode(3, "char", "data", sb, byteSize: 1),
            MakeNode(1, "bool", "m_IsActive", sb, byteSize: 1, metaFlags: 0x4000),
            MakeNode(1, "int", "m_Layer", sb, byteSize: 4),
            MakeNode(1, "float", "m_Speed", sb, byteSize: 4)
        };

        return new TypeTreeType
        {
            TypeId = (int)AssetClassID.GameObject,
            ScriptTypeIndex = ushort.MaxValue,
            TypeHash = new Hash128(new byte[16]),
            TypeDependencies = Array.Empty<int>(),
            TypeBlob = new TypeTreeBlob(),
            Nodes = nodes,
            StringBufferBytes = sb.ToArray()
        };
    }

    private static TypeTreeNode MakeNode(
        byte level,
        string typeName,
        string fieldName,
        StringTableBuilder sb,
        int byteSize,
        TypeTreeNodeFlags flags = TypeTreeNodeFlags.None,
        uint metaFlags = 0)
    {
        return new TypeTreeNode
        {
            Version = 1,
            Level = level,
            TypeFlags = flags,
            TypeStrOffset = sb.Add(typeName),
            NameStrOffset = sb.Add(fieldName),
            ByteSize = byteSize,
            MetaFlags = metaFlags
        };
    }

    private static byte[] BuildTextAssetPayload(string name, string script)
    {
        using var ms = new MemoryStream();
        using var w = new AssetsFileWriter(ms);
        w.WriteCountStringInt32(name);
        w.Align();
        w.WriteCountStringInt32(script);
        w.Align();
        return ms.ToArray();
    }

    private static byte[] BuildSampleConfigPayload(string name, bool isActive, int level, float speed)
    {
        using var ms = new MemoryStream();
        using var w = new AssetsFileWriter(ms);
        w.WriteCountStringInt32(name);
        w.Align();
        w.Write(isActive);
        w.Align();
        w.Write(level);
        w.Write(speed);
        return ms.ToArray();
    }

    private sealed class StringTableBuilder
    {
        private readonly MemoryStream _ms = new();
        private readonly Dictionary<string, uint> _offsets = new(StringComparer.Ordinal);

        public uint Add(string value)
        {
            if (_offsets.TryGetValue(value, out uint existing))
                return existing;

            uint offset = (uint)_ms.Position;
            byte[] utf8 = Encoding.UTF8.GetBytes(value);
            _ms.Write(utf8, 0, utf8.Length);
            _ms.WriteByte(0);
            _offsets[value] = offset;
            return offset;
        }

        public byte[] ToArray() => _ms.ToArray();
    }
}
