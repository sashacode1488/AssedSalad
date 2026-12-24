using System.Collections.Concurrent;
using System.Globalization;
using AssetSalad.Core.Models;
using AssetsTools.NET;
using Mono.Cecil;

namespace AssetSalad.Core.Services;

public enum ScriptBackendKind
{
    Unknown,
    Mono,
    IL2Cpp
}

public enum ScriptCandidateSource
{
    SceneGameObjects,
    Assets
}

public sealed record ScriptBackendStatus(
    ScriptBackendKind Kind,
    bool CanEditReferences,
    string StatusMessage,
    string? ManagedDirectory);

public sealed record PPtrTargetInfo(
    string DisplayText,
    OpenAssetsDocument? TargetDoc,
    long TargetPathId,
    string TargetTypeName,
    string TargetName,
    OpenAssetsDocument? GameObjectDoc,
    long GameObjectPathId);

public sealed class ScriptFieldEntry
{
    public string FieldName { get; init; } = string.Empty;
    public string TypeName { get; set; } = string.Empty;
    public string ValueText { get; set; } = string.Empty;
    public string FullValueText { get; set; } = string.Empty;
    public bool IsPPtr { get; init; }
    public string ExpectedTypeName { get; init; } = "Object";
    public int[] PathIndices { get; init; } = Array.Empty<int>();
    public PPtrTargetInfo? Reference { get; set; }
    public List<ScriptFieldEntry> Children { get; } = new();
    public bool IsTruncated { get; set; }
    public bool IsNotStoredInAsset { get; set; }
    public int TotalChildrenCount { get; set; }
}

public sealed record MonoScriptClassInfo(
    bool ManagedDirFound,
    bool DllFound,
    bool ClassFound,
    int SerializedFieldCount);

public sealed record GameObjectComponentSummary(
    OpenAssetsDocument OwnerDoc,
    long PathId,
    int FileId,
    string TypeName,
    string DisplayName,
    bool IsEnabled,
    bool IsUnresolved,
    MonoScriptMetadata? ScriptMetadata);

public sealed record ScriptReferenceCandidate(
    string Kind,
    OpenAssetsDocument Doc,
    long PathId,
    string Name,
    string TypeName,
    string LocationLabel,
    string Label);

/// <summary>
/// Reads GameObject component data and MonoBehaviour serialized fields, and applies object reference (PPtr)
/// changes on Mono projects only. Uses AssetsTools TypeTree / MonoCecil base fields and CommitBaseField.
/// </summary>
public static class ScriptFieldService
{
    private const int MaxFieldDepth = 6;

    private static readonly HashSet<string> MonoBaseFieldNames = new(StringComparer.Ordinal)
    {
        "m_GameObject", "m_Enabled", "m_Script", "m_Name"
    };

    private static readonly HashSet<string> KnownNonScriptUnityTypes = new(StringComparer.Ordinal)
    {
        "GameObject", "Texture", "Texture2D", "Texture3D", "RenderTexture", "Cubemap", "Material", "Mesh",
        "AudioClip", "AudioMixer", "AudioMixerGroup", "Sprite", "SpriteAtlas", "Shader", "ComputeShader",
        "Font", "TextAsset", "Binary2TextAsset", "AnimationClip", "AnimatorController", "RuntimeAnimatorController",
        "AnimatorOverrideController", "Avatar", "AvatarMask", "AssetBundle", "PhysicMaterial", "PhysicsMaterial",
        "PhysicsMaterial2D", "LightmapParameters", "LightingSettings", "SceneAsset", "PrefabInstance",
        "MonoScript", "MonoManager", "Camera", "Light", "Transform", "RectTransform", "MeshFilter",
        "MeshRenderer", "SkinnedMeshRenderer", "SpriteRenderer", "Rigidbody", "Rigidbody2D", "Joint",
        "BoxCollider", "SphereCollider", "CapsuleCollider", "MeshCollider", "BoxCollider2D", "CircleCollider2D",
        "ParticleSystem", "ParticleSystemRenderer", "LineRenderer", "TrailRenderer", "Animator", "Animation",
        "Canvas", "CanvasRenderer", "CanvasGroup", "RectOffset", "Terrain", "TerrainData", "AudioSource",
        "AudioListener", "ReflectionProbe", "LightProbeGroup", "OcclusionArea", "NavMeshAgent", "NavMeshObstacle"
    };

    private sealed class ResolveCache
    {
        public readonly Dictionary<OpenAssetsDocument, Dictionary<long, AssetEntry?>> EntriesByDoc = new();
        public readonly Dictionary<string, PPtrTargetInfo> PPtrByKey = new(StringComparer.Ordinal);
        public readonly Dictionary<string, MonoScriptMetadata?> ScriptMetaByKey = new(StringComparer.Ordinal);

        public AssetEntry? FindEntry(OpenAssetsDocument doc, long pathId)
        {
            if (!EntriesByDoc.TryGetValue(doc, out var map))
            {
                map = new Dictionary<long, AssetEntry?>();
                foreach (var e in doc.Entries)
                    map[e.PathId] = e;
                EntriesByDoc[doc] = map;
            }
            return map.TryGetValue(pathId, out var entry) ? entry : null;
        }
    }

