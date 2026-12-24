using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;
using AssetSalad.Core.Models;
using AssetsTools.NET;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.Metadata;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetSalad.Core.Services;

public sealed class ScriptDecompileResult
{
    public string AssemblyName { get; init; } = string.Empty;
    public string FullTypeName { get; init; } = string.Empty;
    public string DllPath { get; init; } = string.Empty;
    public string SourceCode { get; init; } = string.Empty;
}

public sealed record MonoScriptMetadata(
    string ClassName,
    string Namespace,
    string FullTypeName,
    string AssemblyName,
    OpenAssetsDocument ScriptDoc,
    long ScriptPathId,
    bool IsEnabled);

public sealed record GameObjectScriptAttachment(
    OpenAssetsDocument OwnerDoc,
    long GameObjectPathId,
    string GameObjectName,
    long MonoBehaviourPathId,
    bool IsOnChild,
    string HierarchyPath,
    MonoScriptMetadata Metadata);

/// <summary>
/// Resolves MonoBehaviour / MonoScript references to metadata and Managed/*.dll,
/// and decompiles matching C# types using ICSharpCode.Decompiler (ILSpy engine).
/// </summary>
public static class MonoScriptDecompilerService
{
    private readonly record struct DecompilerCacheKey(string DllPath, long LastWriteUtcTicks);

    private static readonly ConcurrentDictionary<DecompilerCacheKey, CSharpDecompiler> DecompilerCache = new();
    private static readonly object DecompileLock = new();

