using System.Text;

namespace AssetSalad.Core.Services;

/// <summary>
/// Formats binary payloads into a classic 16-byte-per-line hex + ASCII dump.
/// </summary>
public static class HexFormatter
{
    public const int DefaultPreviewLimitBytes = 64 * 1024;

    public static string Format(byte[] data, int maxBytes = DefaultPreviewLimitBytes)
    {
        if (data.Length == 0)
            return "(empty: 0 bytes)";

        int limit = Math.Min(data.Length, maxBytes);
        var sb = new StringBuilder(limit * 4);

        for (int offset = 0; offset < limit; offset += 16)
        {
            sb.Append($"{offset:X8}  ");

            int lineCount = Math.Min(16, limit - offset);
            for (int i = 0; i < 16; i++)
            {
                if (i < lineCount)
                    sb.Append($"{data[offset + i]:X2} ");
                else
                    sb.Append("   ");

                if (i == 7)
                    sb.Append(' ');
            }

            sb.Append(" |");
            for (int i = 0; i < lineCount; i++)
            {
                byte b = data[offset + i];
                sb.Append(b >= 32 && b <= 126 ? (char)b : '.');
            }
            sb.AppendLine("|");
        }

        if (data.Length > limit)
        {
            sb.AppendLine();
            sb.AppendLine($"... truncated (showing {limit:N0} of {data.Length:N0} bytes). Use Export Raw to save full binary.");
        }

        return sb.ToString();
    }
}
