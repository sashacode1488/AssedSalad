using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace AssetSalad.Core.Models;

/// <summary>
/// Represents an open Unity .assets file or an .assets entry inside a .unity3d bundle.
/// </summary>
public sealed class OpenAssetsDocument
{
    public required string FilePath { get; set; }
    public string FileName => string.IsNullOrEmpty(BundleEntryName)
        ? Path.GetFileName(FilePath)
        : $"{Path.GetFileName(FilePath)} [{BundleEntryName}]";

    public UnityContainerKind ContainerKind { get; init; } = UnityContainerKind.AssetsFile;
    public BundleFileInstance? BundleInstance { get; set; }
    public int BundleEntryIndex { get; set; } = -1;
    public string? BundleEntryName { get; set; }

    public string UnityVersion { get; set; } = string.Empty;
    public uint FormatVersion { get; set; }
    public bool HasTypeTree { get; set; }
    public bool IsDirty { get; set; }
    public required AssetsFileInstance Instance { get; set; }
    public List<AssetEntry> Entries { get; } = new();
    public Dictionary<long, AssetTypeValueField> ModifiedFields { get; } = new();
    public Dictionary<long, PendingAudioReplacement> PendingAudioReplacements { get; } = new();
    public Dictionary<long, PendingVideoReplacement> PendingVideoReplacements { get; } = new();
    public HashSet<long> ModifiedRawAssets { get; } = new();
    public HashSet<long> RemovedAssets { get; } = new();
}

public sealed record PendingAudioReplacement(
    byte[] Fsb5Bytes,
    int SampleRate,
    int Channels,
    float DurationSeconds,
    string TargetResourceName);

public sealed record PendingVideoReplacement(
    byte[] VideoBytes,
    string TargetResourceName,
    string Extension);
