using System.Collections.Concurrent;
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

/// <summary>
/// Resolves MonoBehaviour / MonoScript references to Managed/*.dll and decompiles
/// the matching C# type using ICSharpCode.Decompiler (ILSpy engine).
/// </summary>
public static class MonoScriptDecompilerService
{
    private readonly record struct DecompilerCacheKey(string DllPath, long LastWriteUtcTicks);

    private static readonly ConcurrentDictionary<DecompilerCacheKey, CSharpDecompiler> DecompilerCache = new();
    private static readonly object DecompileLock = new();

    public static bool TryDecompileAssetScript(
        AssetsFileService service,
        OpenAssetsDocument doc,
        AssetEntry entry,
        out ScriptDecompileResult? result,
        out string? error)
    {
        result = null;
        error = null;

        try
        {
            AssetTypeValueField? scriptField = ResolveMonoScriptField(service, doc, entry, out string? resolveErr);
            if (scriptField == null)
            {
                error = resolveErr ?? "Could not resolve MonoScript metadata.";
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

            string? managedDir = FindManagedDirectory(doc.FilePath);
            if (managedDir == null)
            {
                error = $"Could not locate a 'Managed' folder near '{Path.GetFileName(doc.FilePath)}'.\n\n" +
                        "Decompilation requires Mono managed DLLs (e.g. <Game>_Data/Managed/Assembly-CSharp.dll). " +
                        "IL2CPP builds do not include managed source DLLs.";
                return false;
            }

            string dllName = string.IsNullOrWhiteSpace(assemblyName) ? "Assembly-CSharp.dll" : assemblyName;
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
                code = decompiler.DecompileTypeAsString(new FullTypeName(fullTypeName));
            }

            result = new ScriptDecompileResult
            {
                AssemblyName = dllName,
                FullTypeName = fullTypeName,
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

    private static AssetTypeValueField? ResolveMonoScriptField(
        AssetsFileService service,
        OpenAssetsDocument doc,
        AssetEntry entry,
        out string? error)
    {
        error = null;

        if (string.Equals(entry.TypeName, "MonoScript", StringComparison.OrdinalIgnoreCase))
        {
            var sf = service.GetAssetBaseField(doc, entry.PathId);
            if (sf == null)
                error = "Could not deserialize MonoScript asset.";
            return sf;
        }

        if (!string.Equals(entry.TypeName, "MonoBehaviour", StringComparison.OrdinalIgnoreCase))
        {
            error = $"Asset type '{entry.TypeName}' has no associated C# MonoScript.";
            return null;
        }

        var mbField = service.GetAssetBaseField(doc, entry.PathId);
        if (mbField == null)
        {
            error = "Could not deserialize MonoBehaviour (missing TypeTree / Managed DLL schema).";
            return null;
        }

        var mScript = mbField["m_Script"];
        if (mScript.IsDummy)
        {
            error = "MonoBehaviour has no m_Script reference.";
            return null;
        }

        int fileId = mScript["m_FileID"].AsInt;
        long pathId = mScript["m_PathID"].AsLong;
        if (pathId == 0)
        {
            error = "MonoBehaviour m_Script reference is null (PathID = 0).";
            return null;
        }

        OpenAssetsDocument? scriptDoc = doc;
        if (fileId != 0 && (!service.TryResolveExternalDocument(doc, fileId, out scriptDoc) || scriptDoc == null))
        {
            error = $"Could not resolve external file m_FileID={fileId} containing MonoScript #{pathId}.";
            return null;
        }

        var targetField = service.GetAssetBaseField(scriptDoc, pathId);
        if (targetField == null)
        {
            error = $"Could not load MonoScript #{pathId} from '{scriptDoc.FileName}'.";
            return null;
        }

        return targetField;
    }

    private static string? FindManagedDirectory(string assetFilePath)
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(assetFilePath));
        for (int depth = 0; depth < 3 && !string.IsNullOrEmpty(dir); depth++)
        {
            string candidate = Path.Combine(dir, "Managed");
            if (Directory.Exists(candidate))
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
