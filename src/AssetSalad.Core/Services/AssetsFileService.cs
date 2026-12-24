using System.Globalization;
using System.Reflection;
using System.Text;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using AssetsTools.NET.Texture;
using AssetSalad.Core.Models;
using StbImageSharp;

namespace AssetSalad.Core.Services;

/// <summary>
/// Core service for loading, inspecting, live-editing, and saving Unity .assets files.
/// Designed so Unity3D bundle containers can be plugged into the same document model.
/// </summary>
public sealed class AssetsFileService : IDisposable
{
    private readonly object _managerLock = new();
    private readonly AssetsManager _manager = new();
    private readonly Dictionary<string, OpenAssetsDocument> _openDocs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, OpenAssetsDocument> _externalDocs = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<OpenAssetsDocument> _rootDocs = new();
    private string? _loadedManagedDir;
    private string? _loadedClassDbVersion;

    public object SyncRoot => _managerLock;

    public bool HasClassPackage
    {
        get
        {
            lock (_managerLock)
                return _manager.ClassPackage != null;
        }
    }

    public AssetsFileService()
    {
        _manager.UseTemplateFieldCache = true;
        _manager.UseQuickLookup = true;
    }

    public void LoadClassPackage(string tpkPath)
    {
        lock (_managerLock)
        {
            _manager.LoadClassPackage(tpkPath);
            _loadedClassDbVersion = null;
        }
    }

    public static bool IsAssetBundleFile(string filePath)
    {
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (ext is ".unity3d" or ".bundle" or ".assetbundle")
            return true;

        try
        {
            using var fs = File.OpenRead(filePath);
            byte[] header = new byte[8];
            int read = fs.Read(header, 0, header.Length);
            if (read >= 7)
            {
                string magic = Encoding.ASCII.GetString(header, 0, 7);
                if (magic is "UnityFS" or "UnityWe" or "UnityRa")
                    return true;
            }
        }
        catch
        {
            // Ignore IO probe failure
        }

        return false;
    }

    public IReadOnlyList<OpenAssetsDocument> OpenAnyFile(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("File not found.", filePath);

        if (IsAssetBundleFile(filePath))
            return OpenBundleFile(filePath);

        return new[] { OpenAssetsFile(filePath) };
    }

