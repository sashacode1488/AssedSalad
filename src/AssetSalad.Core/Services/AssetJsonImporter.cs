using System.Globalization;
using System.Text.Json;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace AssetSalad.Core.Services;

/// <summary>
/// Imports JSON (exported via AssetJsonExporter) back into an AssetTypeValueField tree.
/// Supports primitives, ByteArray (base64), nested structs, and dynamic Array resizing.
/// </summary>
public static class AssetJsonImporter
{
    public static bool TryImportJson(AssetTypeValueField root, string json, out string? error)
    {
        error = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            ApplyJsonToField(root, doc.RootElement);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static void ApplyJsonToField(AssetTypeValueField field, JsonElement elem)
    {
        if (field.IsDummy)
            return;

        var vt = field.Value?.ValueType ?? AssetValueType.None;
        switch (vt)
        {
            case AssetValueType.Bool:
                if (elem.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    field.AsBool = elem.GetBoolean();
                else if (elem.ValueKind == JsonValueKind.String && bool.TryParse(elem.GetString(), out bool b))
                    field.AsBool = b;
                return;

            case AssetValueType.Int8:
                field.AsSByte = elem.ValueKind == JsonValueKind.Number
                    ? elem.GetSByte()
                    : sbyte.Parse(elem.GetString() ?? "0", CultureInfo.InvariantCulture);
                return;

            case AssetValueType.UInt8:
                field.AsByte = elem.ValueKind == JsonValueKind.Number
                    ? elem.GetByte()
                    : byte.Parse(elem.GetString() ?? "0", CultureInfo.InvariantCulture);
                return;

            case AssetValueType.Int16:
                field.AsShort = elem.ValueKind == JsonValueKind.Number
                    ? elem.GetInt16()
                    : short.Parse(elem.GetString() ?? "0", CultureInfo.InvariantCulture);
                return;

            case AssetValueType.UInt16:
                field.AsUShort = elem.ValueKind == JsonValueKind.Number
                    ? elem.GetUInt16()
                    : ushort.Parse(elem.GetString() ?? "0", CultureInfo.InvariantCulture);
                return;

            case AssetValueType.Int32:
                field.AsInt = elem.ValueKind == JsonValueKind.Number
                    ? elem.GetInt32()
                    : int.Parse(elem.GetString() ?? "0", CultureInfo.InvariantCulture);
                return;

            case AssetValueType.UInt32:
                field.AsUInt = elem.ValueKind == JsonValueKind.Number
                    ? elem.GetUInt32()
                    : uint.Parse(elem.GetString() ?? "0", CultureInfo.InvariantCulture);
                return;

            case AssetValueType.Int64:
                field.AsLong = elem.ValueKind == JsonValueKind.Number
                    ? elem.GetInt64()
                    : long.Parse(elem.GetString() ?? "0", CultureInfo.InvariantCulture);
                return;

            case AssetValueType.UInt64:
                field.AsULong = elem.ValueKind == JsonValueKind.Number
                    ? elem.GetUInt64()
                    : ulong.Parse(elem.GetString() ?? "0", CultureInfo.InvariantCulture);
                return;

            case AssetValueType.Float:
                field.AsFloat = elem.ValueKind == JsonValueKind.Number
                    ? elem.GetSingle()
                    : float.Parse(elem.GetString() ?? "0", CultureInfo.InvariantCulture);
                return;

            case AssetValueType.Double:
                field.AsDouble = elem.ValueKind == JsonValueKind.Number
                    ? elem.GetDouble()
                    : double.Parse(elem.GetString() ?? "0", CultureInfo.InvariantCulture);
                return;

            case AssetValueType.String:
                field.AsString = elem.ValueKind == JsonValueKind.String
                    ? (elem.GetString() ?? string.Empty)
                    : elem.ToString();
                return;

            case AssetValueType.ByteArray:
                if (elem.ValueKind == JsonValueKind.String)
                    field.AsByteArray = Convert.FromBase64String(elem.GetString() ?? string.Empty);
                return;

            case AssetValueType.Array:
            {
                if (elem.ValueKind != JsonValueKind.Array)
                    return;

                int newLen = elem.GetArrayLength();
                var newChildren = new List<AssetTypeValueField>(newLen);
                int idx = 0;
                foreach (var itemElem in elem.EnumerateArray())
                {
                    AssetTypeValueField childField = field.Children != null && idx < field.Children.Count
                        ? field.Children[idx]
                        : ValueBuilder.DefaultValueFieldFromArrayTemplate(field);

                    ApplyJsonToField(childField, itemElem);
                    newChildren.Add(childField);
                    idx++;
                }

                field.Children = newChildren;
                if (field.Value != null)
                    field.Value.AsArray = new AssetTypeArrayInfo(newLen);
                return;
            }

            default:
            {
                if (elem.ValueKind != JsonValueKind.Object || field.Children == null)
                    return;

                var seenNames = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < field.Children.Count; i++)
                {
                    var child = field.Children[i];
                    string key = string.IsNullOrEmpty(child.FieldName) ? $"field_{i}" : child.FieldName;
                    if (!seenNames.Add(key))
                        key = $"{key}#{i}";

                    if (elem.TryGetProperty(key, out var propElem))
                        ApplyJsonToField(child, propElem);
                }
                return;
            }
        }
    }
}