    public static ScriptBackendStatus GetScriptBackendStatus(
        AssetsFileService service,
        OpenAssetsDocument mbDoc,
        MonoScriptMetadata? scriptMeta)
    {
        string? relatedPath = scriptMeta?.ScriptDoc.FilePath;
        if (HasIl2CppMarkers(mbDoc.FilePath) || HasIl2CppMarkers(relatedPath))
        {
            return new ScriptBackendStatus(
                ScriptBackendKind.IL2Cpp,
                false,
                "IL2CPP build: assigning or changing script object references works only on Mono projects.",
                null);
        }

        string? managedDir = AssetsFileService.FindManagedDirectoryUpwards(mbDoc.FilePath)
            ?? AssetsFileService.FindManagedDirectoryUpwards(relatedPath);

        if (managedDir == null)
        {
            return new ScriptBackendStatus(
                ScriptBackendKind.Unknown,
                false,
                "Mono Managed folder not found near opened files: script reference editing needs a Mono project.",
                null);
        }

        service.EnsureMonoTempGeneratorForDocument(mbDoc, scriptMeta?.ScriptDoc.FilePath);
        return new ScriptBackendStatus(
            ScriptBackendKind.Mono,
            true,
            "Mono project: object references on scripts can be assigned or changed.",
            managedDir);
    }

    private static bool HasIl2CppMarkers(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        try
        {
            Il2CppDecompilerService.TryFindIl2CppFiles(filePath, out var bin, out var meta);
            return bin != null || meta != null;
        }
        catch
        {
            return false;
        }
    }

    public static List<GameObjectComponentSummary> GetGameObjectComponents(
        AssetsFileService service,
        OpenAssetsDocument goDoc,
        long goPathId)
    {
        var result = new List<GameObjectComponentSummary>();
        var root = service.GetAssetBaseField(goDoc, goPathId);
        if (root == null) return result;

        var compField = root["m_Component"];
        if (compField.IsDummy) return result;
        var arr = compField["Array"];
        var items = !arr.IsDummy ? arr.Children : compField.Children;
        if (items == null) return result;

        foreach (var item in items)
        {
            if (item.IsDummy) continue;
            var ptr = item["component"];
            if (ptr.IsDummy) ptr = item["second"];
            if (ptr.IsDummy) continue;

            int fileId = ptr["m_FileID"].IsDummy ? 0 : ptr["m_FileID"].AsInt;
            long compId = ptr["m_PathID"].IsDummy ? 0 : ptr["m_PathID"].AsLong;
            if (compId == 0) continue;

            OpenAssetsDocument? compDoc = fileId == 0 ? goDoc : ResolveExternalDocSafe(service, goDoc, fileId);
            bool unresolved = compDoc == null;
            string typeName = "Component";
            if (compDoc != null)
            {
                var entry = compDoc.Entries.FirstOrDefault(e => e.PathId == compId && !e.IsRemoved);
                if (entry != null)
                    typeName = entry.TypeName;
            }

            MonoScriptMetadata? meta = null;
            bool isEnabled = true;
            string displayName = typeName;

            if (string.Equals(typeName, "MonoBehaviour", StringComparison.Ordinal) && compDoc != null && !unresolved)
            {
                if (MonoScriptDecompilerService.TryReadMonoScriptMetadata(
                        service, compDoc, compId, "MonoBehaviour", out meta, out _))
                {
                    if (meta != null)
                    {
                        isEnabled = meta.IsEnabled;
                        displayName = meta.FullTypeName;
                    }
                }
                else
                {
                    var mbRoot = service.GetAssetBaseField(compDoc, compId);
                    var en = mbRoot?["m_Enabled"];
                    if (en != null && !en.IsDummy && en.Value != null)
                    {
                        isEnabled = en.Value.ValueType switch
                        {
                            AssetValueType.Bool => en.AsBool,
                            AssetValueType.UInt8 => en.AsByte != 0,
                            AssetValueType.Int8 => en.AsSByte != 0,
                            AssetValueType.Int32 => en.AsInt != 0,
                            _ => true
                        };
                    }
                    displayName = $"MonoBehaviour #{compId}";
                }
            }

            result.Add(new GameObjectComponentSummary(
                compDoc ?? goDoc,
                compId,
                fileId,
                typeName,
                displayName,
                isEnabled,
                unresolved,
                meta));
        }

        return result;
    }

    public static List<ScriptFieldEntry> ReadScriptFields(
        AssetsFileService service,
        OpenAssetsDocument mbDoc,
        long mbPathId,
        bool ensureMonoSchema,
        int maxItemsPerContainer = 64)
        => ReadScriptFields(service, mbDoc, mbPathId, ensureMonoSchema, out _, maxItemsPerContainer);

