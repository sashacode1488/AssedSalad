using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace AssetSalad.Core.Services;

public sealed class ApkRepackResult
{
    public string OutputApkPath { get; set; } = string.Empty;
    public int EntriesCopied { get; set; }
    public int EntriesReplaced { get; set; }
    public int EntriesAdded { get; set; }
    public int SplitEntriesCollapsed { get; set; }
    public int SignaturesStripped { get; set; }
    public bool ZipAligned { get; set; }
    public bool UsedBuiltInZipAlign { get; set; }
    public bool Signed { get; set; }
    public bool UsedBuiltInSigner { get; set; }
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// Validates and extracts Unity data files (assets/bin/Data/*) from Android APK archives.
/// Reassembles Unity split files (*.split0, *.split1, ...) automatically.
/// </summary>
public static class ApkExtractService
{
    private const string UnityDataPrefix = "assets/bin/data/";
    private static readonly Regex SplitFileRegex = new(@"^(?<base>.+)\.split(?<num>\d+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool TryExtractUnityApk(
        string apkPath,
        out string? extractDir,
        out string[] primaryFiles,
        out string? error)
    {
        extractDir = null;
        primaryFiles = Array.Empty<string>();
        error = null;

        if (!File.Exists(apkPath))
        {
            error = $"File not found: '{apkPath}'.";
            return false;
        }

        ZipArchive archive;
        try
        {
            archive = ZipFile.OpenRead(apkPath);
        }
        catch (InvalidDataException)
        {
            error = "This file is not a valid APK / ZIP archive.";
            return false;
        }
        catch (Exception ex)
        {
            error = $"Could not open APK: {ex.Message}";
            return false;
        }

        using (archive)
        {
            var unityEntries = archive.Entries
                .Where(e =>
                {
                    if (string.IsNullOrEmpty(e.Name))
                        return false;
                    string norm = e.FullName.Replace('\\', '/');
                    return norm.StartsWith(UnityDataPrefix, StringComparison.OrdinalIgnoreCase);
                })
                .ToList();

            bool looksLikeUnity = unityEntries.Any(e => IsUnityContainerName(StripSplitSuffix(e.Name)));
            if (unityEntries.Count == 0 || !looksLikeUnity)
            {
                error = "This APK is not a Unity game (no 'assets/bin/Data/' Unity asset files found).";
                return false;
            }

            string safeName = SanitizeFileName(Path.GetFileNameWithoutExtension(apkPath));
            string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                $"{Path.GetFullPath(apkPath)}|{File.GetLastWriteTimeUtc(apkPath).Ticks}")))[..10];
            string outDir = Path.Combine(Path.GetTempPath(), "AssetSalad", $"apk_{safeName}_{hash}");
            Directory.CreateDirectory(outDir);

            // Group split files (*.split0, *.split1...) so we reassemble them cleanly.
            var splitGroups = new Dictionary<string, List<(int Index, ZipArchiveEntry Entry)>>(StringComparer.OrdinalIgnoreCase);
            var regularEntries = new List<(string RelPath, ZipArchiveEntry Entry)>();

            foreach (var entry in unityEntries)
            {
                string norm = entry.FullName.Replace('\\', '/');
                string rel = norm.Substring(UnityDataPrefix.Length);
                if (string.IsNullOrWhiteSpace(rel) || rel.Contains("..", StringComparison.Ordinal))
                    continue;

                var match = SplitFileRegex.Match(rel);
                if (match.Success && int.TryParse(match.Groups["num"].Value, out int splitIdx))
                {
                    string baseRel = match.Groups["base"].Value;
                    if (!splitGroups.TryGetValue(baseRel, out var list))
                    {
                        list = new List<(int, ZipArchiveEntry)>();
                        splitGroups[baseRel] = list;
                    }
                    list.Add((splitIdx, entry));
                }
                else
                {
                    regularEntries.Add((rel, entry));
                }
            }

