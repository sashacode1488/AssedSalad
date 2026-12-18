using System.Runtime.InteropServices;
using System.Text;

namespace AssetSalad.Core.Services;

internal sealed class FbxNode
{
    public string Name { get; }
    public List<object> Properties { get; } = new();
    public List<FbxNode> Children { get; } = new();
    public bool ForceSentinel { get; set; }

    public FbxNode(string name, params object[] properties)
    {
        Name = name;
        if (properties.Length > 0)
            Properties.AddRange(properties);
    }

    public FbxNode Prop(object value)
    {
        Properties.Add(value);
        return this;
    }

    public FbxNode Child(string name, params object[] properties)
    {
        var child = new FbxNode(name, properties);
        Children.Add(child);
        return child;
    }

    public FbxNode AddChild(FbxNode node)
    {
        Children.Add(node);
        return node;
    }

    public FbxNode EnsureProperties70()
    {
        foreach (var c in Children)
        {
            if (c.Name == "Properties70")
                return c;
        }
        var p70 = new FbxNode("Properties70") { ForceSentinel = true };
        Children.Add(p70);
        return p70;
    }

    public FbxNode AddP70(string propName, string type1, string type2, string flags, params object[] values)
    {
        var p70 = EnsureProperties70();
        var p = new FbxNode("P", propName, type1, type2, flags);
        foreach (var v in values)
            p.Properties.Add(v);
        p70.Children.Add(p);
        return this;
    }
}

/// <summary>
/// Writes FBX 7.4 Binary (version 7400) streams compatible with Blender, Unity, Maya, and Unreal.
/// </summary>
internal static class FbxBinaryWriter
{
    private static readonly byte[] HeaderMagic = Encoding.ASCII.GetBytes("Kaydara FBX Binary  \0");
    private static readonly byte[] FooterId =
    {
        0xFA, 0xBC, 0xAB, 0x09, 0xD0, 0xC8, 0xD4, 0x66,
        0xB1, 0x76, 0xFB, 0x83, 0x1C, 0xF7, 0x26, 0x7E
    };
    private static readonly byte[] FooterMagic =
    {
        0xF8, 0x5A, 0x8C, 0x6A, 0xDE, 0xF5, 0xD9, 0x7E,
        0xEC, 0xE9, 0x0C, 0xE3, 0x75, 0x8F, 0x29, 0x0B
    };

    public static byte[] Write(IEnumerable<FbxNode> rootNodes)
    {
        using var ms = new MemoryStream(65536);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);

        // 27-byte header
        bw.Write(HeaderMagic);       // 21 bytes
        bw.Write((byte)0x1A);        // 22
        bw.Write((byte)0x00);        // 23
        bw.Write((uint)7400);        // 24..27

        foreach (var node in rootNodes)
            WriteNode(ms, bw, node);

        // Top-level null sentinel (13 zero bytes)
        WriteNullSentinel(bw);

        // Standard FBX 7.4 footer
        bw.Write(FooterId);
        bw.Write((uint)0);

        long pad = 16 - (ms.Position % 16);
        if (pad == 0) pad = 16;
        for (int i = 0; i < pad; i++)
            bw.Write((byte)0);

        bw.Write((uint)0);
        bw.Write((uint)7400);
        bw.Write(new byte[120]);
        bw.Write(FooterMagic);

        bw.Flush();
        return ms.ToArray();
    }

    private static void WriteNode(MemoryStream ms, BinaryWriter bw, FbxNode node)
    {
        long headerPos = ms.Position;
        bw.Write((uint)0); // EndOffset placeholder
        bw.Write((uint)node.Properties.Count);
        bw.Write((uint)0); // PropertyListLen placeholder

        byte[] nameBytes = Encoding.UTF8.GetBytes(node.Name);
        bw.Write((byte)nameBytes.Length);
        bw.Write(nameBytes);

        long propsStart = ms.Position;
        foreach (object prop in node.Properties)
            WriteProperty(bw, prop);
        long propsEnd = ms.Position;

        if (node.Children.Count > 0 || node.ForceSentinel)
        {
            foreach (var child in node.Children)
                WriteNode(ms, bw, child);
            WriteNullSentinel(bw);
        }

        long endPos = ms.Position;

        // Backpatch EndOffset & PropertyListLen
        ms.Position = headerPos;
        bw.Write((uint)endPos);
        ms.Position = headerPos + 8;
        bw.Write((uint)(propsEnd - propsStart));
        ms.Position = endPos;
    }

    private static void WriteProperty(BinaryWriter bw, object prop)
    {
        switch (prop)
        {
            case bool b:
                bw.Write((byte)'C');
                bw.Write((byte)(b ? 1 : 0));
                break;
            case short s:
                bw.Write((byte)'Y');
                bw.Write(s);
                break;
            case int i:
                bw.Write((byte)'I');
                bw.Write(i);
                break;
            case long l:
                bw.Write((byte)'L');
                bw.Write(l);
                break;
            case float f:
                bw.Write((byte)'F');
                bw.Write(f);
                break;
            case double d:
                bw.Write((byte)'D');
                bw.Write(d);
                break;
            case string str:
            {
                bw.Write((byte)'S');
                byte[] bytes = Encoding.UTF8.GetBytes(str);
                bw.Write((uint)bytes.Length);
                bw.Write(bytes);
                break;
            }
            case byte[] raw:
            {
                bw.Write((byte)'R');
                bw.Write((uint)raw.Length);
                bw.Write(raw);
                break;
            }
            case double[] dArr:
            {
                bw.Write((byte)'d');
                WriteTypedArray(bw, MemoryMarshal.AsBytes(dArr.AsSpan()), dArr.Length);
                break;
            }
            case int[] iArr:
            {
                bw.Write((byte)'i');
                WriteTypedArray(bw, MemoryMarshal.AsBytes(iArr.AsSpan()), iArr.Length);
                break;
            }
            case float[] fArr:
            {
                bw.Write((byte)'f');
                WriteTypedArray(bw, MemoryMarshal.AsBytes(fArr.AsSpan()), fArr.Length);
                break;
            }
            case long[] lArr:
            {
                bw.Write((byte)'l');
                WriteTypedArray(bw, MemoryMarshal.AsBytes(lArr.AsSpan()), lArr.Length);
                break;
            }
            default:
                throw new NotSupportedException($"Unsupported FBX property type: {prop.GetType()}");
        }
    }

    private static void WriteTypedArray(BinaryWriter bw, ReadOnlySpan<byte> bytes, int elementCount)
    {
        bw.Write((uint)elementCount);
        bw.Write((uint)0); // encoding = 0 (uncompressed)
        bw.Write((uint)bytes.Length);
        bw.Write(bytes);
    }

    private static void WriteNullSentinel(BinaryWriter bw)
    {
        bw.Write((uint)0);
        bw.Write((uint)0);
        bw.Write((uint)0);
        bw.Write((byte)0);
    }
}