    public static List<ScriptFieldEntry> ReadScriptFields(
        AssetsFileService service,
        OpenAssetsDocument mbDoc,
        long mbPathId,
        bool ensureMonoSchema,
        out int missingTrailingFields,
        int maxItemsPerContainer = 64)
    {
        missingTrailingFields = 0;
        if (ensureMonoSchema)
            service.EnsureMonoTempGeneratorForDocument(mbDoc);

        var result = new List<ScriptFieldEntry>();
        var root = service.GetAssetBaseField(mbDoc, mbPathId, out missingTrailingFields);
        if (root?.Children == null) return result;

        int readableChildLimit = root.Children.Count - Math.Max(0, missingTrailingFields);
        var cache = new ResolveCache();
        for (int i = 0; i < root.Children.Count; i++)
        {
            var child = root.Children[i];
            string name = child.FieldName ?? string.Empty;
            if (MonoBaseFieldNames.Contains(name)) continue;
            var entry = BuildFieldEntry(service, mbDoc, child, name, new[] { i }, maxItemsPerContainer, 0, cache);
            if (i >= readableChildLimit)
                entry.IsNotStoredInAsset = true;
            result.Add(entry);
        }

        if (ensureMonoSchema && result.Count > 0)
        {
            var clrTypes = TryReadMonoFieldClrTypes(service, mbDoc, mbPathId);
            if (clrTypes != null)
            {
                foreach (var entry in result)
                {
                    if (!clrTypes.TryGetValue(entry.FieldName, out string? clrType)) continue;
                    if (clrType == "System.Boolean" && string.Equals(entry.TypeName, "UInt8", StringComparison.OrdinalIgnoreCase))
                    {
                        entry.TypeName = "bool";
                        if (entry.ValueText == "1") { entry.ValueText = "true"; entry.FullValueText = "true"; }
                        else if (entry.ValueText == "0") { entry.ValueText = "false"; entry.FullValueText = "false"; }
                    }
                }
            }
        }
        return result;
    }

    private static readonly ConcurrentDictionary<string, Dictionary<string, string>> FieldClrTypeCache =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly ConcurrentDictionary<string, MonoScriptClassInfo> MonoClassInfoCache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Checks whether the script's managed class and DLL can be found and how many serialized fields it declares.
    /// Used to tell apart a script with simply no serialized fields from a missing DLL or class.
    /// </summary>
    public static MonoScriptClassInfo InspectMonoScriptClass(
        AssetsFileService service,
        OpenAssetsDocument mbDoc,
        long mbPathId)
    {
        try
        {
            if (!MonoScriptDecompilerService.TryReadMonoScriptMetadata(
                    service, mbDoc, mbPathId, "MonoBehaviour", out var meta, out _) || meta == null)
                return new MonoScriptClassInfo(false, false, false, 0);

            string? managedDir = AssetsFileService.FindManagedDirectoryUpwards(mbDoc.FilePath)
                ?? AssetsFileService.FindManagedDirectoryUpwards(meta.ScriptDoc.FilePath);
            if (managedDir == null)
                return new MonoScriptClassInfo(false, false, false, 0);

            string asmName = string.IsNullOrWhiteSpace(meta.AssemblyName) ? "Assembly-CSharp.dll" : meta.AssemblyName;
            if (!asmName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                asmName += ".dll";
            string dllPath = Path.Combine(managedDir, asmName);
            if (!File.Exists(dllPath))
                return new MonoScriptClassInfo(true, false, false, 0);

            long ticks = File.GetLastWriteTimeUtc(dllPath).Ticks;
            string cacheKey = $"{dllPath}|{ticks}|{meta.FullTypeName}";
            return MonoClassInfoCache.GetOrAdd(cacheKey, _ =>
            {
                using var asm = AssemblyDefinition.ReadAssembly(dllPath);
                var typeDef = FindCecilType(asm.MainModule.Types, meta.FullTypeName);
                if (typeDef == null)
                    return new MonoScriptClassInfo(true, true, false, 0);

                int serializedCount = 0;
                for (var t = typeDef; t != null; )
                {
                    if (t.FullName is "System.Object" or "UnityEngine.Object" or "UnityEngine.MonoBehaviour" or "UnityEngine.ScriptableObject")
                        break;
                    foreach (var field in t.Fields)
                    {
                        if (IsSerializedMonoField(field))
                            serializedCount++;
                    }
                    if (t.BaseType == null)
                        break;
                    if (t.BaseType.FullName is "System.Object" or "UnityEngine.Object" or "UnityEngine.MonoBehaviour" or "UnityEngine.ScriptableObject")
                        break;
                    try
                    {
                        t = t.BaseType.Resolve();
                    }
                    catch
                    {
                        break;
                    }
                }
                return new MonoScriptClassInfo(true, true, true, serializedCount);
            });
        }
        catch
        {
            return new MonoScriptClassInfo(false, false, false, 0);
        }
    }

    private static bool IsSerializedMonoField(FieldDefinition field)
    {
        if (field.IsStatic || field.IsInitOnly || field.HasConstant)
            return false;
        if ((field.Attributes & FieldAttributes.NotSerialized) != 0)
            return false;
        if ((field.Attributes & FieldAttributes.Public) != 0)
            return true;
        foreach (var attr in field.CustomAttributes)
        {
            string name = attr.AttributeType.FullName;
            if (name is "UnityEngine.SerializeField" or "UnityEngine.SerializeReference")
                return true;
        }
        return false;
    }

    private static Dictionary<string, string>? TryReadMonoFieldClrTypes(
        AssetsFileService service,
        OpenAssetsDocument mbDoc,
        long mbPathId)
    {
        try
        {
            if (!MonoScriptDecompilerService.TryReadMonoScriptMetadata(
                    service, mbDoc, mbPathId, "MonoBehaviour", out var meta, out _) || meta == null)
                return null;

            string? managedDir = AssetsFileService.FindManagedDirectoryUpwards(mbDoc.FilePath)
                ?? AssetsFileService.FindManagedDirectoryUpwards(meta.ScriptDoc.FilePath);
            if (managedDir == null) return null;

            string asmName = string.IsNullOrWhiteSpace(meta.AssemblyName) ? "Assembly-CSharp.dll" : meta.AssemblyName;
            if (!asmName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                asmName += ".dll";
            string dllPath = Path.Combine(managedDir, asmName);
            if (!File.Exists(dllPath)) return null;

            long ticks = File.GetLastWriteTimeUtc(dllPath).Ticks;
            string cacheKey = $"{dllPath}|{ticks}|{meta.FullTypeName}";
            return FieldClrTypeCache.GetOrAdd(cacheKey, _ =>
            {
                using var asm = AssemblyDefinition.ReadAssembly(dllPath);
                var typeDef = FindCecilType(asm.MainModule.Types, meta.FullTypeName);
                var map = new Dictionary<string, string>(StringComparer.Ordinal);
                if (typeDef != null)
                {
                    foreach (var field in typeDef.Fields)
                    {
                        if (!field.IsStatic && !string.IsNullOrEmpty(field.Name))
                            map[field.Name] = field.FieldType.FullName;
                    }
                }
                return map;
            });
        }
        catch
        {
            return null;
        }
    }

    private static TypeDefinition? FindCecilType(IEnumerable<TypeDefinition> types, string fullTypeName)
    {
        foreach (var t in types)
        {
            if (string.Equals(t.FullName.Replace('/', '.'), fullTypeName, StringComparison.Ordinal))
                return t;
            foreach (var nested in t.NestedTypes)
            {
                if (string.Equals(nested.FullName.Replace('/', '.'), fullTypeName, StringComparison.Ordinal))
                    return nested;
                var deep = FindCecilType(nested.NestedTypes, fullTypeName);
                if (deep != null) return deep;
            }
        }
        return null;
    }

    public static List<ScriptFieldEntry> ReadComponentFields(
        AssetsFileService service,
        OpenAssetsDocument compDoc,
        long compPathId,
        bool skipMonoBaseFields = false,
        int maxItemsPerContainer = 64)
    {
        var result = new List<ScriptFieldEntry>();
        var root = service.GetAssetBaseField(compDoc, compPathId);
        if (root?.Children == null) return result;

        var cache = new ResolveCache();
        for (int i = 0; i < root.Children.Count; i++)
        {
            var child = root.Children[i];
            string name = child.FieldName ?? string.Empty;
            if (skipMonoBaseFields && MonoBaseFieldNames.Contains(name)) continue;
            result.Add(BuildFieldEntry(service, compDoc, child, name, new[] { i }, maxItemsPerContainer, 0, cache));
        }
        return result;
    }

    public static string ExtractPPtrTargetType(string? typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName)) return "Object";
        string t = typeName.Trim();
        if (t.StartsWith("PPtr<", StringComparison.Ordinal) && t.EndsWith(">", StringComparison.Ordinal) && t.Length > 6)
        {
            string inner = t.Substring(5, t.Length - 6).Trim().TrimStart('$').Trim();
            return string.IsNullOrWhiteSpace(inner) ? "Object" : inner;
        }
        return t;
    }

