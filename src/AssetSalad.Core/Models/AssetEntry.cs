namespace AssetSalad.Core.Models;

/// <summary>
/// Summary metadata for a single asset inside an open Unity container.
/// </summary>
public sealed class AssetEntry
{
    public long PathId { get; init; }
    public int TypeId { get; init; }
    public ushort ScriptIndex { get; init; }
    public string TypeName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string OriginalName { get; init; } = string.Empty;
    public uint ByteSize { get; set; }
    public uint OriginalByteSize { get; init; }
    public ulong StreamedSize { get; set; }
    public bool IsStreamed => StreamedSize > 0;
    public ulong EffectiveSize => Math.Max(ByteSize, StreamedSize);
    public long ByteOffset { get; init; }
    public bool HasTypeTree { get; init; }
    public bool IsModified { get; set; }
    public bool IsRemoved { get; set; }
}