    public static bool TryReadMonoScriptMetadata(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long assetPathId,
        string assetTypeName,
        out MonoScriptMetadata? metadata,
        out string? error)
    {
        metadata = null;
        error = null;

        try
        {
            OpenAssetsDocument? scriptDoc = doc;
            long scriptPathId = assetPathId;
            bool isEnabled = true;

            if (string.Equals(assetTypeName, "MonoScript", StringComparison.OrdinalIgnoreCase))
            {
                // Target is already the MonoScript asset itself.
            }
            else if (string.Equals(assetTypeName, "MonoBehaviour", StringComparison.OrdinalIgnoreCase))
            {
                int scriptFileId = 0;
                bool resolvedPtr = false;

                var mbField = service.GetAssetBaseField(doc, assetPathId);
                if (mbField != null && !mbField["m_Script"].IsDummy)
                {
                    var enField = mbField["m_Enabled"];
                    if (!enField.IsDummy && enField.Value != null)
                    {
                        isEnabled = enField.Value.ValueType switch
                        {
                            AssetValueType.Bool => enField.AsBool,
                            AssetValueType.UInt8 => enField.AsByte != 0,
                            AssetValueType.Int8 => enField.AsSByte != 0,
                            AssetValueType.Int32 => enField.AsInt != 0,
                            _ => true
                        };
                    }

                    scriptFileId = mbField["m_Script"]["m_FileID"].AsInt;
                    scriptPathId = mbField["m_Script"]["m_PathID"].AsLong;
                    resolvedPtr = true;
                }
                else if (doc.Instance.file.Header.Version >= 14)
                {
                    // Binary fallback for IL2CPP or custom MonoBehaviours without TypeTree/Managed schema.
                    Span<byte> header = stackalloc byte[28];
                    if (service.TryReadAssetSlice(doc, assetPathId, 0, header))
                    {
                        isEnabled = header[12] != 0;
                        scriptFileId = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(16, 4));
                        scriptPathId = BinaryPrimitives.ReadInt64LittleEndian(header.Slice(20, 8));
                        resolvedPtr = true;
                    }
                }

                if (!resolvedPtr)
                {
                    error = "Could not deserialize MonoBehaviour (missing TypeTree / Managed DLL schema).";
                    return false;
                }

                if (scriptPathId == 0)
                {
                    error = "MonoBehaviour m_Script reference is null (PathID = 0).";
                    return false;
                }

                if (scriptFileId != 0 && (!service.TryResolveExternalDocument(doc, scriptFileId, out scriptDoc) || scriptDoc == null))
                {
                    error = $"Could not resolve external file m_FileID={scriptFileId} containing MonoScript #{scriptPathId}.";
                    return false;
                }
            }
            else
            {
                error = $"Asset type '{assetTypeName}' has no associated C# MonoScript.";
                return false;
            }

            var scriptField = service.GetAssetBaseField(scriptDoc, scriptPathId);
            if (scriptField == null)
            {
                error = $"Could not load MonoScript #{scriptPathId} from '{scriptDoc.FileName}'.";
                return false;
            }

            string assemblyName = scriptField["m_AssemblyName"].IsDummy ? string.Empty : (scriptField["m_AssemblyName"].AsString ?? string.Empty);
            string ns = scriptField["m_Namespace"].IsDummy ? string.Empty : (scriptField["m_Namespace"].AsString ?? string.Empty);
            string className = scriptField["m_ClassName"].IsDummy ? string.Empty : (scriptField["m_ClassName"].AsString ?? string.Empty);

            if (string.IsNullOrWhiteSpace(className))
            {
                error = "MonoScript has an empty m_ClassName.";
                return false;
            }

            string fullTypeName = string.IsNullOrWhiteSpace(ns) ? className : $"{ns}.{className}";
            metadata = new MonoScriptMetadata(className, ns, fullTypeName, assemblyName, scriptDoc, scriptPathId, isEnabled);
            return true;
        }
        catch (Exception ex)
        {
            error = $"Failed to read MonoScript metadata: {ex.Message}";
            return false;
        }
    }

    public static bool TryDecompileScriptMetadata(
        MonoScriptMetadata metadata,
        string ownerAssetFilePath,
        out ScriptDecompileResult? result,
        out string? error)
    {
        result = null;
        error = null;

        try
        {
            string? managedDir = FindManagedDirectory(ownerAssetFilePath)
                ?? FindManagedDirectory(metadata.ScriptDoc.FilePath);
            if (managedDir == null)
            {
                // Try Cpp2IL fallback for IL2CPP builds (GameAssembly.dll/libil2cpp.so + global-metadata.dat).
                if (Il2CppDecompilerService.TryDecompileType(
                        ownerAssetFilePath,
                        metadata.ScriptDoc.UnityVersion,
                        metadata.FullTypeName,
                        metadata.AssemblyName,
                        out result,
                        out string? il2cppErr))
                {
                    return true;
                }

                error = $"Could not locate Mono Managed/*.dll assemblies near '{Path.GetFileName(ownerAssetFilePath)}'.\n" +
                        $"IL2CPP (Cpp2IL) fallback: {il2cppErr}";
                return false;
            }

            string dllName = string.IsNullOrWhiteSpace(metadata.AssemblyName) ? "Assembly-CSharp.dll" : metadata.AssemblyName;
            if (!dllName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                dllName += ".dll";

            string dllPath = Path.Combine(managedDir, dllName);
            if (!File.Exists(dllPath))
            {
                string fallback = Path.Combine(managedDir, "Assembly-CSharp.dll");
                if (File.Exists(fallback))
                {
                    dllPath = fallback;
                    dllName = "Assembly-CSharp.dll";
                }
                else
                {
                    error = $"Assembly '{dllName}' was not found in '{managedDir}'.";
                    return false;
                }
            }

            string code;
            lock (DecompileLock)
            {
                var decompiler = GetOrCreateDecompiler(dllPath, managedDir);
                code = decompiler.DecompileTypeAsString(new FullTypeName(metadata.FullTypeName));
            }

            result = new ScriptDecompileResult
            {
                AssemblyName = dllName,
                FullTypeName = metadata.FullTypeName,
                DllPath = dllPath,
                SourceCode = code
            };
            return true;
        }
        catch (Exception ex)
        {
            error = $"Decompilation failed: {ex.Message}";
            return false;
        }
    }

    public static bool TryDecompileAssetScript(
        AssetsFileService service,
        OpenAssetsDocument doc,
        AssetEntry entry,
        out ScriptDecompileResult? result,
        out string? error)
    {
        result = null;
        if (!TryReadMonoScriptMetadata(service, doc, entry.PathId, entry.TypeName, out var meta, out error) || meta == null)
            return false;

        return TryDecompileScriptMetadata(meta, doc.FilePath, out result, out error);
    }

    public static List<GameObjectScriptAttachment> CollectGameObjectScripts(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long rootGoPathId,
        bool includeChildren = true)
    {
        var results = new List<GameObjectScriptAttachment>();
        var entryMap = new Dictionary<long, AssetEntry>(doc.Entries.Count);
        foreach (var e in doc.Entries)
        {
            if (!e.IsRemoved)
                entryMap[e.PathId] = e;
        }

        var visitedGos = new HashSet<long>();
        CollectScriptsRecursive(service, doc, entryMap, rootGoPathId, string.Empty, isRoot: true, includeChildren, visitedGos, results);
        return results;
    }

    private static void CollectScriptsRecursive(
        AssetsFileService service,
        OpenAssetsDocument doc,
        Dictionary<long, AssetEntry> entryMap,
        long goPathId,
        string parentPath,
        bool isRoot,
        bool includeChildren,
        HashSet<long> visitedGos,
        List<GameObjectScriptAttachment> results)
    {
        if (goPathId == 0 || !visitedGos.Add(goPathId))
            return;

        var goField = service.GetAssetBaseField(doc, goPathId);
        if (goField == null)
            return;

        string goName = !goField["m_Name"].IsDummy && !string.IsNullOrWhiteSpace(goField["m_Name"].AsString)
            ? goField["m_Name"].AsString!
            : (entryMap.TryGetValue(goPathId, out var ge) ? ge.Name : $"GameObject #{goPathId}");
        string hierarchyPath = string.IsNullOrEmpty(parentPath) ? goName : $"{parentPath}/{goName}";

        long transformId = 0;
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
                if (cId == 0) continue;

                OpenAssetsDocument? compDoc = doc;
                string typeName;
                if (fId == 0)
                {
                    if (!entryMap.TryGetValue(cId, out var compEntry))
                        continue;
                    typeName = compEntry.TypeName;
                }
                else if (service.TryResolveExternalDocument(doc, fId, out compDoc) && compDoc != null)
                {
                    typeName = compDoc.Entries.FirstOrDefault(e => e.PathId == cId)?.TypeName ?? string.Empty;
                }
                else
                {
                    continue;
                }

                if (transformId == 0 && fId == 0 &&
                    (string.Equals(typeName, "Transform", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(typeName, "RectTransform", StringComparison.OrdinalIgnoreCase)))
                {
                    transformId = cId;
                }
                else if (string.Equals(typeName, "MonoBehaviour", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryReadMonoScriptMetadata(service, compDoc!, cId, "MonoBehaviour", out var meta, out _) && meta != null)
                    {
                        results.Add(new GameObjectScriptAttachment(
                            compDoc!,
                            goPathId,
                            goName,
                            cId,
                            IsOnChild: !isRoot,
                            hierarchyPath,
                            meta));
                    }
                }
            }
        }

        if (!includeChildren || transformId == 0)
            return;

        var trField = service.GetAssetBaseField(doc, transformId);
        var chArr = trField != null && !trField["m_Children"].IsDummy ? trField["m_Children"]["Array"] : AssetTypeValueField.DUMMY_FIELD;
        if (chArr.IsDummy || chArr.Children == null)
            return;

        foreach (var chPtr in chArr.Children)
        {
            int cf = chPtr["m_FileID"].IsDummy ? 0 : chPtr["m_FileID"].AsInt;
            long childTrId = chPtr["m_PathID"].IsDummy ? 0 : chPtr["m_PathID"].AsLong;
            if (cf != 0 || childTrId == 0)
                continue;

            var childTrField = service.GetAssetBaseField(doc, childTrId);
            if (childTrField == null || childTrField["m_GameObject"].IsDummy)
                continue;
            int goF = childTrField["m_GameObject"]["m_FileID"].IsDummy ? 0 : childTrField["m_GameObject"]["m_FileID"].AsInt;
            long childGoId = childTrField["m_GameObject"]["m_PathID"].IsDummy ? 0 : childTrField["m_GameObject"]["m_PathID"].AsLong;
            if (goF == 0 && childGoId != 0)
            {
                CollectScriptsRecursive(service, doc, entryMap, childGoId, hierarchyPath, isRoot: false, includeChildren: true, visitedGos, results);
            }
        }
    }

    public static string FormatMonoBehaviourFieldsSummary(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long monoBehaviourPathId,
        int maxLines = 80)
    {
        var field = service.GetAssetBaseField(doc, monoBehaviourPathId);
        if (field == null || field.Children == null || field.Children.Count == 0)
            return string.Empty;

        var sb = new StringBuilder();
        int lines = 0;
        bool pastBaseFields = false;

        foreach (var child in field.Children)
        {
            string name = child.FieldName ?? string.Empty;
            if (!pastBaseFields)
            {
                if (name is "m_GameObject" or "m_Enabled" or "m_Script" or "m_Name")
                    continue;
                pastBaseFields = true;
            }

            if (lines >= maxLines)
            {
                sb.AppendLine($"// ... truncated after {maxLines} fields (click Open Component for full inspector)");
                break;
            }

            sb.Append("//   ").Append(name).Append(" = ").AppendLine(FormatCompactFieldValue(child, doc));
            lines++;
        }

        return sb.ToString();
    }

    private static string FormatCompactFieldValue(AssetTypeValueField field, OpenAssetsDocument doc)
    {
        if (field.IsDummy)
            return "(none)";

        var val = field.Value;
        if (val != null)
        {
            switch (val.ValueType)
            {
                case AssetValueType.Bool: return field.AsBool ? "true" : "false";
                case AssetValueType.Int8:
                case AssetValueType.UInt8:
                case AssetValueType.Int16:
                case AssetValueType.UInt16:
                case AssetValueType.Int32:
                case AssetValueType.UInt32:
                case AssetValueType.Int64:
                case AssetValueType.UInt64:
                    return val.AsString ?? "0";
                case AssetValueType.Float: return field.AsFloat.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
                case AssetValueType.Double: return field.AsDouble.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
                case AssetValueType.String:
                    string s = field.AsString ?? string.Empty;
                    return s.Length > 80 ? $"\"{s[..77]}...\"" : $"\"{s}\"";
                case AssetValueType.ByteArray:
                    return $"byte[{field.AsByteArray?.Length ?? 0}]";
            }
        }

        if (!field["m_PathID"].IsDummy && !field["m_FileID"].IsDummy)
        {
            int fId = field["m_FileID"].AsInt;
            long pId = field["m_PathID"].AsLong;
            if (pId == 0) return "null";
            if (fId == 0)
            {
                var entry = doc.Entries.FirstOrDefault(e => e.PathId == pId);
                return entry != null ? $"{entry.TypeName} \"{entry.Name}\" (#{pId})" : $"#{pId}";
            }
            return $"ext[{fId}] #{pId}";
        }

        var arr = field["Array"];
        if (!arr.IsDummy && arr.Children != null)
            return $"[{arr.Children.Count} items]";

        if (field.Children != null && field.Children.Count > 0 && field.Children.Count <= 4)
        {
            var parts = new List<string>(field.Children.Count);
            foreach (var c in field.Children)
                parts.Add($"{c.FieldName}:{FormatCompactFieldValue(c, doc)}");
            return "{ " + string.Join(", ", parts) + " }";
        }

        return field.TypeName ?? "object";
    }

    private static string? FindManagedDirectory(string assetFilePath)
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(assetFilePath));
        for (int depth = 0; depth < 3 && !string.IsNullOrEmpty(dir); depth++)
        {
            string candidate = Path.Combine(dir, "Managed");
            if (AssetsFileService.IsMonoManagedDirectory(candidate))
                return candidate;
            dir = Path.GetDirectoryName(dir);
        }
        return null;
    }

    private static CSharpDecompiler GetOrCreateDecompiler(string dllPath, string managedDir)
    {
        long ticks = File.GetLastWriteTimeUtc(dllPath).Ticks;
        var key = new DecompilerCacheKey(Path.GetFullPath(dllPath), ticks);

        return DecompilerCache.GetOrAdd(key, static (k, mDir) =>
        {
            var resolver = new UniversalAssemblyResolver(k.DllPath, false, ".NETFramework,Version=v4.7.1");
            resolver.AddSearchDirectory(mDir);
            var settings = new DecompilerSettings(LanguageVersion.Latest)
            {
                ThrowOnAssemblyResolveErrors = false
            };
            return new CSharpDecompiler(k.DllPath, resolver, settings);
        }, managedDir);
    }
}