    public static bool IsPPtrField(AssetTypeValueField field)
        => !field.IsDummy && !field["m_FileID"].IsDummy && !field["m_PathID"].IsDummy;

    private static ScriptFieldEntry BuildFieldEntry(
        AssetsFileService service,
        OpenAssetsDocument doc,
        AssetTypeValueField field,
        string fieldName,
        int[] pathIndices,
        int maxItemsPerContainer,
        int depth,
        ResolveCache cache)
    {
        if (IsPPtrField(field))
        {
            string expected = ExtractPPtrTargetType(field.TypeName);
            int fileId = field["m_FileID"].AsInt;
            long pathId = field["m_PathID"].AsLong;
            var target = DescribePPtrCached(service, doc, fileId, pathId, cache);
            return new ScriptFieldEntry
            {
                FieldName = fieldName,
                TypeName = field.TypeName ?? "PPtr",
                ValueText = target.DisplayText,
                FullValueText = target.DisplayText,
                IsPPtr = true,
                ExpectedTypeName = expected,
                PathIndices = pathIndices,
                Reference = target
            };
        }

        var valueType = field.Value?.ValueType ?? AssetValueType.None;
        if (valueType == AssetValueType.ByteArray)
        {
            string txt = $"byte[{field.AsByteArray?.Length ?? 0}]";
            return new ScriptFieldEntry
            {
                FieldName = fieldName,
                TypeName = field.TypeName ?? "byte[]",
                ValueText = txt,
                FullValueText = txt,
                PathIndices = pathIndices
            };
        }

        AssetTypeValueField? arrNode = valueType == AssetValueType.Array ? field : null;
        int arrChildIndex = -1;
        if (arrNode == null && field.Children != null)
        {
            for (int ci = 0; ci < field.Children.Count; ci++)
            {
                if (field.Children[ci].Value?.ValueType == AssetValueType.Array)
                {
                    arrNode = field.Children[ci];
                    arrChildIndex = ci;
                    break;
                }
            }
        }

        if (arrNode != null)
        {
            int[] basePath = arrChildIndex >= 0 ? AppendIndex(pathIndices, arrChildIndex) : pathIndices;
            var items = arrNode.Children ?? new List<AssetTypeValueField>();
            string txt = $"[{items.Count} items]";
            var model = new ScriptFieldEntry
            {
                FieldName = fieldName,
                TypeName = field.TypeName ?? "Array",
                ValueText = txt,
                FullValueText = txt,
                PathIndices = basePath,
                TotalChildrenCount = items.Count
            };

            int take = Math.Min(items.Count, Math.Max(1, maxItemsPerContainer));
            for (int i = 0; i < take; i++)
            {
                model.Children.Add(BuildFieldEntry(
                    service, doc, items[i], $"[{i}]", AppendIndex(basePath, i),
                    maxItemsPerContainer, depth + 1, cache));
            }
            if (items.Count > take)
            {
                model.IsTruncated = true;
                model.Children.Add(new ScriptFieldEntry
                {
                    FieldName = $"(+{items.Count - take} more items not shown)",
                    TypeName = string.Empty,
                    ValueText = string.Empty,
                    FullValueText = $"Showing first {take} of {items.Count} items."
                });
            }
            return model;
        }

        if (IsPrimitiveValueType(valueType))
        {
            string txt = FormatPrimitiveValue(field, valueType);
            return new ScriptFieldEntry
            {
                FieldName = fieldName,
                TypeName = field.TypeName ?? valueType.ToString(),
                ValueText = txt,
                FullValueText = FormatFullPrimitiveValue(field, valueType),
                PathIndices = pathIndices
            };
        }

        var container = new ScriptFieldEntry
        {
            FieldName = fieldName,
            TypeName = field.TypeName ?? "object",
            ValueText = string.Empty,
            FullValueText = string.Empty,
            PathIndices = pathIndices
        };

        var children = field.Children;
        if (children != null && children.Count > 0 && depth < MaxFieldDepth)
        {
            int take = Math.Min(children.Count, Math.Max(1, maxItemsPerContainer));
            for (int i = 0; i < take; i++)
            {
                var c = children[i];
                container.Children.Add(BuildFieldEntry(
                    service, doc, c, c.FieldName ?? $"item{i}", AppendIndex(pathIndices, i),
                    maxItemsPerContainer, depth + 1, cache));
            }
            container.IsTruncated = children.Count > take;
            container.TotalChildrenCount = children.Count;

            if (container.Children.Count > 0 && container.Children.Count <= 4 &&
                container.Children.All(c => !c.IsPPtr && c.Children.Count == 0))
            {
                string summary = "{ " + string.Join(", ", container.Children.Select(c => $"{c.FieldName}: {c.ValueText}")) + " }";
                container.ValueText = summary;
                container.FullValueText = summary;
            }
            else
            {
                string txt = $"({container.TypeName})";
                container.ValueText = txt;
                container.FullValueText = txt;
            }
        }
        else
        {
            string txt = $"({field.TypeName})";
            container.ValueText = txt;
            container.FullValueText = txt;
        }

        return container;
    }

