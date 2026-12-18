using AssetsTools.NET;

namespace AssetSalad.Core.Models;

/// <summary>
/// Tree node representing a deserialized Unity asset field for viewing and live editing.
/// </summary>
public sealed class AssetPropertyNode
{
    public string FieldName { get; init; } = string.Empty;
    public string TypeName { get; init; } = string.Empty;
    public AssetValueType ValueType { get; init; }
    public bool IsPrimitiveEditable { get; init; }
    public bool IsArray { get; init; }
    public bool IsByteArray { get; init; }
    public string DisplayValue { get; set; } = string.Empty;
    public string? EditableValue { get; set; }
    public int[] PathIndices { get; init; } = Array.Empty<int>();
    public List<AssetPropertyNode> Children { get; } = new();
}
