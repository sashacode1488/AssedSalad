using System.Globalization;
using System.Text;
using System.Text.Json;
using AssetsTools.NET;

namespace AssetSalad.Core.Services;

/// <summary>
/// Serializes any deserialized AssetTypeValueField tree to clean, indented JSON.
/// </summary>
public static class AssetJsonExporter
{
    private const int InlineByteArrayLimit = 262_144;

    public static string SerializeToJson(AssetTypeValueField root)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            WriteFieldValue(writer, root);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void WriteFieldValue(Utf8JsonWriter writer, AssetTypeValueField field)
    {
        if (field.IsDummy)
        {
            writer.WriteNullValue();
            return;
        }

        var vt = field.Value?.ValueType ?? AssetValueType.None;
        switch (vt)
        {
            case AssetValueType.Bool:
                writer.WriteBooleanValue(field.AsBool);
                return;
            case AssetValueType.Int8:
                writer.WriteNumberValue(field.AsSByte);
                return;
            case AssetValueType.UInt8:
                writer.WriteNumberValue(field.AsByte);
                return;
            case AssetValueType.Int16:
                writer.WriteNumberValue(field.AsShort);
                return;
            case AssetValueType.UInt16:
                writer.WriteNumberValue(field.AsUShort);
                return;
            case AssetValueType.Int32:
                writer.WriteNumberValue(field.AsInt);
                return;
            case AssetValueType.UInt32:
                writer.WriteNumberValue(field.AsUInt);
                return;
            case AssetValueType.Int64:
                writer.WriteNumberValue(field.AsLong);
                return;
            case AssetValueType.UInt64:
                writer.WriteNumberValue(field.AsULong);
                return;
            case AssetValueType.Float:
            {
                float f = field.AsFloat;
                if (float.IsFinite(f))
                    writer.WriteNumberValue(f);
                else
                    writer.WriteStringValue(f.ToString(CultureInfo.InvariantCulture));
                return;
            }
            case AssetValueType.Double:
            {
                double d = field.AsDouble;
                if (double.IsFinite(d))
                    writer.WriteNumberValue(d);
                else
                    writer.WriteStringValue(d.ToString(CultureInfo.InvariantCulture));
                return;
            }
            case AssetValueType.String:
                writer.WriteStringValue(field.AsString ?? string.Empty);
                return;
            case AssetValueType.ByteArray:
            {
                byte[] bytes = field.AsByteArray ?? Array.Empty<byte>();
                if (bytes.Length <= InlineByteArrayLimit)
                {
                    writer.WriteBase64StringValue(bytes);
                }
                else
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("$byteLength", bytes.Length);
                    writer.WriteEndObject();
                }
                return;
            }
            case AssetValueType.Array:
            {
                writer.WriteStartArray();
                if (field.Children != null)
                {
                    foreach (var child in field.Children)
                        WriteFieldValue(writer, child);
                }
                writer.WriteEndArray();
                return;
            }
            default:
            {
                writer.WriteStartObject();
                if (field.Children != null && field.Children.Count > 0)
                {
                    var seenNames = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < field.Children.Count; i++)
                    {
                        var child = field.Children[i];
                        string key = string.IsNullOrEmpty(child.FieldName) ? $"field_{i}" : child.FieldName;
                        if (!seenNames.Add(key))
                            key = $"{key}#{i}";

                        writer.WritePropertyName(key);
                        WriteFieldValue(writer, child);
                    }
                }
                writer.WriteEndObject();
                return;
            }
        }
    }
}