    private static int[] AppendIndex(int[] path, int index)
    {
        var next = new int[path.Length + 1];
        Array.Copy(path, next, path.Length);
        next[path.Length] = index;
        return next;
    }

    private static bool IsPrimitiveValueType(AssetValueType t) => t switch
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

    private static string FormatPrimitiveValue(AssetTypeValueField field, AssetValueType valueType)
    {
        switch (valueType)
        {
            case AssetValueType.Bool: return field.AsBool ? "true" : "false";
            case AssetValueType.Float: return field.AsFloat.ToString("0.####", CultureInfo.InvariantCulture);
            case AssetValueType.Double: return field.AsDouble.ToString("0.####", CultureInfo.InvariantCulture);
            case AssetValueType.String:
            {
                string s = field.AsString ?? string.Empty;
                string escaped = s.Replace("\r", "\\r").Replace("\n", "\\n");
                return escaped.Length > 96 ? $"\"{escaped[..93]}...\"" : $"\"{escaped}\"";
            }
            default:
                return field.Value?.AsString ?? "0";
        }
    }

    private static string FormatFullPrimitiveValue(AssetTypeValueField field, AssetValueType valueType)
    {
        if (valueType != AssetValueType.String)
            return FormatPrimitiveValue(field, valueType);
        return $"\"{field.AsString ?? string.Empty}\"";
    }

    public static PPtrTargetInfo DescribePPtr(
        AssetsFileService service,
        OpenAssetsDocument sourceDoc,
        int fileId,
        long pathId)
        => DescribePPtrCached(service, sourceDoc, fileId, pathId, new ResolveCache());

    private static PPtrTargetInfo DescribePPtrCached(
        AssetsFileService service,
        OpenAssetsDocument sourceDoc,
        int fileId,
        long pathId,
        ResolveCache cache)
    {
        string docKey = SceneViewerService.GetDocKey(sourceDoc);
        string key = $"{docKey}|{fileId}|{pathId}";
        if (cache.PPtrByKey.TryGetValue(key, out var cached))
            return cached;

        var info = DescribePPtrUncached(service, sourceDoc, fileId, pathId, cache);
        cache.PPtrByKey[key] = info;
        return info;
    }