    public IReadOnlyList<OpenAssetsDocument> OpenBundleFile(string bundlePath)
    {
        if (!File.Exists(bundlePath))
            throw new FileNotFoundException("Bundle file not found.", bundlePath);

        lock (_managerLock)
        {
            TryEnsureMonoTempGenerator(bundlePath);

            var existing = _manager.Bundles.FirstOrDefault(b =>
                string.Equals(b.path, bundlePath, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
                _manager.UnloadBundleFile(existing);

            var bunInst = _manager.LoadBundleFile(bundlePath, unpackIfPacked: true);
            var docs = new List<OpenAssetsDocument>();
            var dirInfos = bunInst.file.BlockAndDirInfo.DirectoryInfos;

            for (int i = 0; i < dirInfos.Count; i++)
            {
                if (!bunInst.file.IsAssetsFile(i))
                    continue;

                var assetsInst = _manager.LoadAssetsFileFromBundle(bunInst, i, loadDeps: false);
                TryLoadClassDbForVersion(assetsInst.file.Metadata.UnityVersion);

                var doc = new OpenAssetsDocument
                {
                    FilePath = Path.GetFullPath(bundlePath),
                    ContainerKind = UnityContainerKind.Unity3dBundle,
                    BundleInstance = bunInst,
                    BundleEntryIndex = i,
                    BundleEntryName = bunInst.file.GetFileName(i),
                    Instance = assetsInst
                };
                PopulateDocumentMetadataAndEntries(doc);
                docs.Add(doc);
            }

            foreach (var d in docs)
                _rootDocs.Add(d);

            if (docs.Count == 0)
                throw new InvalidDataException("No .assets entries found inside this Unity3D bundle.");

            return docs;
        }
    }

    private static bool IsDocumentReadable(OpenAssetsDocument? doc) =>
        doc?.Instance?.file?.Reader?.BaseStream is { CanRead: true };

    public OpenAssetsDocument OpenAssetsFile(string filePath)
    {
        string fullPath = Path.GetFullPath(filePath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("Assets file not found.", fullPath);

        lock (_managerLock)
        {
            if (_externalDocs.TryGetValue(fullPath, out var existingExt) && IsDocumentReadable(existingExt))
            {
                _externalDocs.Remove(fullPath);
                _openDocs[fullPath] = existingExt;
                _rootDocs.Add(existingExt);
                return existingExt;
            }

            TryEnsureMonoTempGenerator(fullPath);

            // If already loaded in manager at this path, unload first to get a clean instance
            var existing = _manager.Files.FirstOrDefault(f =>
                string.Equals(f.path, fullPath, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                _manager.UnloadAssetsFile(existing);
            }

            var inst = _manager.LoadAssetsFile(fullPath, loadDeps: false);
            TryLoadClassDbForVersion(inst.file.Metadata.UnityVersion);

            var doc = new OpenAssetsDocument
            {
                FilePath = fullPath,
                ContainerKind = UnityContainerKind.AssetsFile,
                Instance = inst
            };

            PopulateDocumentMetadataAndEntries(doc);
            _externalDocs.Remove(fullPath);
            _openDocs[fullPath] = doc;
            _rootDocs.Add(doc);
            return doc;
        }
    }

    private OpenAssetsDocument LoadExternalAssetsFile(string fullPath)
    {
        lock (_managerLock)
        {
            TryEnsureMonoTempGenerator(fullPath);

            var inst = _manager.LoadAssetsFile(fullPath, loadDeps: false);
            TryLoadClassDbForVersion(inst.file.Metadata.UnityVersion);

            var doc = new OpenAssetsDocument
            {
                FilePath = fullPath,
                ContainerKind = UnityContainerKind.AssetsFile,
                Instance = inst
            };

            PopulateDocumentMetadataAndEntries(doc);
            return doc;
        }
    }

    private void TryLoadClassDbForVersion(string? unityVersion)
    {
        if (_manager.ClassPackage == null || string.IsNullOrEmpty(unityVersion))
            return;
        if (_manager.ClassDatabase != null &&
            string.Equals(_loadedClassDbVersion, unityVersion, StringComparison.OrdinalIgnoreCase))
            return;

        string? prevVersion = _loadedClassDbVersion;
        bool versionChanged = !string.Equals(prevVersion, unityVersion, StringComparison.OrdinalIgnoreCase);
        try
        {
            _manager.LoadClassDatabaseFromPackage(unityVersion);
            if (_manager.ClassDatabase != null)
                _loadedClassDbVersion = unityVersion;
            else
                _loadedClassDbVersion = prevVersion;
            if (versionChanged)
                ClearTemplateCachesLocked();
        }
        catch
        {
            // Ignore if exact Unity version isn't in the package
            _loadedClassDbVersion = _manager.ClassDatabase != null ? prevVersion : null;
            if (versionChanged)
                ClearTemplateCachesLocked();
        }
    }

    private void TryEnsureMonoTempGenerator(string filePath)
    {
        string? managedDir = FindManagedDirectoryUpwards(filePath);
        if (managedDir == null) return;

        lock (_managerLock)
        {
            EnsureMonoTempGeneratorForDirectoryCore(managedDir);
        }
    }

    internal static string? FindManagedDirectoryUpwards(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;

        string? dir;
        try
        {
            dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        }
        catch
        {
            return null;
        }

        for (int depth = 0; depth < 3 && !string.IsNullOrEmpty(dir); depth++)
        {
            string candidate = Path.Combine(dir, "Managed");
            if (IsMonoManagedDirectory(candidate)) return candidate;
            dir = Path.GetDirectoryName(dir);
        }
        return null;
    }

    internal static bool IsMonoManagedDirectory(string candidateDir)
    {
        try
        {
            if (!Directory.Exists(candidateDir)) return false;
            // Android IL2CPP also has a "Managed" folder, but it only holds Metadata/ and Resources/ with zero DLLs.
            return Directory.EnumerateFiles(candidateDir, "*.dll", SearchOption.TopDirectoryOnly).Any();
        }
        catch
        {
            return false;
        }
    }

    private void EnsureMonoTempGeneratorForDirectoryCore(string managedDir)
    {
        if (string.Equals(_loadedManagedDir, managedDir, StringComparison.OrdinalIgnoreCase) &&
            _manager.MonoTempGenerator != null)
            return;

        try
        {
            var next = new MonoCecilTempGenerator(managedDir);
            _manager.MonoTempGenerator?.Dispose();
            _manager.MonoTempGenerator = next;
            _loadedManagedDir = managedDir;
            ClearTemplateCachesLocked();
        }
        catch
        {
            // Ignore if Managed assemblies cannot be loaded
        }
    }

    /// <summary>
    /// Ensures MonoCecil field schema generation is active for the Managed folder associated
    /// with the given document (or a related script document). Returns the Managed directory on success.
    /// </summary>
    public string? EnsureMonoTempGeneratorForDocument(OpenAssetsDocument doc, string? relatedScriptFilePath = null)
    {
        string? managedDir = FindManagedDirectoryUpwards(doc.FilePath)
            ?? FindManagedDirectoryUpwards(relatedScriptFilePath);
        if (managedDir == null || !IsMonoManagedDirectory(managedDir)) return null;

        lock (_managerLock)
        {
            EnsureMonoTempGeneratorForDirectoryCore(managedDir);
            return _manager.MonoTempGenerator != null &&
                   string.Equals(_loadedManagedDir, managedDir, StringComparison.OrdinalIgnoreCase)
                ? managedDir
                : null;
        }
    }

    public bool TryResolveExternalDocument(OpenAssetsDocument doc, int fileId, out OpenAssetsDocument? extDoc)
    {
        extDoc = null;
        if (fileId <= 0)
            return false;

        lock (_managerLock)
        {
            var externals = doc.Instance.file.Metadata.Externals;
            if (fileId - 1 >= externals.Count)
                return false;

            string extFileName = Path.GetFileName(externals[fileId - 1].PathName ?? string.Empty);
            if (string.IsNullOrEmpty(extFileName))
                return false;

            // First, if this document lives inside a .unity3d bundle, check sibling entries inside the same bundle.
            if (doc.BundleInstance != null)
            {
                string bundleCacheKey = $"{doc.FilePath}::{extFileName}";
                if (_externalDocs.TryGetValue(bundleCacheKey, out extDoc))
                    return true;

                try
                {
                    var names = doc.BundleInstance.file.GetAllFileNames();
                    for (int i = 0; i < names.Count; i++)
                    {
                        if (string.Equals(Path.GetFileName(names[i]), extFileName, StringComparison.OrdinalIgnoreCase))
                        {
                            var extInst = _manager.LoadAssetsFileFromBundle(doc.BundleInstance, i, loadDeps: false);
                            if (extInst != null)
                            {
                                extDoc = new OpenAssetsDocument
                                {
                                    FilePath = doc.FilePath,
                                    ContainerKind = UnityContainerKind.Unity3dBundle,
                                    BundleInstance = doc.BundleInstance,
                                    BundleEntryIndex = i,
                                    BundleEntryName = names[i],
                                    Instance = extInst
                                };
                                PopulateDocumentMetadataAndEntries(extDoc);
                                _externalDocs[bundleCacheKey] = extDoc;
                                return true;
                            }
                        }
                    }
                }
                catch
                {
                    // Fall through to disk lookup
                }
            }

            string baseDir = Path.GetDirectoryName(doc.FilePath) ?? string.Empty;
            string candidate = Path.GetFullPath(Path.Combine(baseDir, extFileName));
            if (!File.Exists(candidate))
            {
                string resCandidate = Path.GetFullPath(Path.Combine(baseDir, "Resources", extFileName));
                if (!File.Exists(resCandidate))
                    return false;
                candidate = resCandidate;
            }

            if (_openDocs.TryGetValue(candidate, out extDoc) && IsDocumentReadable(extDoc))
                return true;

            if (_externalDocs.TryGetValue(candidate, out extDoc) && IsDocumentReadable(extDoc))
                return true;

            try
            {
                extDoc = LoadExternalAssetsFile(candidate);
                _externalDocs[candidate] = extDoc;
                return true;
            }
            catch
            {
                extDoc = null;
                return false;
            }
        }
    }

    public void CloseDocument(OpenAssetsDocument doc)
    {
        lock (_managerLock)
        {
            _rootDocs.Remove(doc);
            if (_openDocs.TryGetValue(doc.FilePath, out var openDoc) && ReferenceEquals(openDoc, doc))
                _openDocs.Remove(doc.FilePath);
            if (_externalDocs.TryGetValue(doc.FilePath, out var extDoc) && ReferenceEquals(extDoc, doc))
                _externalDocs.Remove(doc.FilePath);

            _manager.UnloadAssetsFile(doc.Instance);
            if (doc.BundleInstance != null && doc.BundleInstance.loadedAssetsFiles.Count == 0)
                _manager.UnloadBundleFile(doc.BundleInstance);

            if (_rootDocs.Count == 0)
                CloseAllExternalDocsLocked();
        }
    }

    private void CloseAllExternalDocsLocked()
    {
        if (_externalDocs.Count == 0)
            return;

        var extDocs = _externalDocs.Values.Distinct().ToList();
        _externalDocs.Clear();
        var bundleCandidates = new HashSet<BundleFileInstance>();
        foreach (var ext in extDocs)
        {
            try
            {
                _manager.UnloadAssetsFile(ext.Instance);
                if (ext.BundleInstance != null)
                    bundleCandidates.Add(ext.BundleInstance);
            }
            catch
            {
                // Ignore already-unloaded external documents
            }
        }

        foreach (var bun in bundleCandidates)
        {
            try
            {
                if (bun.loadedAssetsFiles.Count == 0)
                    _manager.UnloadBundleFile(bun);
            }
            catch
            {
                // Ignore already-unloaded bundles
            }
        }
    }

    private static readonly string[] AssetManagerCacheFields =
    {
        "templateFieldCache",
        "monoTemplateFieldCache",
        "monoTypeTreeTemplateFieldCache",
        "monoCldbTemplateFieldCache",
        "refTypeManagerCache"
    };

    private void ClearTemplateCachesLocked()
    {
        try
        {
            var t = typeof(AssetsManager);
            foreach (string name in AssetManagerCacheFields)
            {
                var field = t.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
                var cache = field?.GetValue(_manager);
                if (cache == null) continue;
                cache.GetType().GetMethod("Clear", Type.EmptyTypes)?.Invoke(cache, null);
            }
        }
        catch
        {
            // Cache clearing is best-effort; worst case templates get rebuilt next time
        }
    }

    private void PopulateDocumentMetadataAndEntries(OpenAssetsDocument doc)
    {
        var file = doc.Instance.file;
        if (file.Header.Version == 9 && file.AssetInfos.Count == 0)
            TryPopulateLegacyFormat9Metadata(file);

        doc.UnityVersion = file.Metadata.UnityVersion ?? string.Empty;
        doc.FormatVersion = file.Header.Version;
        doc.HasTypeTree = file.Metadata.TypeTreeEnabled;
        doc.Entries.Clear();

        foreach (var info in file.AssetInfos)
        {
            string typeName = ResolveTypeName(file, info);
            string assetName = TryReadAssetName(doc, info, typeName);
            ulong streamedSize = TryReadStreamedSize(doc, info, typeName);

            doc.Entries.Add(new AssetEntry
            {
                PathId = info.PathId,
                TypeId = info.TypeId,
                ScriptIndex = info.ScriptTypeIndex,
                TypeName = typeName,
                Name = assetName,
                OriginalName = assetName,
                ByteSize = info.ByteSize,
                OriginalByteSize = info.ByteSize,
                StreamedSize = streamedSize,
                ByteOffset = info.ByteOffset,
                HasTypeTree = doc.HasTypeTree || _manager.ClassDatabase != null,
                IsModified = doc.ModifiedFields.ContainsKey(info.PathId) || doc.ModifiedRawAssets.Contains(info.PathId),
                IsRemoved = doc.RemovedAssets.Contains(info.PathId)
            });
        }
    }

    private ulong TryReadStreamedSize(OpenAssetsDocument doc, AssetFileInfo info, string typeName)
    {
        // Only streamed stub entries have tiny header sizes inside .assets.
        if (info.ByteSize > 512)
            return 0;

        bool isTex = string.Equals(typeName, "Texture2D", StringComparison.OrdinalIgnoreCase);
        bool isAudio = !isTex && string.Equals(typeName, "AudioClip", StringComparison.OrdinalIgnoreCase);
        bool isVideo = !isTex && !isAudio && string.Equals(typeName, "VideoClip", StringComparison.OrdinalIgnoreCase);
        if (!isTex && !isAudio && !isVideo)
            return 0;

        try
        {
            var field = GetAssetBaseField(doc, info.PathId);
            if (field == null)
                return 0;

            if (isTex)
            {
                var stream = field["m_StreamData"];
                if (!stream.IsDummy && !stream["size"].IsDummy && stream["size"].Value != null)
                {
                    ulong sz = stream["size"].AsULong;
                    if (sz > 0) return sz;
                }
                if (!field["m_CompleteImageSize"].IsDummy && field["m_CompleteImageSize"].Value != null)
                    return field["m_CompleteImageSize"].AsULong;
            }
            else if (isAudio)
            {
                var res = field["m_Resource"];
                if (!res.IsDummy && !res["m_Size"].IsDummy && res["m_Size"].Value != null)
                    return res["m_Size"].AsULong;
            }
            else if (isVideo)
            {
                var ext = field["m_ExternalResources"];
                if (!ext.IsDummy && !ext["m_Size"].IsDummy && ext["m_Size"].Value != null)
                    return ext["m_Size"].AsULong;
            }
        }
        catch
        {
            // Ignore malformed stream metadata
        }
        return 0;
    }

    /// <summary>
    /// Fallback parser for Unity 3.5.x / 4.x (.assets format v9) files when AssetsTools.NET leaves AssetInfos empty.
    /// Format 9 stores a 20-byte big-endian header, followed immediately by unityVersion, targetPlatform,
    /// typeTreeCount, a 4-byte reserved/zero field, assetCount, and 20-byte little-endian AssetFileInfo entries.
    /// </summary>
    private static void TryPopulateLegacyFormat9Metadata(AssetsFile file)
    {
        var reader = file.Reader;
        if (reader == null || reader.BaseStream is not { CanRead: true, CanSeek: true })
            return;

        lock (reader)
        {
            long savedPos = reader.Position;
            try
            {
                reader.Position = 0;
                if (reader.BaseStream.Length < 44)
                    return;

                byte[] hdr = reader.ReadBytes(20);
                uint format = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(hdr.AsSpan(8, 4));
                if (format != 9)
                    return;

                bool bigEndian = hdr[16] != 0;
                if (bigEndian)
                    return;

                // Read null-terminated unityVersion string starting at offset 20.
                var verBytes = new List<byte>(16);
                while (reader.Position < reader.BaseStream.Length)
                {
                    byte b = reader.ReadByte();
                    if (b == 0) break;
                    verBytes.Add(b);
                    if (verBytes.Count > 64) return;
                }
                string unityVer = Encoding.ASCII.GetString(verBytes.ToArray());
                if (string.IsNullOrWhiteSpace(unityVer))
                    return;

                file.Metadata.UnityVersion = unityVer;
                file.Metadata.TargetPlatform = reader.ReadUInt32();

                int typeCount = reader.ReadInt32();
                if (typeCount < 0 || typeCount > 100_000)
                    return;

                // Skip embedded TypeTree entries if present (format 9 uses recursive nodes).
                for (int i = 0; i < typeCount; i++)
                {
                    reader.ReadInt32(); // classId
                    if (!SkipLegacyTypeTreeNode(reader))
                        return;
                }

                // Format 9 has a 4-byte zero/padding field before assetCount.
                reader.ReadInt32();
                int assetCount = reader.ReadInt32();
                if (assetCount <= 0 || assetCount > 2_000_000)
                    return;

                if (reader.Position + (long)assetCount * 20 > reader.BaseStream.Length)
                    return;

                file.Metadata.AssetInfos.Clear();
                for (int i = 0; i < assetCount; i++)
                {
                    int pathId = reader.ReadInt32();
                    uint byteStart = reader.ReadUInt32();
                    uint byteSize = reader.ReadUInt32();
                    int typeId = reader.ReadInt32();
                    ushort classId = reader.ReadUInt16();
                    _ = reader.ReadUInt16(); // isDestroyed

                    var info = new AssetFileInfo
                    {
                        PathId = pathId,
                        ByteOffset = byteStart,
                        ByteSize = byteSize,
                        TypeId = classId != 0 ? classId : typeId,
                        TypeIdOrIndex = classId != 0 ? classId : typeId
                    };
                    file.Metadata.AssetInfos.Add(info);
                }

                file.GenerateQuickLookup();

                // Read externals if room remains.
                if (reader.Position + 4 <= reader.BaseStream.Length)
                {
                    int extCount = reader.ReadInt32();
                    if (extCount >= 0 && extCount < 10_000)
                    {
                        file.Metadata.Externals.Clear();
                        for (int i = 0; i < extCount; i++)
                        {
                            string assetPath = ReadNullTerminatedString(reader);
                            var guid = new GUID128();
                            guid.Read(reader);
                            var extType = (AssetsFileExternalType)reader.ReadInt32();
                            string pathName = ReadNullTerminatedString(reader);
                            file.Metadata.Externals.Add(new AssetsFileExternal
                            {
                                VirtualAssetPathName = assetPath,
                                Guid = guid,
                                Type = extType,
                                PathName = pathName
                            });
                        }
                    }
                }
            }
            catch
            {
                // Leave original state if legacy parse fails
            }
            finally
            {
                reader.Position = savedPos;
            }
        }
    }

    private static bool SkipLegacyTypeTreeNode(AssetsFileReader reader, int depth = 0)
    {
        if (depth > 64)
            return false;

        _ = ReadNullTerminatedString(reader); // type
        _ = ReadNullTerminatedString(reader); // name
        reader.ReadInt32(); // byteSize
        reader.ReadInt32(); // index
        reader.ReadInt32(); // isArray
        reader.ReadInt32(); // version
        reader.ReadInt32(); // metaFlag
        int childCount = reader.ReadInt32();
        if (childCount < 0 || childCount > 10_000)
            return false;

        for (int i = 0; i < childCount; i++)
        {
            if (!SkipLegacyTypeTreeNode(reader, depth + 1))
                return false;
        }
        return true;
    }

    private static string ReadNullTerminatedString(AssetsFileReader reader)
    {
        var bytes = new List<byte>(32);
        while (reader.Position < reader.BaseStream.Length)
        {
            byte b = reader.ReadByte();
            if (b == 0)
                break;
            bytes.Add(b);
            if (bytes.Count > 4096)
                break;
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    private string ResolveTypeName(AssetsFile file, AssetFileInfo info)
    {
        if (Enum.IsDefined(typeof(AssetClassID), info.TypeId))
        {
            return ((AssetClassID)info.TypeId).ToString();
        }

        if (_manager.ClassDatabase != null)
        {
            var cldbType = _manager.ClassDatabase.FindAssetClassByID(info.TypeId);
            if (cldbType != null)
                return _manager.ClassDatabase.GetString(cldbType.Name);
        }

        return $"ClassID({info.TypeId})";
    }

    private string TryReadAssetName(OpenAssetsDocument doc, AssetFileInfo info, string typeName)
    {
        try
        {
            if (doc.ModifiedFields.TryGetValue(info.PathId, out var modified))
            {
                var nf = modified["m_Name"];
                if (!nf.IsDummy && !string.IsNullOrWhiteSpace(nf.AsString))
                    return nf.AsString;
            }

            var template = _manager.GetTemplateBaseField(doc.Instance, info);
            if (template == null || template.Children == null || template.Children.Count == 0)
                return $"<{typeName} #{info.PathId}>";

            // Fast path: most named Unity assets (Texture2D, Mesh, AudioClip, Material, TextAsset, etc.)
            // have m_Name as their very first field at byte offset 0.
            if (template.Children[0].Name == "m_Name")
            {
                var reader = doc.Instance.file.Reader;
                long absOffset = info.GetAbsoluteByteOffset(doc.Instance.file);
                lock (reader)
                {
                    reader.Position = absOffset;
                    int strLen = reader.ReadInt32();
                    if (strLen > 0 && strLen <= 1024 && strLen <= info.ByteSize - 4)
                    {
                        string name = Encoding.UTF8.GetString(reader.ReadBytes(strLen));
                        if (!string.IsNullOrWhiteSpace(name))
                            return name;
                    }
                }
                return $"<{typeName} #{info.PathId}>";
            }

            // Skip full deserialization for Components/types that don't even have an m_Name field
            bool hasNameField = false;
            for (int i = 0; i < template.Children.Count; i++)
            {
                if (template.Children[i].Name == "m_Name")
                {
                    hasNameField = true;
                    break;
                }
            }
            if (!hasNameField)
                return $"<{typeName} #{info.PathId}>";

            var baseField = GetAssetBaseField(doc, info.PathId);
            if (baseField != null)
            {
                var nameField = baseField["m_Name"];
                if (!nameField.IsDummy && !string.IsNullOrWhiteSpace(nameField.AsString))
                    return nameField.AsString;
            }
        }
        catch
        {
            // Fall back to unnamed if TypeTree/ClassDB is incomplete
        }

        return $"<{typeName} #{info.PathId}>";
    }

    public AssetTypeValueField? GetAssetBaseField(OpenAssetsDocument doc, long pathId)
        => GetAssetBaseField(doc, pathId, out _);

    public AssetTypeValueField? GetAssetBaseField(OpenAssetsDocument doc, long pathId, out int missingTrailingFields)
    {
        missingTrailingFields = 0;
        lock (_managerLock)
        {
            if (doc.ModifiedFields.TryGetValue(pathId, out var cached))
                return cached;

            var info = doc.Instance.file.GetAssetInfo(pathId);
            if (info == null)
                return null;

            if (_manager.ClassPackage != null && !string.IsNullOrEmpty(doc.UnityVersion) &&
                (_manager.ClassDatabase == null || !string.Equals(_loadedClassDbVersion, doc.UnityVersion, StringComparison.OrdinalIgnoreCase)))
            {
                TryLoadClassDbForVersion(doc.UnityVersion);
            }

            try
            {
                var field = _manager.GetBaseField(doc.Instance, info);
                return field == null || field.IsDummy ? null : field;
            }
            catch
            {
                if (info.TypeId == (int)AssetClassID.MonoBehaviour)
                    return TryReadBaseFieldWithZeroPadding(doc, info, out missingTrailingFields);
                return null;
            }
        }
    }

    private const int TrailingFieldZeroPaddingBytes = 65536;

    private AssetTypeValueField? TryReadBaseFieldWithZeroPadding(
        OpenAssetsDocument doc,
        AssetFileInfo info,
        out int missingTrailingFields)
    {
        missingTrailingFields = 0;
        try
        {
            var template = _manager.GetTemplateBaseField(doc.Instance, info, AssetReadFlags.None);
            if (template == null || template.Children == null || template.Children.Count == 0)
                return null;

            byte[] raw = GetAssetRawBytes(doc, info.PathId);
            byte[] padded = new byte[raw.Length + TrailingFieldZeroPaddingBytes];
            Buffer.BlockCopy(raw, 0, padded, 0, raw.Length);

            var refMan = _manager.GetRefTypeManager(doc.Instance);
            AssetTypeValueField? root;
            long consumed;
            using (var ms = new MemoryStream(padded, writable: false))
            {
                var reader = new AssetsFileReader(ms);
                root = template.MakeValue(reader, 0, refMan);
                consumed = reader.Position;
            }

            if (root == null || root.IsDummy)
                return null;
            if (consumed <= raw.Length)
                return root;

            // Find how many top-level fields are actually backed by the saved asset bytes.
            // Trailing fields from a newer/modded script DLL are filled with defaults by the padding above.
            int totalFields = template.Children.Count;
            int lo = 1;
            int hi = totalFields;
            int readable = 0;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                bool ok = false;
                try
                {
                    var probe = template.Clone();
                    if (probe.Children.Count > mid)
                        probe.Children.RemoveRange(mid, probe.Children.Count - mid);

                    using var rawStream = new MemoryStream(raw, writable: false);
                    var probeReader = new AssetsFileReader(rawStream);
                    var probeField = probe.MakeValue(probeReader, 0, refMan);
                    ok = probeField != null && !probeField.IsDummy && probeReader.Position <= raw.Length;
                }
                catch
                {
                    ok = false;
                }

                if (ok)
                {
                    readable = mid;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }

            missingTrailingFields = Math.Max(0, totalFields - readable);
            return root;
        }
        catch
        {
            return null;
        }
    }

    public byte[] GetAssetRawBytes(OpenAssetsDocument doc, long pathId)
    {
        lock (_managerLock)
        {
            if (doc.ModifiedFields.TryGetValue(pathId, out var modifiedField))
                return modifiedField.WriteToByteArray();

            var info = doc.Instance.file.GetAssetInfo(pathId)
                ?? throw new KeyNotFoundException($"Asset PathId {pathId} not found.");

            if (info.Replacer != null && info.IsReplacerPreviewable)
            {
                using var ms = new MemoryStream();
                using var writer = new AssetsFileWriter(ms);
                info.Replacer.Write(writer, true);
                return ms.ToArray();
            }

            var reader = doc.Instance.file.Reader;
            long absOffset = info.GetAbsoluteByteOffset(doc.Instance.file);
            lock (reader)
            {
                reader.Position = absOffset;
                return reader.ReadBytes((int)info.ByteSize);
            }
        }
    }

    public bool TryReadAssetSlice(OpenAssetsDocument doc, long pathId, int relativeOffset, Span<byte> destination)
    {
        if (relativeOffset < 0 || destination.Length == 0)
            return false;

        lock (_managerLock)
        {
            if (doc.ModifiedFields.TryGetValue(pathId, out var modifiedField))
            {
                byte[] full = modifiedField.WriteToByteArray();
                if (relativeOffset + destination.Length > full.Length)
                    return false;
                full.AsSpan(relativeOffset, destination.Length).CopyTo(destination);
                return true;
            }

            var info = doc.Instance.file.GetAssetInfo(pathId);
            if (info == null || (long)relativeOffset + destination.Length > info.ByteSize)
                return false;

            if (info.Replacer != null && info.IsReplacerPreviewable)
            {
                using var ms = new MemoryStream();
                using var writer = new AssetsFileWriter(ms);
                info.Replacer.Write(writer, true);
                if (relativeOffset + destination.Length > ms.Length)
                    return false;
                ms.Position = relativeOffset;
                return ms.Read(destination) == destination.Length;
            }

            var reader = doc.Instance.file.Reader;
            long absOffset = info.GetAbsoluteByteOffset(doc.Instance.file) + relativeOffset;
            lock (reader)
            {
                if (absOffset < 0 || absOffset + destination.Length > reader.BaseStream.Length)
                    return false;
                reader.BaseStream.Position = absOffset;
                int totalRead = 0;
                while (totalRead < destination.Length)
                {
                    int n = reader.BaseStream.Read(destination[totalRead..]);
                    if (n <= 0) return false;
                    totalRead += n;
                }
                return true;
            }
        }
    }

    public AssetPropertyNode BuildPropertyTree(AssetTypeValueField root)
    {
        return BuildNodeRecursive(root, Array.Empty<int>());
    }

    private static AssetPropertyNode BuildNodeRecursive(AssetTypeValueField field, int[] pathIndices)
    {
        var valueType = field.Value?.ValueType ?? AssetValueType.None;
        bool isByteArray = valueType == AssetValueType.ByteArray;
        bool isArray = valueType == AssetValueType.Array;
        bool isPrimitiveEditable = IsEditablePrimitive(valueType);

        string displayValue = FormatFieldDisplayValue(field, valueType);
        string? editableValue = isPrimitiveEditable ? FormatEditableValue(field, valueType) : null;

        var node = new AssetPropertyNode
        {
            FieldName = field.FieldName,
            TypeName = field.TypeName,
            ValueType = valueType,
            IsPrimitiveEditable = isPrimitiveEditable,
            IsArray = isArray,
            IsByteArray = isByteArray,
            DisplayValue = displayValue,
            EditableValue = editableValue,
            PathIndices = pathIndices
        };

        if (!isByteArray && field.Children != null)
        {
            for (int i = 0; i < field.Children.Count; i++)
            {
                var childPath = new int[pathIndices.Length + 1];
                Array.Copy(pathIndices, childPath, pathIndices.Length);
                childPath[pathIndices.Length] = i;
                node.Children.Add(BuildNodeRecursive(field.Children[i], childPath));
            }
        }

        return node;
    }

    private static bool IsEditablePrimitive(AssetValueType valueType) => valueType switch
    {
        AssetValueType.Bool or
        AssetValueType.Int8 or
        AssetValueType.UInt8 or
        AssetValueType.Int16 or
        AssetValueType.UInt16 or
        AssetValueType.Int32 or
        AssetValueType.UInt32 or
        AssetValueType.Int64 or
        AssetValueType.UInt64 or
        AssetValueType.Float or
        AssetValueType.Double or
        AssetValueType.String => true,
        _ => false
    };

    private static string FormatEditableValue(AssetTypeValueField field, AssetValueType valueType) => valueType switch
    {
        AssetValueType.Bool => field.AsBool ? "true" : "false",
        AssetValueType.Int8 => field.AsSByte.ToString(CultureInfo.InvariantCulture),
        AssetValueType.UInt8 => field.AsByte.ToString(CultureInfo.InvariantCulture),
        AssetValueType.Int16 => field.AsShort.ToString(CultureInfo.InvariantCulture),
        AssetValueType.UInt16 => field.AsUShort.ToString(CultureInfo.InvariantCulture),
        AssetValueType.Int32 => field.AsInt.ToString(CultureInfo.InvariantCulture),
        AssetValueType.UInt32 => field.AsUInt.ToString(CultureInfo.InvariantCulture),
        AssetValueType.Int64 => field.AsLong.ToString(CultureInfo.InvariantCulture),
        AssetValueType.UInt64 => field.AsULong.ToString(CultureInfo.InvariantCulture),
        AssetValueType.Float => field.AsFloat.ToString("G9", CultureInfo.InvariantCulture),
        AssetValueType.Double => field.AsDouble.ToString("G17", CultureInfo.InvariantCulture),
        AssetValueType.String => field.AsString ?? string.Empty,
        _ => string.Empty
    };

    private static string FormatFieldDisplayValue(AssetTypeValueField field, AssetValueType valueType)
    {
        if (valueType == AssetValueType.ByteArray)
            return $"byte[{field.AsByteArray?.Length ?? 0}]";

        if (valueType == AssetValueType.Array)
            return $"[{field.Children?.Count ?? 0} items]";

        if (IsEditablePrimitive(valueType))
            return FormatEditableValue(field, valueType);

        return $"({field.TypeName})";
    }

    public bool UpdateFieldValue(OpenAssetsDocument doc, long pathId, int[] pathIndices, string newValue, out string? errorMessage)
    {
        errorMessage = null;
        var root = GetAssetBaseField(doc, pathId);
        if (root == null)
        {
            errorMessage = "Asset has no TypeTree/ClassData schema for structured editing.";
            return false;
        }

        AssetTypeValueField target = root;
        foreach (int idx in pathIndices)
        {
            if (target.Children == null || idx < 0 || idx >= target.Children.Count)
            {
                errorMessage = "Invalid field path.";
                return false;
            }
            target = target.Children[idx];
        }

        var valueType = target.Value?.ValueType ?? AssetValueType.None;
        if (!TryApplyPrimitiveValue(target, valueType, newValue, out errorMessage))
            return false;

        CommitModifiedBaseField(doc, pathId, root);
        return true;
    }

    private static bool TryApplyPrimitiveValue(AssetTypeValueField target, AssetValueType valueType, string newValue, out string? errorMessage)
    {
        errorMessage = null;
        try
        {
            switch (valueType)
            {
                case AssetValueType.Bool:
                    if (!bool.TryParse(newValue.Trim(), out bool bVal))
                    {
                        errorMessage = "Expected 'true' or 'false'.";
                        return false;
                    }
                    target.AsBool = bVal;
                    return true;
                case AssetValueType.Int8:
                    target.AsSByte = sbyte.Parse(newValue, CultureInfo.InvariantCulture);
                    return true;
                case AssetValueType.UInt8:
                    target.AsByte = byte.Parse(newValue, CultureInfo.InvariantCulture);
                    return true;
                case AssetValueType.Int16:
                    target.AsShort = short.Parse(newValue, CultureInfo.InvariantCulture);
                    return true;
                case AssetValueType.UInt16:
                    target.AsUShort = ushort.Parse(newValue, CultureInfo.InvariantCulture);
                    return true;
                case AssetValueType.Int32:
                    target.AsInt = int.Parse(newValue, CultureInfo.InvariantCulture);
                    return true;
                case AssetValueType.UInt32:
                    target.AsUInt = uint.Parse(newValue, CultureInfo.InvariantCulture);
                    return true;
                case AssetValueType.Int64:
                    target.AsLong = long.Parse(newValue, CultureInfo.InvariantCulture);
                    return true;
                case AssetValueType.UInt64:
                    target.AsULong = ulong.Parse(newValue, CultureInfo.InvariantCulture);
                    return true;
                case AssetValueType.Float:
                    target.AsFloat = float.Parse(newValue, CultureInfo.InvariantCulture);
                    return true;
                case AssetValueType.Double:
                    target.AsDouble = double.Parse(newValue, CultureInfo.InvariantCulture);
                    return true;
                case AssetValueType.String:
                    target.AsString = newValue;
                    return true;
                default:
                    errorMessage = $"Field type {valueType} is not directly editable as text.";
                    return false;
            }
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    public bool TryGetTextAssetContent(OpenAssetsDocument doc, long pathId, out string text)
    {
        text = string.Empty;
        var root = GetAssetBaseField(doc, pathId);
        if (root == null)
            return false;

        var scriptField = root["m_Script"];
        if (scriptField.IsDummy)
            return false;

        var vt = scriptField.Value?.ValueType ?? AssetValueType.None;
        if (vt == AssetValueType.String)
        {
            text = scriptField.AsString ?? string.Empty;
            return true;
        }

        if (vt == AssetValueType.ByteArray)
        {
            text = Encoding.UTF8.GetString(scriptField.AsByteArray ?? Array.Empty<byte>());
            return true;
        }

        return false;
    }

    public bool UpdateTextAssetContent(OpenAssetsDocument doc, long pathId, string newText, out string? errorMessage)
    {
        errorMessage = null;
        var root = GetAssetBaseField(doc, pathId);
        if (root == null)
        {
            errorMessage = "Asset has no TypeTree/ClassData schema.";
            return false;
        }

        var scriptField = root["m_Script"];
        if (scriptField.IsDummy)
        {
            errorMessage = "Asset does not have an m_Script field.";
            return false;
        }

        var vt = scriptField.Value?.ValueType ?? AssetValueType.None;
        if (vt == AssetValueType.String)
            scriptField.AsString = newText;
        else if (vt == AssetValueType.ByteArray)
            scriptField.AsByteArray = Encoding.UTF8.GetBytes(newText);
        else
        {
            errorMessage = $"Unsupported m_Script value type: {vt}";
            return false;
        }

        CommitModifiedBaseField(doc, pathId, root);
        return true;
    }

    public void CommitBaseField(OpenAssetsDocument doc, long pathId, AssetTypeValueField root)
        => CommitModifiedBaseField(doc, pathId, root);

    public bool AddArrayElement(OpenAssetsDocument doc, long pathId, int[] arrayPathIndices, string? initialStringValue, out string? errorMessage)
    {
        errorMessage = null;
        var root = GetAssetBaseField(doc, pathId);
        if (root == null)
        {
            errorMessage = "Asset has no TypeTree/ClassData schema for structured editing.";
            return false;
        }

        AssetTypeValueField arrayField = root;
        foreach (int idx in arrayPathIndices)
        {
            if (arrayField.Children == null || idx < 0 || idx >= arrayField.Children.Count)
            {
                errorMessage = "Invalid array field path.";
                return false;
            }
            arrayField = arrayField.Children[idx];
        }

        if (arrayField.Value?.ValueType != AssetValueType.Array)
        {
            errorMessage = "Selected node is not an Array.";
            return false;
        }

        var newItem = ValueBuilder.DefaultValueFieldFromArrayTemplate(arrayField);
        if (newItem == null)
        {
            errorMessage = "Could not construct a new element from this array template.";
            return false;
        }

        if (initialStringValue != null && newItem.Value?.ValueType == AssetValueType.String)
            newItem.AsString = initialStringValue;

        arrayField.Children.Add(newItem);
        arrayField.Value.AsArray = new AssetTypeArrayInfo { size = arrayField.Children.Count };
        CommitModifiedBaseField(doc, pathId, root);
        return true;
    }

    public bool RemoveArrayElement(OpenAssetsDocument doc, long pathId, int[] arrayPathIndices, int elementIndex, out string? errorMessage)
    {
        errorMessage = null;
        var root = GetAssetBaseField(doc, pathId);
        if (root == null)
        {
            errorMessage = "Asset has no TypeTree/ClassData schema for structured editing.";
            return false;
        }

        AssetTypeValueField arrayField = root;
        foreach (int idx in arrayPathIndices)
        {
            if (arrayField.Children == null || idx < 0 || idx >= arrayField.Children.Count)
            {
                errorMessage = "Invalid array field path.";
                return false;
            }
            arrayField = arrayField.Children[idx];
        }

        if (arrayField.Value?.ValueType != AssetValueType.Array)
        {
            errorMessage = "Selected parent node is not an Array.";
            return false;
        }

        if (elementIndex < 0 || elementIndex >= arrayField.Children.Count)
        {
            errorMessage = "Array element index out of range.";
            return false;
        }

        arrayField.Children.RemoveAt(elementIndex);
        arrayField.Value.AsArray = new AssetTypeArrayInfo { size = arrayField.Children.Count };
        CommitModifiedBaseField(doc, pathId, root);
        return true;
    }

    private void CommitModifiedBaseField(OpenAssetsDocument doc, long pathId, AssetTypeValueField root)
    {
        var info = doc.Instance.file.GetAssetInfo(pathId)
            ?? throw new KeyNotFoundException($"Asset PathId {pathId} not found.");

        byte[] newBytes = root.WriteToByteArray();
        info.SetNewData(newBytes);

        doc.ModifiedFields[pathId] = root;
        doc.ModifiedRawAssets.Remove(pathId);
        doc.RemovedAssets.Remove(pathId);
        doc.IsDirty = true;

        var entry = doc.Entries.FirstOrDefault(e => e.PathId == pathId);
        if (entry != null)
        {
            entry.IsModified = true;
            entry.IsRemoved = false;
            entry.ByteSize = (uint)newBytes.Length;

            var nameField = root["m_Name"];
            if (!nameField.IsDummy && !string.IsNullOrWhiteSpace(nameField.AsString))
                entry.Name = nameField.AsString;
        }
    }

    public void ImportRawBytes(OpenAssetsDocument doc, long pathId, byte[] rawBytes)
    {
        var info = doc.Instance.file.GetAssetInfo(pathId)
            ?? throw new KeyNotFoundException($"Asset PathId {pathId} not found.");

        info.SetNewData(rawBytes);
        doc.ModifiedFields.Remove(pathId);
        doc.ModifiedRawAssets.Add(pathId);
        doc.RemovedAssets.Remove(pathId);
        doc.IsDirty = true;

        var entry = doc.Entries.FirstOrDefault(e => e.PathId == pathId);
        if (entry != null)
        {
            entry.IsModified = true;
            entry.IsRemoved = false;
            entry.ByteSize = (uint)rawBytes.Length;
        }
    }

    public void MarkAssetRemoved(OpenAssetsDocument doc, long pathId)
    {
        var info = doc.Instance.file.GetAssetInfo(pathId)
            ?? throw new KeyNotFoundException($"Asset PathId {pathId} not found.");

        info.SetRemoved();
        doc.ModifiedFields.Remove(pathId);
        doc.PendingAudioReplacements.Remove(pathId);
        doc.PendingVideoReplacements.Remove(pathId);
        doc.ModifiedRawAssets.Remove(pathId);
        doc.RemovedAssets.Add(pathId);
        doc.IsDirty = true;

        var entry = doc.Entries.FirstOrDefault(e => e.PathId == pathId);
        if (entry != null)
        {
            entry.IsRemoved = true;
            entry.IsModified = false;
        }
    }

    public bool RevertAsset(OpenAssetsDocument doc, long pathId)
    {
        var info = doc.Instance.file.GetAssetInfo(pathId);
        if (info == null)
            return false;

        info.Replacer = null;
        doc.ModifiedFields.Remove(pathId);
        doc.PendingAudioReplacements.Remove(pathId);
        doc.PendingVideoReplacements.Remove(pathId);
        doc.ModifiedRawAssets.Remove(pathId);
        doc.RemovedAssets.Remove(pathId);

        var entry = doc.Entries.FirstOrDefault(e => e.PathId == pathId);
        if (entry != null)
        {
            entry.IsModified = false;
            entry.IsRemoved = false;
            entry.ByteSize = entry.OriginalByteSize;
            entry.Name = entry.OriginalName;
        }

        doc.IsDirty =
            doc.ModifiedFields.Count > 0 ||
            doc.PendingAudioReplacements.Count > 0 ||
            doc.PendingVideoReplacements.Count > 0 ||
            doc.ModifiedRawAssets.Count > 0 ||
            doc.RemovedAssets.Count > 0;

        return true;
    }

    public void RevertAll(OpenAssetsDocument doc)
    {
        var changedIds = doc.ModifiedFields.Keys
            .Concat(doc.PendingAudioReplacements.Keys)
            .Concat(doc.PendingVideoReplacements.Keys)
            .Concat(doc.ModifiedRawAssets)
            .Concat(doc.RemovedAssets)
            .Distinct()
            .ToArray();

        foreach (long id in changedIds)
            RevertAsset(doc, id);

        doc.IsDirty = false;
    }

    public bool TryDecodeTexturePng(
        OpenAssetsDocument doc,
        long pathId,
        out byte[] pngBytes,
        out int width,
        out int height,
        out string formatName)
    {
        pngBytes = Array.Empty<byte>();
        width = 0;
        height = 0;
        formatName = string.Empty;

        TextureFile? texFile = null;
        byte[]? rawTexData = null;

        lock (_managerLock)
        {
            var root = GetAssetBaseField(doc, pathId);
            if (root == null)
                return false;

            try
            {
                texFile = TextureFile.ReadTextureFile(root);
                width = texFile.m_Width;
                height = texFile.m_Height;
                formatName = ((TextureFormat)texFile.m_TextureFormat).ToString();

                bool looksInvalid =
                    texFile.m_TextureFormat <= 0 ||
                    texFile.m_Width <= 0 ||
                    texFile.m_Height <= 0 ||
                    !Enum.IsDefined(typeof(TextureFormat), texFile.m_TextureFormat);

                if (!looksInvalid && width > 0 && height > 0)
                {
                    byte[] texData = texFile.FillPictureData(doc.Instance);
                    if (texData is { Length: > 0 })
                        rawTexData = texData;
                }

                // Fallback: handle version/layout shifts (e.g. m_MipsStripped causing m_TextureFormat to read as 1/Alpha8).
                if (rawTexData == null &&
                    TryReadUnity2022TextureFallback(doc, pathId, out int fbW, out int fbH, out int fbFmt, out int fbMips, out byte[] fbBytes))
                {
                    width = fbW;
                    height = fbH;
                    formatName = ((TextureFormat)fbFmt).ToString();
                    texFile.m_Width = fbW;
                    texFile.m_Height = fbH;
                    texFile.m_TextureFormat = fbFmt;
                    texFile.m_MipCount = fbMips;
                    rawTexData = fbBytes;
                }
            }
            catch
            {
                return false;
            }
        }

        if (texFile == null || rawTexData == null || width <= 0 || height <= 0)
            return false;

        try
        {
            using var ms = new MemoryStream();
            if (texFile.DecodeTextureImage(rawTexData, ms, ImageExportType.Png, 100))
            {
                pngBytes = ms.ToArray();
                return pngBytes.Length > 0;
            }
        }
        catch
        {
            // Fall through
        }

        return false;
    }

    /// <summary>
    /// Fast direct BGRA32 decoder for OpenGL rendering. Returns rows in bottom-to-top order
    /// (row 0 = bottom = V 0.0), matching TextureFile.DecodeTextureRaw(useBgra: true).
    /// Releases _managerLock before pixel decompression and optional downsampling.
    /// </summary>
    public bool TryDecodeTextureBgra32(
        OpenAssetsDocument doc,
        long pathId,
        int maxDimension,
        out byte[] bgraBytes,
        out int width,
        out int height,
        out string formatName)
    {
        bgraBytes = Array.Empty<byte>();
        width = 0;
        height = 0;
        formatName = string.Empty;

        TextureFile? texFile = null;
        byte[]? rawTexData = null;

        lock (_managerLock)
        {
            var root = GetAssetBaseField(doc, pathId);
            if (root == null)
                return false;

            try
            {
                texFile = TextureFile.ReadTextureFile(root);
                width = texFile.m_Width;
                height = texFile.m_Height;
                formatName = ((TextureFormat)texFile.m_TextureFormat).ToString();

                bool looksInvalid =
                    texFile.m_TextureFormat <= 0 ||
                    texFile.m_Width <= 0 ||
                    texFile.m_Height <= 0 ||
                    !Enum.IsDefined(typeof(TextureFormat), texFile.m_TextureFormat);

                if (!looksInvalid && width > 0 && height > 0)
                {
                    byte[] data = texFile.FillPictureData(doc.Instance);
                    if (data is { Length: > 0 })
                        rawTexData = data;
                }

                if (rawTexData == null &&
                    TryReadUnity2022TextureFallback(doc, pathId, out int fbW, out int fbH, out int fbFmt, out int fbMips, out byte[] fbBytes))
                {
                    width = fbW;
                    height = fbH;
                    formatName = ((TextureFormat)fbFmt).ToString();
                    texFile.m_Width = fbW;
                    texFile.m_Height = fbH;
                    texFile.m_TextureFormat = fbFmt;
                    texFile.m_MipCount = fbMips;
                    rawTexData = fbBytes;
                }
            }
            catch
            {
                return false;
            }
        }

        if (texFile == null || rawTexData == null || width <= 0 || height <= 0)
            return false;

        try
        {
            byte[]? decoded = texFile.DecodeTextureRaw(rawTexData, useBgra: true);
            int expected = width * height * 4;
            if (decoded != null && decoded.Length >= expected)
            {
                if (maxDimension > 0 && (width > maxDimension || height > maxDimension))
                {
                    bgraBytes = DownsampleBgraBottomUp(decoded, width, height, maxDimension, out int dstW, out int dstH);
                    width = dstW;
                    height = dstH;
                }
                else
                {
                    bgraBytes = decoded.Length == expected ? decoded : decoded.AsSpan(0, expected).ToArray();
                }
                return true;
            }

            // Fallback for exotic formats where DecodeTextureImage works but DecodeTextureRaw returns null.
            using var ms = new MemoryStream();
            if (texFile.DecodeTextureImage(rawTexData, ms, ImageExportType.Png, 100) && ms.Length > 0)
            {
                ms.Position = 0;
                var img = ImageResult.FromStream(ms, ColorComponents.RedGreenBlueAlpha);
                if (img.Width > 0 && img.Height > 0 && img.Data.Length >= img.Width * img.Height * 4)
                {
                    byte[] bottomUp = RgbaTopDownToBgraBottomUp(img.Data, img.Width, img.Height);
                    if (maxDimension > 0 && (img.Width > maxDimension || img.Height > maxDimension))
                    {
                        bgraBytes = DownsampleBgraBottomUp(bottomUp, img.Width, img.Height, maxDimension, out int dstW, out int dstH);
                        width = dstW;
                        height = dstH;
                    }
                    else
                    {
                        bgraBytes = bottomUp;
                        width = img.Width;
                        height = img.Height;
                    }
                    return true;
                }
            }
        }
        catch
        {
            return false;
        }

        return false;
    }

    public static byte[] RgbaTopDownToBgraBottomUp(byte[] rgba, int width, int height)
    {
        int rowBytes = width * 4;
        var bgra = new byte[height * rowBytes];
        for (int y = 0; y < height; y++)
        {
            int srcRow = (height - 1 - y) * rowBytes;
            int dstRow = y * rowBytes;
            for (int x = 0; x < width; x++)
            {
                int si = srcRow + x * 4;
                int di = dstRow + x * 4;
                bgra[di] = rgba[si + 2];     // B
                bgra[di + 1] = rgba[si + 1]; // G
                bgra[di + 2] = rgba[si];     // R
                bgra[di + 3] = rgba[si + 3]; // A
            }
        }
        return bgra;
    }

    private static byte[] DownsampleBgraBottomUp(byte[] src, int srcW, int srcH, int maxDim, out int dstW, out int dstH)
    {
        float scale = Math.Min((float)maxDim / srcW, (float)maxDim / srcH);
        dstW = Math.Max(1, (int)MathF.Round(srcW * scale));
        dstH = Math.Max(1, (int)MathF.Round(srcH * scale));
        var dst = new byte[dstW * dstH * 4];

        for (int y = 0; y < dstH; y++)
        {
            int y0 = y * srcH / dstH;
            int y1 = Math.Max(y0 + 1, (y + 1) * srcH / dstH);
            if (y1 > srcH) y1 = srcH;

            for (int x = 0; x < dstW; x++)
            {
                int x0 = x * srcW / dstW;
                int x1 = Math.Max(x0 + 1, (x + 1) * srcW / dstW);
                if (x1 > srcW) x1 = srcW;

                int sumB = 0, sumG = 0, sumR = 0, sumA = 0, count = 0;
                for (int sy = y0; sy < y1; sy++)
                {
                    int rowOff = sy * srcW * 4;
                    for (int sx = x0; sx < x1; sx++)
                    {
                        int si = rowOff + sx * 4;
                        sumB += src[si];
                        sumG += src[si + 1];
                        sumR += src[si + 2];
                        sumA += src[si + 3];
                        count++;
                    }
                }

                int di = (y * dstW + x) * 4;
                dst[di] = (byte)(sumB / count);
                dst[di + 1] = (byte)(sumG / count);
                dst[di + 2] = (byte)(sumR / count);
                dst[di + 3] = (byte)(sumA / count);
            }
        }
        return dst;
    }

    private bool TryReadUnity2022TextureFallback(
        OpenAssetsDocument doc,
        long pathId,
        out int width,
        out int height,
        out int textureFormat,
        out int mipCount,
        out byte[] rawTexBytes)
    {
        width = 0;
        height = 0;
        textureFormat = 0;
        mipCount = 1;
        rawTexBytes = Array.Empty<byte>();

        byte[] raw = GetAssetRawBytes(doc, pathId);
        if (raw.Length < 48)
            return false;

        int nameLen = BitConverter.ToInt32(raw, 0);
        if (nameLen < 0 || nameLen > 4096 || 4 + nameLen > raw.Length)
            return false;

        int basePos = (4 + nameLen + 3) & ~3;

        // Try layout combinations:
        // - fallbackHeader: 8 (Unity 2017.3+: m_ForcedFallbackFormat + m_DownscaleFallback [+ m_IsAlphaChannelOptional]) or 0 (older)
        // - hasMipsStripped: true (Unity 2020.1+) or false (Unity 2017–2019)
        int[] headerSizes = { 8, 0 };
        bool[] mipsStrippedOptions = { true, false };

        foreach (int headerSize in headerSizes)
        {
            int pos = basePos + headerSize;
            foreach (bool hasMipsStripped in mipsStrippedOptions)
            {
                int fmtOff = hasMipsStripped ? pos + 16 : pos + 12;
                int mipOff = fmtOff + 4;
                if (mipOff + 4 > raw.Length)
                    continue;

                int w = BitConverter.ToInt32(raw, pos);
                int h = BitConverter.ToInt32(raw, pos + 4);
                int completeSize = BitConverter.ToInt32(raw, pos + 8);
                int fmt = BitConverter.ToInt32(raw, fmtOff);
                int mips = BitConverter.ToInt32(raw, mipOff);

                if (w <= 0 || w > 16384 || h <= 0 || h > 16384 || completeSize <= 0)
                    continue;
                if (fmt <= 0 || !Enum.IsDefined(typeof(TextureFormat), fmt))
                    continue;
                if (mips < 1 || mips > 20)
                    continue;

                // 1) Try inline image data: [int32 len == completeSize][bytes...]
                for (int dOff = mipOff + 4; dOff + 4 <= raw.Length; dOff += 4)
                {
                    if (BitConverter.ToInt32(raw, dOff) != completeSize)
                        continue;
                    if ((long)dOff + 4 + completeSize > raw.Length)
                        continue;

                    rawTexBytes = new byte[completeSize];
                    Buffer.BlockCopy(raw, dOff + 4, rawTexBytes, 0, completeSize);
                    width = w;
                    height = h;
                    textureFormat = fmt;
                    mipCount = mips;
                    return true;
                }

                // 2) Try m_StreamData at the end of Texture2D: [int64 offset][int32 size == completeSize][int32 pathLen][utf8 path]
                for (int sOff = raw.Length - 20; sOff >= mipOff + 4; sOff--)
                {
                    int streamSize = BitConverter.ToInt32(raw, sOff + 8);
                    int pathLen = BitConverter.ToInt32(raw, sOff + 12);
                    if (streamSize != completeSize || pathLen <= 0 || pathLen > 260)
                        continue;
                    if (sOff + 16 + pathLen > raw.Length)
                        continue;

                    string streamPath = Encoding.UTF8.GetString(raw, sOff + 16, pathLen);
                    long streamOffset = BitConverter.ToInt64(raw, sOff);
                    if (streamOffset < 0)
                        continue;

                    string? dir = Path.GetDirectoryName(doc.FilePath);
                    if (string.IsNullOrEmpty(dir))
                        continue;

                    string resFile = Path.Combine(dir, Path.GetFileName(streamPath));
                    if (!File.Exists(resFile))
                        continue;

                    using var fs = new FileStream(resFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    if (streamOffset + streamSize > fs.Length)
                        continue;

                    rawTexBytes = new byte[streamSize];
                    fs.Seek(streamOffset, SeekOrigin.Begin);
                    fs.ReadExactly(rawTexBytes);
                    width = w;
                    height = h;
                    textureFormat = fmt;
                    mipCount = mips;
                    return true;
                }
            }
        }

        return false;
    }

    public bool AutoBackupOnSave { get; set; } = true;

    private void CreateBackupIfEnabled(string destination, bool? createBackupOverride = null)
    {
        bool shouldBackup = createBackupOverride ?? AutoBackupOnSave;
        if (!shouldBackup || !File.Exists(destination))
            return;

        string bakPath = destination + ".bak";
        if (!File.Exists(bakPath))
            File.Copy(destination, bakPath);
    }

    public void SaveDocument(OpenAssetsDocument doc, string? targetPath = null, bool? createBackupOverride = null)
    {
        lock (_managerLock)
        {
            if (doc.ContainerKind == UnityContainerKind.Unity3dBundle && doc.BundleInstance != null)
            {
                SaveBundleDocument(doc, targetPath, createBackupOverride);
                return;
            }

            string destination = string.IsNullOrWhiteSpace(targetPath)
                ? doc.FilePath
                : Path.GetFullPath(targetPath);

            CreateBackupIfEnabled(destination, createBackupOverride);
            FlushPendingAudioReplacements(doc, Path.GetDirectoryName(destination) ?? string.Empty);

            string tempPath = destination + ".assetsalad.tmp";
            bool unloaded = false;
            try
            {
                using (var fs = File.Create(tempPath))
                using (var writer = new AssetsFileWriter(fs))
                {
                    doc.Instance.file.Write(writer, 0);
                }

                bool overwritingSameFile = string.Equals(destination, doc.FilePath, StringComparison.OrdinalIgnoreCase);
                if (overwritingSameFile)
                {
                    _manager.UnloadAssetsFile(doc.Instance);
                    unloaded = true;
                }

                File.Move(tempPath, destination, overwrite: true);

                if (!overwritingSameFile)
                {
                    _manager.UnloadAssetsFile(doc.Instance);
                    unloaded = true;
                }

                var newInst = _manager.LoadAssetsFile(destination, loadDeps: false);
                doc.FilePath = destination;
                doc.Instance = newInst;
                doc.ModifiedFields.Clear();
                doc.PendingAudioReplacements.Clear();
                doc.PendingVideoReplacements.Clear();
                doc.ModifiedRawAssets.Clear();
                doc.RemovedAssets.Clear();
                doc.IsDirty = false;
                PopulateDocumentMetadataAndEntries(doc);
            }
            catch
            {
                // Keep the open tab alive if File.Move failed (e.g. file locked / Access Denied).
                if (unloaded && File.Exists(doc.FilePath))
                {
                    try
                    {
                        doc.Instance = _manager.LoadAssetsFile(doc.FilePath, loadDeps: false);
                    }
                    catch
                    {
                        // Ignore recovery failure and rethrow original error
                    }
                }
                throw;
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch { /* ignore cleanup failure */ }
                }
            }
        }
    }

    private void SaveBundleDocument(OpenAssetsDocument doc, string? targetPath, bool? createBackupOverride = null)
    {
        var bunInst = doc.BundleInstance!;
        string destination = string.IsNullOrWhiteSpace(targetPath)
            ? doc.FilePath
            : Path.GetFullPath(targetPath);

        CreateBackupIfEnabled(destination, createBackupOverride);
        FlushPendingAudioReplacements(doc, Path.GetDirectoryName(destination) ?? string.Empty);

        byte[] newAssetsBytes;
        using (var ms = new MemoryStream())
        using (var aw = new AssetsFileWriter(ms))
        {
            doc.Instance.file.Write(aw, 0);
            newAssetsBytes = ms.ToArray();
        }

        bunInst.file.BlockAndDirInfo.DirectoryInfos[doc.BundleEntryIndex].SetNewData(newAssetsBytes);

        string tempPath = destination + ".assetsalad.tmp";
        try
        {
            var compType = bunInst.originalCompression;
            if (compType != AssetBundleCompressionType.None)
            {
                string unpackedTmp = destination + ".assetsalad.unpacked.tmp";
                try
                {
                    using (var ufs = File.Create(unpackedTmp))
                    using (var uWriter = new AssetsFileWriter(ufs))
                    {
                        bunInst.file.Write(uWriter, 0);
                    }

                    var unpackedBundle = new AssetBundleFile();
                    using (var rfs = File.OpenRead(unpackedTmp))
                    using (var uReader = new AssetsFileReader(rfs))
                    {
                        unpackedBundle.Read(uReader);
                        using var outFs = File.Create(tempPath);
                        using var outWriter = new AssetsFileWriter(outFs);
                        unpackedBundle.Pack(outWriter, compType, true, null);
                    }
                    unpackedBundle.Close();
                }
                finally
                {
                    if (File.Exists(unpackedTmp))
                    {
                        try { File.Delete(unpackedTmp); } catch { /* ignore */ }
                    }
                }
            }
            else
            {
                using var fs = File.Create(tempPath);
                using var writer = new AssetsFileWriter(fs);
                bunInst.file.Write(writer, 0);
            }

            _manager.UnloadBundleFile(bunInst);
            File.Move(tempPath, destination, overwrite: true);

            var newBunInst = _manager.LoadBundleFile(destination, unpackIfPacked: true);
            var newAssetsInst = _manager.LoadAssetsFileFromBundle(newBunInst, doc.BundleEntryIndex, loadDeps: false);

            doc.FilePath = destination;
            doc.BundleInstance = newBunInst;
            doc.Instance = newAssetsInst;
            doc.ModifiedFields.Clear();
            doc.PendingAudioReplacements.Clear();
            doc.PendingVideoReplacements.Clear();
            doc.ModifiedRawAssets.Clear();
            doc.RemovedAssets.Clear();
            doc.IsDirty = false;
            PopulateDocumentMetadataAndEntries(doc);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* ignore */ }
            }
        }
    }

    public bool ImportAssetJson(OpenAssetsDocument doc, long pathId, string json, out string? error)
    {
        error = null;
        var root = GetAssetBaseField(doc, pathId);
        if (root == null)
        {
            error = "Asset has no TypeTree/ClassData schema.";
            return false;
        }

        if (!AssetJsonImporter.TryImportJson(root, json, out error))
            return false;

        CommitModifiedBaseField(doc, pathId, root);
        return true;
    }

    public bool CloneAsset(OpenAssetsDocument doc, long sourcePathId, out long newPathId, out string? error)
    {
        lock (_managerLock)
        {
            newPathId = 0;
            error = null;

            var srcInfo = doc.Instance.file.GetAssetInfo(sourcePathId);
            if (srcInfo == null)
            {
                error = $"Source asset #{sourcePathId} not found.";
                return false;
            }

            byte[] rawBytes = GetAssetRawBytes(doc, sourcePathId);
            long maxId = doc.Instance.file.AssetInfos.Count > 0
                ? doc.Instance.file.AssetInfos.Max(a => a.PathId)
                : 0;
            newPathId = maxId + 1;

            var clonedInfo = new AssetFileInfo
            {
                PathId = newPathId,
                TypeIdOrIndex = srcInfo.TypeIdOrIndex,
                TypeId = srcInfo.TypeId,
                ScriptTypeIndex = srcInfo.ScriptTypeIndex,
                Stripped = srcInfo.Stripped
            };
            clonedInfo.SetNewData(rawBytes);

            doc.Instance.file.Metadata.AssetInfos.Add(clonedInfo);
            doc.Instance.file.GenerateQuickLookup();

            string typeName = ResolveTypeName(doc.Instance.file, clonedInfo);
            string srcName = doc.Entries.FirstOrDefault(e => e.PathId == sourcePathId)?.Name ?? typeName;
            string clonedName = $"{srcName}_Clone";

            doc.Entries.Add(new AssetEntry
            {
                PathId = newPathId,
                TypeId = clonedInfo.TypeId,
                ScriptIndex = clonedInfo.ScriptTypeIndex,
                TypeName = typeName,
                Name = clonedName,
                OriginalName = clonedName,
                ByteSize = (uint)rawBytes.Length,
                OriginalByteSize = (uint)rawBytes.Length,
                ByteOffset = 0,
                HasTypeTree = doc.HasTypeTree || _manager.ClassDatabase != null,
                IsModified = true
            });

            doc.ModifiedRawAssets.Add(newPathId);
            doc.IsDirty = true;
            return true;
        }
    }

    public int EnsureExternalFileId(OpenAssetsDocument sourceDoc, OpenAssetsDocument targetDoc)
    {
        if (ReferenceEquals(sourceDoc, targetDoc))
            return 0;

        string srcKey = SceneViewerService.GetDocKey(sourceDoc);
        string tgtKey = SceneViewerService.GetDocKey(targetDoc);
        if (string.Equals(srcKey, tgtKey, StringComparison.OrdinalIgnoreCase))
            return 0;

        lock (_managerLock)
        {
            string targetFileName = targetDoc.BundleInstance != null && !string.IsNullOrEmpty(targetDoc.BundleEntryName)
                ? Path.GetFileName(targetDoc.BundleEntryName)
                : Path.GetFileName(targetDoc.FilePath);

            var externals = sourceDoc.Instance.file.Metadata.Externals;
            for (int i = 0; i < externals.Count; i++)
            {
                string existingName = Path.GetFileName(externals[i].PathName ?? string.Empty);
                if (string.Equals(existingName, targetFileName, StringComparison.OrdinalIgnoreCase))
                    return i + 1;
            }

            string pathName = targetFileName;
            if (sourceDoc.BundleInstance != null && targetDoc.BundleInstance != null &&
                ReferenceEquals(sourceDoc.BundleInstance, targetDoc.BundleInstance))
            {
                foreach (var ext in externals)
                {
                    string ep = ext.PathName ?? string.Empty;
                    if (ep.StartsWith("archive:/", StringComparison.OrdinalIgnoreCase))
                    {
                        int lastSlash = ep.LastIndexOf('/');
                        if (lastSlash >= 0)
                        {
                            pathName = ep[..(lastSlash + 1)] + targetFileName;
                            break;
                        }
                    }
                }
            }

            externals.Add(new AssetsFileExternal
            {
                VirtualAssetPathName = string.Empty,
                Guid = new GUID128(),
                Type = AssetsFileExternalType.Normal,
                PathName = pathName,
                OriginalPathName = pathName
            });
            sourceDoc.IsDirty = true;
            return externals.Count;
        }
    }

    public bool TryCreateAsset(
        OpenAssetsDocument doc,
        int classId,
        string? initialName,
        Action<AssetTypeValueField>? configure,
        out long newPathId,
        out AssetTypeValueField? createdField,
        out string? error)
    {
        newPathId = 0;
        createdField = null;
        error = null;

        lock (_managerLock)
        {
            try
            {
                if (_manager.ClassPackage != null && !string.IsNullOrEmpty(doc.UnityVersion) &&
                    (_manager.ClassDatabase == null || !string.Equals(_loadedClassDbVersion, doc.UnityVersion, StringComparison.OrdinalIgnoreCase)))
                {
                    TryLoadClassDbForVersion(doc.UnityVersion);
                }

                var file = doc.Instance.file;
                bool hasTypeTree = file.Metadata.FindTypeTreeTypeByID(classId) != null;
                if (!hasTypeTree && _manager.ClassDatabase == null)
                {
                    error = "ClassDatabase (.tpk) is not loaded for this Unity version.";
                    return false;
                }

                long maxId = 0;
                foreach (var a in file.AssetInfos)
                {
                    if (a.PathId > maxId)
                        maxId = a.PathId;
                }
                foreach (var e in doc.Entries)
                {
                    if (e.PathId > maxId)
                        maxId = e.PathId;
                }
                newPathId = maxId + 1;

                // AssetFileInfo.Create must run BEFORE CreateValueBaseField so TypeTreeEnabled files
                // get the new TypeTreeType appended before template lookup runs.
                var info = AssetFileInfo.Create(file, newPathId, classId, _manager.ClassDatabase, false);
                if (info == null)
                {
                    error = $"Failed to create AssetFileInfo for ClassID {classId}.";
                    return false;
                }

                createdField = _manager.CreateValueBaseField(doc.Instance, classId);
                if (createdField == null || createdField.IsDummy)
                {
                    var tpl = _manager.GetTemplateBaseField(doc.Instance, info);
                    if (tpl != null)
                        createdField = ValueBuilder.DefaultValueFieldFromTemplate(tpl);
                }

                if (createdField == null || createdField.IsDummy)
                {
                    error = $"Failed to construct template value field for ClassID {classId}.";
                    return false;
                }

                if (!string.IsNullOrEmpty(initialName) && !createdField["m_Name"].IsDummy)
                    createdField["m_Name"].AsString = initialName;

                configure?.Invoke(createdField);

                byte[] bytes = createdField.WriteToByteArray();
                info.SetNewData(bytes);

                file.Metadata.AssetInfos.Add(info);
                file.GenerateQuickLookup();

                string typeName = ResolveTypeName(file, info);
                string displayName = !createdField["m_Name"].IsDummy && !string.IsNullOrWhiteSpace(createdField["m_Name"].AsString)
                    ? createdField["m_Name"].AsString!
                    : $"<{typeName} #{newPathId}>";

                doc.Entries.Add(new AssetEntry
                {
                    PathId = newPathId,
                    TypeId = info.TypeId,
                    ScriptIndex = info.ScriptTypeIndex,
                    TypeName = typeName,
                    Name = displayName,
                    OriginalName = displayName,
                    ByteSize = (uint)bytes.Length,
                    OriginalByteSize = 0,
                    ByteOffset = 0,
                    HasTypeTree = true,
                    IsModified = true
                });

                doc.ModifiedFields[newPathId] = createdField;
                doc.IsDirty = true;
                return true;
            }
            catch (Exception ex)
            {
                newPathId = 0;
                createdField = null;
                error = ex.Message;
                return false;
            }
        }
    }

    public IReadOnlyList<OpenAssetsDocument> GetAllLoadedDocuments()
    {
        lock (_managerLock)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<OpenAssetsDocument>();
            foreach (var d in _openDocs.Values)
            {
                if (IsDocumentReadable(d) && seen.Add(SceneViewerService.GetDocKey(d)))
                    list.Add(d);
            }
            foreach (var d in _externalDocs.Values)
            {
                if (IsDocumentReadable(d) && seen.Add(SceneViewerService.GetDocKey(d)))
                    list.Add(d);
            }
            return list;
        }
    }

    public IReadOnlyList<OpenAssetsDocument> GetDirtyDocuments()
    {
        lock (_managerLock)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<OpenAssetsDocument>();
            foreach (var d in _openDocs.Values)
            {
                if (d.IsDirty && IsDocumentReadable(d) && seen.Add(SceneViewerService.GetDocKey(d)))
                    list.Add(d);
            }
            foreach (var d in _externalDocs.Values)
            {
                if (d.IsDirty && IsDocumentReadable(d) && seen.Add(SceneViewerService.GetDocKey(d)))
                    list.Add(d);
            }
            return list;
        }
    }

    public void PreloadReferencedExternals(OpenAssetsDocument doc)
    {
        int count;
        lock (_managerLock)
            count = doc.Instance.file.Metadata.Externals.Count;

        for (int i = 1; i <= count; i++)
            TryResolveExternalDocument(doc, i, out _);
    }

    public bool TryDecodeAudioWav(OpenAssetsDocument doc, long pathId, out byte[] wavBytes, out string? error)
    {
        wavBytes = Array.Empty<byte>();
        error = null;

        if (doc.PendingAudioReplacements.TryGetValue(pathId, out var pending))
            return AudioExportService.TryDecodeFsb5ToWav(pending.Fsb5Bytes, out wavBytes, out error);

        var root = GetAssetBaseField(doc, pathId);
        if (root == null)
        {
            error = "AudioClip has no TypeTree/ClassData schema.";
            return false;
        }
        return AudioExportService.TryExportWav(doc, root, out wavBytes, out error);
    }

    public bool TryGetAudioRaw(OpenAssetsDocument doc, long pathId, out byte[] rawBytes, out string ext, out string? error)
    {
        rawBytes = Array.Empty<byte>();
        ext = ".fsb";
        error = null;

        if (doc.PendingAudioReplacements.TryGetValue(pathId, out var pending))
        {
            rawBytes = pending.Fsb5Bytes;
            ext = ".fsb";
            return true;
        }

        var root = GetAssetBaseField(doc, pathId);
        if (root == null)
        {
            error = "AudioClip has no TypeTree/ClassData schema.";
            return false;
        }
        return AudioExportService.TryExportAudio(doc, root, out rawBytes, out ext, out error);
    }

    public bool ReplaceAudioFromFile(OpenAssetsDocument doc, long pathId, string audioFilePath, out string? error)
    {
        error = null;
        var root = GetAssetBaseField(doc, pathId);
        if (root == null)
        {
            error = "AudioClip has no TypeTree/ClassData schema.";
            return false;
        }

        if (!AudioImportService.TryConvertToFsb5Pcm16(
                audioFilePath,
                out byte[] fsb5Bytes,
                out int sampleRate,
                out int channels,
                out float durationSeconds,
                out error))
        {
            return false;
        }

        if (!root["m_Channels"].IsDummy) root["m_Channels"].AsInt = channels;
        if (!root["m_Frequency"].IsDummy) root["m_Frequency"].AsInt = sampleRate;
        if (!root["m_BitsPerSample"].IsDummy) root["m_BitsPerSample"].AsInt = 16;
        if (!root["m_Length"].IsDummy) root["m_Length"].AsFloat = durationSeconds;
        if (!root["m_CompressionFormat"].IsDummy) root["m_CompressionFormat"].AsInt = 0; // PCM

        string targetResource = Path.GetFileNameWithoutExtension(doc.FilePath) + ".resource";
        var resField = root["m_Resource"];
        if (!resField.IsDummy)
        {
            string existingSource = resField["m_Source"].AsString ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(existingSource))
                targetResource = Path.GetFileName(existingSource);
        }

        doc.PendingAudioReplacements[pathId] = new PendingAudioReplacement(
            fsb5Bytes,
            sampleRate,
            channels,
            durationSeconds,
            targetResource);

        CommitModifiedBaseField(doc, pathId, root);
        return true;
    }

    public bool ReplaceTextureFromImage(OpenAssetsDocument doc, long pathId, string imagePath, out string? error)
        => ReplaceTextureFromImage(doc, pathId, imagePath, TextureFormat.RGBA32, out error);

    public bool ReplaceTextureFromImage(OpenAssetsDocument doc, long pathId, string imagePath, TextureFormat format, out string? error)
    {
        error = null;
        try
        {
            ImageResult img;
            using (var fs = File.OpenRead(imagePath))
            {
                img = ImageResult.FromStream(fs, ColorComponents.RedGreenBlueAlpha);
            }
            return ReplaceTextureFromRgba(doc, pathId, img.Data, img.Width, img.Height, format, out error);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool ReplaceTextureFromRgba(
        OpenAssetsDocument doc,
        long pathId,
        byte[] rgbaData,
        int width,
        int height,
        TextureFormat format,
        out string? error)
    {
        error = null;
        var root = GetAssetBaseField(doc, pathId);
        if (root == null)
        {
            error = "Texture2D has no TypeTree/ClassData schema.";
            return false;
        }

        try
        {
            var texFile = TextureFile.ReadTextureFile(root);
            texFile.EncodeTextureRaw(rgbaData, width, height, format, 1, 100, useBgra: false);
            texFile.m_StreamData = new TextureFile.StreamingInfo
            {
                path = string.Empty,
                offset = 0,
                size = 0
            };
            texFile.WriteTo(root);
            CommitModifiedBaseField(doc, pathId, root);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool TryExportSingleAsset(
        OpenAssetsDocument doc,
        AssetEntry entry,
        out byte[] data,
        out string extension,
        out string categoryFolder,
        out bool isRawFallback)
    {
        data = Array.Empty<byte>();
        extension = ".bin";
        categoryFolder = SanitizeFileName(entry.TypeName);
        isRawFallback = true;

        string type = entry.TypeName;

        try
        {
            if (string.Equals(type, "Texture2D", StringComparison.OrdinalIgnoreCase))
            {
                categoryFolder = "Textures";
                if (TryDecodeTexturePng(doc, entry.PathId, out byte[] png, out _, out _, out _))
                {
                    data = png;
                    extension = ".png";
                    isRawFallback = false;
                    return true;
                }
            }
            else if (string.Equals(type, "Sprite", StringComparison.OrdinalIgnoreCase))
            {
                categoryFolder = "Sprites";
                if (AssetObjectService.TryReadSprite(this, doc, entry.PathId, out var spriteInfo, out _) &&
                    spriteInfo?.CroppedPngBytes is { Length: > 0 } spritePng)
                {
                    data = spritePng;
                    extension = ".png";
                    isRawFallback = false;
                    return true;
                }

                var spriteField = GetAssetBaseField(doc, entry.PathId);
                if (spriteField != null)
                {
                    data = Encoding.UTF8.GetBytes(AssetJsonExporter.SerializeToJson(spriteField));
                    extension = ".json";
                    isRawFallback = false;
                    return true;
                }
            }
            else if (string.Equals(type, "AudioClip", StringComparison.OrdinalIgnoreCase))
            {
                categoryFolder = "Sounds";
                if (TryDecodeAudioWav(doc, entry.PathId, out byte[] wavBytes, out _))
                {
                    data = wavBytes;
                    extension = ".wav";
                    isRawFallback = false;
                    return true;
                }

                if (TryGetAudioRaw(doc, entry.PathId, out byte[] rawAudio, out string rawExt, out _))
                {
                    data = rawAudio;
                    extension = rawExt;
                    isRawFallback = true;
                    return true;
                }
            }
            else if (string.Equals(type, "Mesh", StringComparison.OrdinalIgnoreCase))
            {
                categoryFolder = "Meshes";
                var field = GetAssetBaseField(doc, entry.PathId);
                if (field != null && MeshExportService.TryExportObj(doc, field, out string obj, out _))
                {
                    data = Encoding.UTF8.GetBytes(obj);
                    extension = ".obj";
                    isRawFallback = false;
                    return true;
                }
            }
            else if (string.Equals(type, "AnimationClip", StringComparison.OrdinalIgnoreCase))
            {
                categoryFolder = "Animations";
                var field = GetAssetBaseField(doc, entry.PathId);
                if (field != null)
                {
                    data = Encoding.UTF8.GetBytes(AssetJsonExporter.SerializeToJson(field));
                    extension = ".anim.json";
                    isRawFallback = false;
                    return true;
                }
            }
            else if (string.Equals(type, "TextAsset", StringComparison.OrdinalIgnoreCase))
            {
                categoryFolder = "TextAssets";
                if (TryGetTextAssetContent(doc, entry.PathId, out string text))
                {
                    data = Encoding.UTF8.GetBytes(text);
                    extension = ".txt";
                    isRawFallback = false;
                    return true;
                }
            }
            else if (string.Equals(type, "Font", StringComparison.OrdinalIgnoreCase))
            {
                categoryFolder = "Fonts";
                if (AssetObjectService.TryReadFont(this, doc, entry.PathId, out var fontInfo, out byte[] fontBytes) &&
                    fontInfo != null)
                {
                    if (fontBytes.Length > 0)
                    {
                        data = fontBytes;
                        extension = fontInfo.Extension;
                        isRawFallback = false;
                        return true;
                    }

                    var fontField = GetAssetBaseField(doc, entry.PathId);
                    if (fontField != null)
                    {
                        data = Encoding.UTF8.GetBytes(AssetJsonExporter.SerializeToJson(fontField));
                        extension = ".json";
                        isRawFallback = false;
                        return true;
                    }
                }
            }
            else if (string.Equals(type, "VideoClip", StringComparison.OrdinalIgnoreCase))
            {
                categoryFolder = "Videos";
                if (AssetObjectService.TryReadVideoClip(this, doc, entry.PathId, out var vidInfo, out byte[] vidBytes, out _) &&
                    vidInfo != null && vidBytes.Length > 0)
                {
                    data = vidBytes;
                    extension = vidInfo.Extension;
                    isRawFallback = false;
                    return true;
                }

                var vidField = GetAssetBaseField(doc, entry.PathId);
                if (vidField != null)
                {
                    data = Encoding.UTF8.GetBytes(AssetJsonExporter.SerializeToJson(vidField));
                    extension = ".json";
                    isRawFallback = false;
                    return true;
                }
            }
            else if (string.Equals(type, "Shader", StringComparison.OrdinalIgnoreCase))
            {
                categoryFolder = "Shaders";
                if (AssetObjectService.TryReadShader(this, doc, entry.PathId, out var shaderInfo) && shaderInfo != null)
                {
                    data = Encoding.UTF8.GetBytes(shaderInfo.SummaryText);
                    extension = ".shader.txt";
                    isRawFallback = false;
                    return true;
                }
            }
            else if (string.Equals(type, "Material", StringComparison.OrdinalIgnoreCase))
            {
                categoryFolder = "Materials";
                var field = GetAssetBaseField(doc, entry.PathId);
                if (field != null)
                {
                    data = Encoding.UTF8.GetBytes(AssetJsonExporter.SerializeToJson(field));
                    extension = ".mat.json";
                    isRawFallback = false;
                    return true;
                }
            }
            else
            {
                var field = GetAssetBaseField(doc, entry.PathId);
                if (field != null)
                {
                    data = Encoding.UTF8.GetBytes(AssetJsonExporter.SerializeToJson(field));
                    extension = ".json";
                    isRawFallback = false;
                    return true;
                }
            }
        }
        catch
        {
            // Fall through to raw binary fallback
        }

        // Raw binary fallback for any asset without schema or failed decode
        data = GetAssetRawBytes(doc, entry.PathId);
        extension = ".bin";
        isRawFallback = true;
        return true;
    }

    public BatchExportResult ExportAllMedia(
        OpenAssetsDocument doc,
        string outputDirectory,
        IProgress<(int Current, int Total, string CurrentLabel)>? progress = null,
        CancellationToken cancellationToken = default,
        IReadOnlyList<AssetEntry>? entriesOverride = null)
    {
        Directory.CreateDirectory(outputDirectory);
        var result = new BatchExportResult();
        var createdDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        IReadOnlyList<AssetEntry> sourceEntries = entriesOverride ?? doc.Entries;
        int totalToExport = 0;
        foreach (var e in sourceEntries)
        {
            if (!e.IsRemoved)
                totalToExport++;
        }

        int processed = 0;
        int reportStep = totalToExport > 500 ? 10 : (totalToExport > 100 ? 5 : 1);

        foreach (var entry in sourceEntries)
        {
            if (entry.IsRemoved)
                continue;

            if (cancellationToken.IsCancellationRequested)
                break;

            processed++;
            if (progress != null && (processed == 1 || processed == totalToExport || processed % reportStep == 0))
            {
                progress.Report((processed, totalToExport, $"{entry.TypeName} • {entry.Name} (#{entry.PathId})"));
            }

            result.TotalAssets++;
            bool isTex = string.Equals(entry.TypeName, "Texture2D", StringComparison.OrdinalIgnoreCase);
            bool isMesh = string.Equals(entry.TypeName, "Mesh", StringComparison.OrdinalIgnoreCase);
            bool isAudio = string.Equals(entry.TypeName, "AudioClip", StringComparison.OrdinalIgnoreCase);

            if (isTex) result.TexturesTotal++;
            else if (isMesh) result.MeshesTotal++;
            else if (isAudio) result.SoundsTotal++;

            try
            {
                TryExportSingleAsset(doc, entry, out byte[] data, out string ext, out string folder, out bool isRawFallback);

                string targetDir = Path.Combine(outputDirectory, folder);
                if (createdDirs.Add(targetDir))
                    Directory.CreateDirectory(targetDir);
                string safeName = SanitizeFileName(entry.Name);
                string outPath = Path.Combine(targetDir, $"{safeName}_{entry.PathId}{ext}");
                File.WriteAllBytes(outPath, data);

                result.ExportedAssets++;
                if (isRawFallback)
                {
                    result.RawFallbackCount++;
                }
                else
                {
                    if (isTex) result.TexturesExported++;
                    else if (isMesh) result.MeshesExported++;
                    else if (isAudio) result.SoundsExported++;
                    else if (string.Equals(entry.TypeName, "Sprite", StringComparison.OrdinalIgnoreCase)) result.SpritesExported++;
                    else if (string.Equals(entry.TypeName, "AnimationClip", StringComparison.OrdinalIgnoreCase)) result.AnimationsExported++;
                    else if (string.Equals(entry.TypeName, "TextAsset", StringComparison.OrdinalIgnoreCase)) result.TextsExported++;
                    else if (string.Equals(entry.TypeName, "Font", StringComparison.OrdinalIgnoreCase)) result.FontsExported++;
                    else result.OtherExported++;
                }
            }
            catch (Exception ex)
            {
                result.Errors.Add($"{entry.TypeName} '{entry.Name}' (#{entry.PathId}): {ex.Message}");
            }
        }

        return result;
    }

    private static string SanitizeFileName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "asset" : name;
    }

    private void FlushPendingAudioReplacements(OpenAssetsDocument doc, string targetDir)
    {
        foreach (var (pathId, pending) in doc.PendingAudioReplacements)
        {
            var root = GetAssetBaseField(doc, pathId);
            if (root == null) continue;

            string resPath = Path.Combine(targetDir, Path.GetFileName(pending.TargetResourceName));
            long offset = AppendToResourceFile(resPath, pending.Fsb5Bytes);

            var resField = root["m_Resource"];
            if (!resField.IsDummy)
            {
                resField["m_Source"].AsString = Path.GetFileName(pending.TargetResourceName);
                resField["m_Offset"].AsULong = (ulong)offset;
                resField["m_Size"].AsULong = (ulong)pending.Fsb5Bytes.Length;
            }
            else if (!root["m_AudioData"].IsDummy)
            {
                root["m_AudioData"].AsByteArray = pending.Fsb5Bytes;
            }

            CommitModifiedBaseField(doc, pathId, root);
        }

        foreach (var (pathId, pending) in doc.PendingVideoReplacements)
        {
            var root = GetAssetBaseField(doc, pathId);
            if (root == null) continue;

            string resPath = Path.Combine(targetDir, Path.GetFileName(pending.TargetResourceName));
            long offset = AppendToResourceFile(resPath, pending.VideoBytes);

            var extRes = root["m_ExternalResources"];
            if (!extRes.IsDummy)
            {
                extRes["m_Source"].AsString = Path.GetFileName(pending.TargetResourceName);
                extRes["m_Offset"].AsULong = (ulong)offset;
                extRes["m_Size"].AsULong = (ulong)pending.VideoBytes.Length;
            }

            CommitModifiedBaseField(doc, pathId, root);
        }
    }

    private static long AppendToResourceFile(string resPath, byte[] bytes)
    {
        using var fs = new FileStream(resPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        fs.Seek(0, SeekOrigin.End);
        long rem = fs.Position % 16;
        if (rem != 0)
        {
            int pad = (int)(16 - rem);
            fs.Write(new byte[pad], 0, pad);
        }
        long offset = fs.Position;
        fs.Write(bytes, 0, bytes.Length);
        return offset;
    }

    public void Dispose()
    {
        lock (_managerLock)
        {
            _manager.MonoTempGenerator?.Dispose();
            _manager.MonoTempGenerator = null;
            _openDocs.Clear();
            _externalDocs.Clear();
            _rootDocs.Clear();
            _loadedClassDbVersion = null;
            _manager.UnloadAll(unloadClassData: true);
        }
    }
}

public sealed class BatchExportResult
{
    public int TotalAssets { get; set; }
    public int ExportedAssets { get; set; }
    public int TexturesTotal { get; set; }
    public int TexturesExported { get; set; }
    public int SpritesExported { get; set; }
    public int MeshesTotal { get; set; }
    public int MeshesExported { get; set; }
    public int SoundsTotal { get; set; }
    public int SoundsExported { get; set; }
    public int AnimationsExported { get; set; }
    public int TextsExported { get; set; }
    public int FontsExported { get; set; }
    public int OtherExported { get; set; }
    public int RawFallbackCount { get; set; }
    public List<string> Errors { get; } = new();
}