            foreach (var (rel, entry) in regularEntries)
            {
                string destPath = Path.Combine(outDir, rel.Replace('/', Path.DirectorySeparatorChar));
                string? destDir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(destDir))
                    Directory.CreateDirectory(destDir);
                if (!File.Exists(destPath))
                    entry.ExtractToFile(destPath, overwrite: true);
            }

            foreach (var (baseRel, parts) in splitGroups)
            {
                string destPath = Path.Combine(outDir, baseRel.Replace('/', Path.DirectorySeparatorChar));
                string? destDir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(destDir))
                    Directory.CreateDirectory(destDir);
                if (File.Exists(destPath))
                    continue;

                parts.Sort(static (a, b) => a.Index.CompareTo(b.Index));
                using var outStream = File.Create(destPath);
                foreach (var (_, entry) in parts)
                {
                    using var inStream = entry.Open();
                    inStream.CopyTo(outStream);
                }
            }

            var candidates = Directory.GetFiles(outDir, "*", SearchOption.TopDirectoryOnly)
                .Where(f => IsUnityContainerName(Path.GetFileName(f)))
                .OrderBy(f => GetSortPriority(Path.GetFileName(f)))
                .ThenBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (candidates.Length == 0)
            {
                error = "No openable Unity asset files were found after extracting the APK.";
                return false;
            }

            extractDir = outDir;
            primaryFiles = candidates;
            return true;
        }
    }

    public static bool TryRepackUnityApk(
        string sourceApkPath,
        string modifiedDataDir,
        string outputApkPath,
        bool runZipAlign,
        string? keystorePath,
        string? keystorePassword,
        string? keyAlias,
        out ApkRepackResult result,
        out string? error,
        bool useBuiltInSigner = false)
    {
        result = new ApkRepackResult { OutputApkPath = outputApkPath };
        error = null;

        if (!File.Exists(sourceApkPath))
        {
            error = $"Source APK not found: '{sourceApkPath}'.";
            return false;
        }
        if (!Directory.Exists(modifiedDataDir))
        {
            error = $"Modified data folder not found: '{modifiedDataDir}'.";
            return false;
        }

        string fullOutput = Path.GetFullPath(outputApkPath);
        string? outDir = Path.GetDirectoryName(fullOutput);
        if (!string.IsNullOrEmpty(outDir))
            Directory.CreateDirectory(outDir);

        string tempRaw = fullOutput + ".repack_tmp";
        string tempAligned = fullOutput + ".aligned_tmp";

        try
        {
            // Collect modified files relative to assets/bin/Data/
            var modFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in Directory.GetFiles(modifiedDataDir, "*", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(file);
                if (name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".orig", StringComparison.OrdinalIgnoreCase))
                    continue;

                string rel = Path.GetRelativePath(modifiedDataDir, file).Replace('\\', '/');
                modFiles[rel] = file;
            }

            if (File.Exists(tempRaw)) File.Delete(tempRaw);
            if (File.Exists(tempAligned)) File.Delete(tempAligned);

            var writtenModRels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            using (var srcZip = ZipFile.OpenRead(sourceApkPath))
            using (var dstStream = File.Create(tempRaw))
            using (var dstZip = new ZipArchive(dstStream, ZipArchiveMode.Create))
            {
                foreach (var srcEntry in srcZip.Entries)
                {
                    if (string.IsNullOrEmpty(srcEntry.Name))
                        continue;

                    string norm = srcEntry.FullName.Replace('\\', '/');

                    // Strip old v1 signature entries because contents are changing.
                    if (IsOldSignatureEntry(norm))
                    {
                        result.SignaturesStripped++;
                        continue;
                    }

                    if (norm.StartsWith(UnityDataPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        string rel = norm[UnityDataPrefix.Length..];
                        string baseRel = StripSplitSuffix(rel);

                        // If this was a .splitN entry and we have the whole reassembled file, skip the split part.
                        if (!string.Equals(rel, baseRel, StringComparison.OrdinalIgnoreCase) &&
                            modFiles.ContainsKey(baseRel))
                        {
                            result.SplitEntriesCollapsed++;
                            continue;
                        }

                        if (modFiles.TryGetValue(rel, out string? localModPath))
                        {
                            WriteFileEntry(dstZip, norm, localModPath, ShouldStoreUncompressed(norm, srcEntry));
                            writtenModRels.Add(rel);
                            result.EntriesReplaced++;
                            continue;
                        }
                    }

                    // Copy original entry as-is, preserving STORE for resources.arsc / .resS / .resource / originally stored files.
                    var copyLevel = ShouldStoreUncompressed(norm, srcEntry)
                        ? CompressionLevel.NoCompression
                        : CompressionLevel.Optimal;
                    var dstEntry = dstZip.CreateEntry(norm, copyLevel);
                    dstEntry.LastWriteTime = srcEntry.LastWriteTime;
                    using (var inS = srcEntry.Open())
                    using (var outS = dstEntry.Open())
                        inS.CopyTo(outS);
                    result.EntriesCopied++;
                }

                // Add any modified/reassembled Unity files that were not already written (e.g. merged split files).
                foreach (var (rel, localPath) in modFiles)
                {
                    if (writtenModRels.Contains(rel))
                        continue;

                    string zipPath = "assets/bin/Data/" + rel;
                    WriteFileEntry(dstZip, zipPath, localPath, ShouldStoreUncompressed(zipPath, null));
                    result.EntriesAdded++;
                }
            }

            string workingApk = tempRaw;

            if (runZipAlign)
            {
                string? zipAlignPath = FindAndroidBuildTool("zipalign");
                if (zipAlignPath != null && RunProcess(zipAlignPath, $"-f -p 4 \"{workingApk}\" \"{tempAligned}\"", out _))
                {
                    workingApk = tempAligned;
                    result.ZipAligned = true;
                }
                else
                {
                    ApkSignerService.AlignApk(workingApk, tempAligned);
                    workingApk = tempAligned;
                    result.ZipAligned = true;
                    result.UsedBuiltInZipAlign = true;
                }
            }

            if (!string.IsNullOrWhiteSpace(keystorePath))
            {
                if (!File.Exists(keystorePath))
                {
                    result.Warnings.Add($"Keystore file not found: '{keystorePath}'. APK was saved unsigned.");
                }
                else
                {
                    string? apkSignerPath = FindAndroidBuildTool("apksigner");
                    if (apkSignerPath != null)
                    {
                        string aliasArg = string.IsNullOrWhiteSpace(keyAlias) ? string.Empty : $" --ks-key-alias \"{keyAlias}\"";
                        string passArg = keystorePassword != null ? $" --ks-pass \"pass:{keystorePassword}\"" : string.Empty;
                        string args = $"sign --ks \"{keystorePath}\"{passArg}{aliasArg} \"{workingApk}\"";

                        if (RunProcess(apkSignerPath, args, out string stdErr))
                        {
                            result.Signed = true;
                        }
                        else
                        {
                            result.Warnings.Add($"apksigner failed: {stdErr.Trim()}");
                        }
                    }
                    else
                    {
                        result.Warnings.Add("apksigner was not found in PATH or Android SDK build-tools. Uncheck 'Use custom keystore' to use the built-in v2 signer.");
                    }
                }
            }
            else if (useBuiltInSigner)
            {
                string tempSigned = fullOutput + ".signed_tmp";
                try
                {
                    ApkSignerService.SignApkV2(workingApk, tempSigned);
                    if (workingApk == tempAligned && File.Exists(tempAligned))
                        File.Delete(tempAligned);
                    File.Move(tempSigned, tempAligned, overwrite: true);
                    workingApk = tempAligned;
                    result.Signed = true;
                    result.UsedBuiltInSigner = true;
                }
                catch (Exception ex)
                {
                    result.Warnings.Add($"Built-in v2 signing failed: {ex.Message}");
                }
                finally
                {
                    try { if (File.Exists(tempSigned)) File.Delete(tempSigned); } catch { /* ignore */ }
                }
            }

            if (File.Exists(fullOutput))
                File.Delete(fullOutput);
            File.Move(workingApk, fullOutput);
            return true;
        }
        catch (Exception ex)
        {
            error = $"Failed to repack APK: {ex.Message}";
            return false;
        }
        finally
        {
            try { if (File.Exists(tempRaw)) File.Delete(tempRaw); } catch { /* ignore */ }
            try { if (File.Exists(tempAligned)) File.Delete(tempAligned); } catch { /* ignore */ }
        }
    }

    public static string? FindAndroidBuildTool(string baseName)
    {
        string[] fileNames = OperatingSystem.IsWindows()
            ? new[] { baseName + ".exe", baseName + ".bat", baseName + ".cmd" }
            : new[] { baseName };

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                foreach (string fn in fileNames)
                {
                    string full = Path.Combine(dir.Trim(), fn);
                    if (File.Exists(full))
                        return full;
                }
            }
        }

        var sdkRoots = new List<string>();
        foreach (string envVar in new[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
        {
            string? val = Environment.GetEnvironmentVariable(envVar);
            if (!string.IsNullOrWhiteSpace(val))
                sdkRoots.Add(val);
        }

        if (OperatingSystem.IsWindows())
        {
            string localSdk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk");
            sdkRoots.Add(localSdk);
        }

        foreach (string root in sdkRoots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string buildToolsDir = Path.Combine(root, "build-tools");
            if (!Directory.Exists(buildToolsDir))
                continue;

            var versions = Directory.GetDirectories(buildToolsDir)
                .OrderByDescending(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase);

            foreach (string verDir in versions)
            {
                foreach (string fn in fileNames)
                {
                    string full = Path.Combine(verDir, fn);
                    if (File.Exists(full))
                        return full;
                }
            }
        }

        return null;
    }

    private static bool IsOldSignatureEntry(string normPath)
    {
        if (!normPath.StartsWith("META-INF/", StringComparison.OrdinalIgnoreCase))
            return false;

        string fileName = Path.GetFileName(normPath);
        return string.Equals(fileName, "MANIFEST.MF", StringComparison.OrdinalIgnoreCase) ||
               fileName.EndsWith(".SF", StringComparison.OrdinalIgnoreCase) ||
               fileName.EndsWith(".RSA", StringComparison.OrdinalIgnoreCase) ||
               fileName.EndsWith(".DSA", StringComparison.OrdinalIgnoreCase) ||
               fileName.EndsWith(".EC", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ShouldStoreUncompressed(string normPath, ZipArchiveEntry? sourceEntry)
    {
        if (normPath.Equals("resources.arsc", StringComparison.OrdinalIgnoreCase) ||
            normPath.EndsWith(".resS", StringComparison.OrdinalIgnoreCase) ||
            normPath.EndsWith(".resource", StringComparison.OrdinalIgnoreCase) ||
            normPath.EndsWith(".unity3d", StringComparison.OrdinalIgnoreCase) ||
            normPath.EndsWith(".bank", StringComparison.OrdinalIgnoreCase))
            return true;

        // Preserve originally uncompressed entries.
        if (sourceEntry != null && sourceEntry.Length > 0 && sourceEntry.CompressedLength == sourceEntry.Length)
            return true;

        return false;
    }

    private static void WriteFileEntry(ZipArchive dstZip, string zipPath, string localFilePath, bool storeUncompressed)
    {
        var level = storeUncompressed ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
        var entry = dstZip.CreateEntry(zipPath, level);
        using var inS = File.OpenRead(localFilePath);
        using var outS = entry.Open();
        inS.CopyTo(outS);
    }

    private static bool RunProcess(string fileName, string arguments, out string stdErr)
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };
        proc.Start();
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        stdErr = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
        return proc.ExitCode == 0;
    }

    private static string StripSplitSuffix(string fileName)
    {
        var match = SplitFileRegex.Match(fileName);
        return match.Success ? match.Groups["base"].Value : fileName;
    }

    private static bool IsUnityContainerName(string fileName)
    {
        if (fileName.EndsWith(".assets", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".unity3d", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".assetbundle", StringComparison.OrdinalIgnoreCase))
            return true;

        return string.Equals(fileName, "globalgamemanagers", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(fileName, "mainData", StringComparison.OrdinalIgnoreCase) ||
               (fileName.StartsWith("level", StringComparison.OrdinalIgnoreCase) &&
                fileName.Length > 5 &&
                fileName[5..].All(char.IsDigit));
    }

    private static int GetSortPriority(string fileName)
    {
        if (string.Equals(fileName, "data.unity3d", StringComparison.OrdinalIgnoreCase)) return 0;
        if (fileName.StartsWith("sharedassets", StringComparison.OrdinalIgnoreCase)) return 1;
        if (string.Equals(fileName, "resources.assets", StringComparison.OrdinalIgnoreCase)) return 2;
        if (fileName.StartsWith("level", StringComparison.OrdinalIgnoreCase)) return 3;
        if (string.Equals(fileName, "globalgamemanagers", StringComparison.OrdinalIgnoreCase)) return 4;
        return 5;
    }

    private static string SanitizeFileName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "app" : name;
    }
}