    private static PPtrTargetInfo DescribePPtrUncached(
        AssetsFileService service,
        OpenAssetsDocument sourceDoc,
        int fileId,
        long pathId,
        ResolveCache cache)
    {
        if (pathId == 0)
            return new PPtrTargetInfo("None", null, 0, "Object", string.Empty, null, 0);

        OpenAssetsDocument? targetDoc = fileId == 0 ? sourceDoc : ResolveExternalDocSafe(service, sourceDoc, fileId);
        if (targetDoc == null)
        {
            return new PPtrTargetInfo(
                $"External [{fileId}] #{pathId} (file not loaded)",
                null, pathId, "External", string.Empty, null, 0);
        }

        var entry = cache.FindEntry(targetDoc, pathId);
        string typeName = entry?.TypeName ?? "Object";
        string name = entry?.Name ?? string.Empty;

        if (string.Equals(typeName, "MonoBehaviour", StringComparison.Ordinal))
        {
            MonoScriptMetadata? meta = null;
            string metaKey = $"{SceneViewerService.GetDocKey(targetDoc)}|mb|{pathId}";
            if (!cache.ScriptMetaByKey.TryGetValue(metaKey, out meta))
            {
                MonoScriptDecompilerService.TryReadMonoScriptMetadata(
                    service, targetDoc, pathId, "MonoBehaviour", out meta, out _);
                cache.ScriptMetaByKey[metaKey] = meta;
            }

            OpenAssetsDocument? goDoc = targetDoc;
            long goPathId = 0;
            string goName = string.Empty;
            var mbRoot = service.GetAssetBaseField(targetDoc, pathId);
            if (mbRoot != null)
            {
                var goPtr = mbRoot["m_GameObject"];
                if (!goPtr.IsDummy)
                {
                    int gf = goPtr["m_FileID"].IsDummy ? 0 : goPtr["m_FileID"].AsInt;
                    long gp = goPtr["m_PathID"].IsDummy ? 0 : goPtr["m_PathID"].AsLong;
                    if (gp != 0)
                    {
                        goDoc = gf == 0 ? targetDoc : ResolveExternalDocSafe(service, targetDoc, gf);
                        if (goDoc != null)
                        {
                            goPathId = gp;
                            goName = cache.FindEntry(goDoc, gp)?.Name ?? string.Empty;
                        }
                    }
                }
            }

            string scriptLabel = meta?.FullTypeName ?? (string.IsNullOrWhiteSpace(name) ? $"MonoBehaviour #{pathId}" : name);
            string text = !string.IsNullOrWhiteSpace(goName) && meta != null
                ? $"{scriptLabel} on {goName}"
                : scriptLabel;

            return new PPtrTargetInfo(
                text, targetDoc, pathId, typeName, scriptLabel, goDoc, goPathId);
        }

        if (typeName is "Transform" or "RectTransform")
        {
            OpenAssetsDocument? goDoc = null;
            long goPathId = 0;
            string goName = string.Empty;
            var trRoot = service.GetAssetBaseField(targetDoc, pathId);
            if (trRoot != null)
            {
                var goPtr = trRoot["m_GameObject"];
                if (!goPtr.IsDummy)
                {
                    int gf = goPtr["m_FileID"].IsDummy ? 0 : goPtr["m_FileID"].AsInt;
                    long gp = goPtr["m_PathID"].IsDummy ? 0 : goPtr["m_PathID"].AsLong;
                    if (gp != 0)
                    {
                        goDoc = gf == 0 ? targetDoc : ResolveExternalDocSafe(service, targetDoc, gf);
                        if (goDoc != null)
                        {
                            goPathId = gp;
                            goName = cache.FindEntry(goDoc, gp)?.Name ?? string.Empty;
                        }
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(goName) && !goName.StartsWith("<", StringComparison.Ordinal))
            {
                return new PPtrTargetInfo(
                    $"{goName} ({typeName})", targetDoc, pathId, typeName, goName, goDoc, goPathId);
            }
        }

        if (string.Equals(typeName, "GameObject", StringComparison.Ordinal))
        {
            string text = string.IsNullOrWhiteSpace(name) ? $"GameObject #{pathId}" : name;
            return new PPtrTargetInfo(text, targetDoc, pathId, typeName, name, targetDoc, pathId);
        }

        string display = string.IsNullOrWhiteSpace(name)
            ? $"{typeName} #{pathId}"
            : (string.Equals(name, typeName, StringComparison.Ordinal) ? typeName : $"{name} ({typeName})");

        return new PPtrTargetInfo(display, targetDoc, pathId, typeName, name, null, 0);
    }

    private static OpenAssetsDocument? ResolveExternalDocSafe(AssetsFileService service, OpenAssetsDocument doc, int fileId)
    {
        try
        {
            return service.TryResolveExternalDocument(doc, fileId, out var extDoc) ? extDoc : null;
        }
        catch
        {
            return null;
        }
    }

    public static bool IsComponentTypeCompatible(string componentTypeName, string? scriptFullTypeName, string expectedType)
    {
        string exp = string.IsNullOrWhiteSpace(expectedType) ? "Object" : expectedType.Trim();
        if (exp is "Object" or "UnityEngine.Object" or "Component") return true;
        if (string.Equals(componentTypeName, exp, StringComparison.Ordinal)) return true;
        if (exp == "Transform" && componentTypeName is "Transform" or "RectTransform") return true;
        if (exp == "MonoBehaviour") return componentTypeName == "MonoBehaviour";

        if (componentTypeName == "MonoBehaviour" && !string.IsNullOrWhiteSpace(scriptFullTypeName))
        {
            return string.Equals(scriptFullTypeName, exp, StringComparison.Ordinal) ||
                   scriptFullTypeName.EndsWith("." + exp, StringComparison.Ordinal);
        }

        return false;
    }

    public static bool IsAssetTypeCompatible(string entryTypeName, string? scriptFullTypeName, string expectedType)
    {
        string exp = string.IsNullOrWhiteSpace(expectedType) ? "Object" : expectedType.Trim();
        if (exp is "Object" or "UnityEngine.Object") return true;
        if (entryTypeName == "MonoBehaviour")
            return IsComponentTypeCompatible("MonoBehaviour", scriptFullTypeName, exp);
        if (string.Equals(entryTypeName, exp, StringComparison.Ordinal)) return true;
        if (exp == "Transform" && entryTypeName is "Transform" or "RectTransform") return true;
        if (exp == "Component" && entryTypeName is not ("GameObject" or "Material" or "Texture2D" or "Mesh" or "AudioClip" or "MonoScript"))
            return true;
        return false;
    }

    /// <summary>
    /// Resolves a GameObject candidate to the exact asset/component PathId (and owning document)
    /// expected by a PPtr field. For component-typed fields it picks the matching component on the GameObject.
    /// </summary>
    public static bool ResolveGameObjectForExpectedType(
        AssetsFileService service,
        OpenAssetsDocument goDoc,
        long goPathId,
        string? expectedType,
        out OpenAssetsDocument resolvedDoc,
        out long resolvedPathId,
        out string? error)
    {
        resolvedDoc = goDoc;
        resolvedPathId = goPathId;
        error = null;

        string exp = string.IsNullOrWhiteSpace(expectedType) ? "GameObject" : expectedType.Trim();
        var root = service.GetAssetBaseField(goDoc, goPathId);
        if (root == null)
        {
            error = $"Could not read GameObject #{goPathId} schema.";
            return false;
        }

        string goName = !root["m_Name"].IsDummy && !string.IsNullOrWhiteSpace(root["m_Name"].AsString)
            ? root["m_Name"].AsString!
            : goDoc.Entries.FirstOrDefault(e => e.PathId == goPathId)?.Name ?? $"#{goPathId}";

        if (exp is "GameObject" or "Object" or "UnityEngine.Object")
        {
            resolvedDoc = goDoc;
            resolvedPathId = goPathId;
            return true;
        }

        var compField = root["m_Component"];
        var arr = !compField.IsDummy ? compField["Array"] : AssetTypeValueField.DUMMY_FIELD;
        var items = !arr.IsDummy ? arr.Children : null;
        if (items != null)
        {
            foreach (var item in items)
            {
                var ptr = item["component"];
                if (ptr.IsDummy) ptr = item["second"];
                if (ptr.IsDummy) continue;

                int fileId = ptr["m_FileID"].IsDummy ? 0 : ptr["m_FileID"].AsInt;
                long compId = ptr["m_PathID"].IsDummy ? 0 : ptr["m_PathID"].AsLong;
                if (compId == 0) continue;

                var compDoc = fileId == 0 ? goDoc : ResolveExternalDocSafe(service, goDoc, fileId);
                if (compDoc == null) continue;

                string compType = compDoc.Entries.FirstOrDefault(e => e.PathId == compId && !e.IsRemoved)?.TypeName ?? string.Empty;
                string? scriptFull = null;
                if (compType == "MonoBehaviour")
                {
                    if (MonoScriptDecompilerService.TryReadMonoScriptMetadata(
                            service, compDoc, compId, "MonoBehaviour", out var meta, out _))
                        scriptFull = meta?.FullTypeName;
                }

                if (IsComponentTypeCompatible(compType, scriptFull, exp))
                {
                    resolvedDoc = compDoc;
                    resolvedPathId = compId;
                    return true;
                }
            }
        }

        var available = new List<string>();
        foreach (var s in GetGameObjectComponents(service, goDoc, goPathId))
            available.Add(string.IsNullOrWhiteSpace(s.DisplayName) ? s.TypeName : s.DisplayName);

        error = $"'{goName}' has no component matching '{exp}'." +
                (available.Count > 0 ? $" Components on it: {string.Join(", ", available.Take(12))}." : string.Empty);
        return false;
    }

    public static bool PrefersAssetCandidates(string? expectedType)
    {
        string exp = string.IsNullOrWhiteSpace(expectedType) ? "Object" : expectedType.Trim();
        return exp is "Texture2D" or "Texture" or "Material" or "Mesh" or "AudioClip" or "Sprite" or
            "Shader" or "Font" or "TextAsset" or "AnimationClip" or "Cubemap" or "RenderTexture" or "AssetBundle";
    }

    public static List<ScriptReferenceCandidate> BuildReferenceCandidates(
        AssetsFileService service,
        IReadOnlyList<SceneRenderObject>? sceneObjects,
        IEnumerable<OpenAssetsDocument> openDocuments,
        string expectedType,
        ScriptCandidateSource source,
        bool onlyMatchingType)
    {
        var result = new List<ScriptReferenceCandidate>();
        string exp = string.IsNullOrWhiteSpace(expectedType) ? "Object" : expectedType.Trim();

        if (source == ScriptCandidateSource.SceneGameObjects)
        {
            if (sceneObjects == null) return result;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var obj in sceneObjects)
            {
                string docKey = SceneViewerService.GetDocKey(obj.SourceDoc);
                string key = $"{docKey}#{obj.GameObjectPathId}";
                if (!seen.Add(key)) continue;

                string docName = string.IsNullOrEmpty(obj.SourceDoc.BundleEntryName)
                    ? obj.SourceDoc.FileName
                    : Path.GetFileName(obj.SourceDoc.BundleEntryName);
                string name = string.IsNullOrWhiteSpace(obj.Name) ? $"GameObject #{obj.GameObjectPathId}" : obj.Name;
                result.Add(new ScriptReferenceCandidate(
                    "GameObject",
                    obj.SourceDoc,
                    obj.GameObjectPathId,
                    name,
                    "GameObject",
                    docName,
                    $"{name}  (GameObject, {docName} #{obj.GameObjectPathId})"));
            }
            return result;
        }

        var docs = new List<OpenAssetsDocument>();
        var docSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in service.GetAllLoadedDocuments().Concat(openDocuments))
        {
            if (d == null) continue;
            string k = SceneViewerService.GetDocKey(d);
            if (docSeen.Add(k)) docs.Add(d);
        }

        bool skipMonoUpfront = KnownNonScriptUnityTypes.Contains(exp) && exp != "MonoBehaviour";
        var scriptMetaCache = new Dictionary<string, MonoScriptMetadata?>(StringComparer.OrdinalIgnoreCase);

        foreach (var doc in docs)
        {
            string docKey = SceneViewerService.GetDocKey(doc);
            string docName = string.IsNullOrEmpty(doc.BundleEntryName)
                ? doc.FileName
                : Path.GetFileName(doc.BundleEntryName);

            foreach (var entry in doc.Entries)
            {
                if (entry.IsRemoved) continue;
                string typeName = entry.TypeName ?? string.Empty;

                bool typeCandidate =
                    string.Equals(entry.TypeName, exp, StringComparison.Ordinal) ||
                    exp is "Object" or "UnityEngine.Object" ||
                    (exp == "GameObject" && typeName == "GameObject") ||
                    (exp == "Transform" && typeName is "Transform" or "RectTransform") ||
                    (!skipMonoUpfront && typeName == "MonoBehaviour");

                if (!typeCandidate) continue;

                string? scriptFull = null;
                if (typeName == "MonoBehaviour")
                {
                    string metaKey = $"{docKey}#{entry.PathId}";
                    if (scriptMetaCache.TryGetValue(metaKey, out var cachedMeta))
                    {
                        scriptFull = cachedMeta?.FullTypeName;
                    }
                    else
                    {
                        MonoScriptMetadata? meta = null;
                        if (MonoScriptDecompilerService.TryReadMonoScriptMetadata(
                                service, doc, entry.PathId, "MonoBehaviour", out meta, out _))
                            scriptFull = meta?.FullTypeName;
                        scriptMetaCache[metaKey] = meta;
                    }
                }

                if (onlyMatchingType && !IsAssetTypeCompatible(typeName, scriptFull, exp))
                    continue;

                string name = !string.IsNullOrWhiteSpace(entry.Name)
                    ? entry.Name
                    : (!string.IsNullOrWhiteSpace(scriptFull) ? scriptFull : typeName);

                string kind = typeName == "GameObject" ? "GameObject" : "Asset";
                string typeLabel = scriptFull ?? typeName;
                result.Add(new ScriptReferenceCandidate(
                    kind,
                    doc,
                    entry.PathId,
                    name,
                    typeLabel,
                    docName,
                    $"{name}  [{typeLabel}, {docName} #{entry.PathId}]"));
            }
        }

        return result
            .OrderBy(r => r.LocationLabel, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Writes m_FileID and m_PathID atomically for a custom MonoBehaviour PPtr field, then commits the asset.
    /// Enforces Mono-only backend support. Pass targetDoc = null or targetPathId = 0 to clear to None.
    /// </summary>
    public static bool TryAssignScriptPPtrReference(
        AssetsFileService service,
        OpenAssetsDocument mbDoc,
        long mbPathId,
        int[] fieldPathIndices,
        OpenAssetsDocument? targetDoc,
        long targetPathId,
        out string? error)
    {
        error = null;
        try
        {
            var root = service.GetAssetBaseField(mbDoc, mbPathId);
            if (root == null)
            {
                error = "MonoBehaviour schema is unavailable, so its fields cannot be edited safely.";
                return false;
            }

            MonoScriptDecompilerService.TryReadMonoScriptMetadata(
                service, mbDoc, mbPathId, "MonoBehaviour", out var meta, out _);
            var status = GetScriptBackendStatus(service, mbDoc, meta);
            if (!status.CanEditReferences)
            {
                error = status.StatusMessage;
                return false;
            }

            if (fieldPathIndices == null || fieldPathIndices.Length == 0)
            {
                error = "Empty field path.";
                return false;
            }

            if (fieldPathIndices[0] < 0 || fieldPathIndices[0] >= root.Children.Count)
            {
                error = "Field path is out of range.";
                return false;
            }

            string topName = root.Children[fieldPathIndices[0]].FieldName ?? string.Empty;
            if (MonoBaseFieldNames.Contains(topName))
            {
                error = $"Built-in field '{topName}' cannot be reassigned here.";
                return false;
            }

            var ptr = root;
            foreach (int idx in fieldPathIndices)
            {
                if (ptr.Children == null || idx < 0 || idx >= ptr.Children.Count)
                {
                    error = "Field path is no longer valid; refresh the Inspector.";
                    return false;
                }
                ptr = ptr.Children[idx];
            }

            if (!IsPPtrField(ptr))
            {
                error = "Selected field is not an object reference (PPtr).";
                return false;
            }

            int newFileId = 0;
            long newPathId = 0;
            if (targetDoc != null && targetPathId != 0)
            {
                newFileId = service.EnsureExternalFileId(mbDoc, targetDoc);
                newPathId = targetPathId;
            }

            ptr["m_FileID"].AsInt = newFileId;
            ptr["m_PathID"].AsLong = newPathId;
            service.CommitBaseField(mbDoc, mbPathId, root);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
