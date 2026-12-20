using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace AssetSalad.Core.Services;

/// <summary>
/// Pure .NET 10 implementation of Android zipalign (4-byte / 4096-byte page alignment)
/// and APK Signature Scheme v2 (RSA-2048 + SHA-256 PKCS#1 v1.5) with zero external tools.
/// </summary>
public static class ApkSignerService
{
    private const int ChunkSize = 1024 * 1024; // 1 MB
    private const uint SignatureAlgorithmRsaPkcs1V15Sha256 = 0x0103;
    private const uint ApkSignatureSchemeV2BlockId = 0x7109871a;
    private static readonly byte[] ApkSigBlockMagic = Encoding.ASCII.GetBytes("APK Sig Block 42");

    private const uint LocalFileHeaderSig = 0x04034b50;
    private const uint CentralDirHeaderSig = 0x02014b50;
    private const uint EndOfCentralDirSig = 0x06054b50;

    private static readonly string DefaultPfxPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "AssetSalad",
        "mod-signing-key.pfx");

    private const string DefaultPfxPassword = "AssetSaladLocalModKey";

    /// <summary>
    /// Rewrites a ZIP/APK archive so every uncompressed (STORE) entry's data starts on a
    /// 4-byte boundary (or 4096-byte page boundary for *.so native libraries), matching zipalign -p 4.
    /// </summary>
    public static void AlignApk(string inputApkPath, string outputApkPath)
    {
        var entries = new List<ZipAlignEntry>();
        using (var src = new FileStream(inputApkPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            long eocdPos = FindEocdOffset(src);
            if (eocdPos < 0)
                throw new InvalidDataException("Invalid APK: End of Central Directory record not found.");

            src.Position = eocdPos + 10;
            byte[] eocdPart = new byte[12];
            src.ReadExactly(eocdPart);
            ushort totalEntries = BinaryPrimitives.ReadUInt16LittleEndian(eocdPart.AsSpan(0, 2));
            uint cdOffset = BinaryPrimitives.ReadUInt32LittleEndian(eocdPart.AsSpan(6, 4));
            ushort commentLen = BinaryPrimitives.ReadUInt16LittleEndian(eocdPart.AsSpan(10, 2));

            byte[] eocdComment = new byte[commentLen];
            if (commentLen > 0)
                src.ReadExactly(eocdComment);

            src.Position = cdOffset;
            for (int i = 0; i < totalEntries; i++)
            {
                byte[] cdFixed = new byte[46];
                src.ReadExactly(cdFixed);
                if (BinaryPrimitives.ReadUInt32LittleEndian(cdFixed.AsSpan(0, 4)) != CentralDirHeaderSig)
                    throw new InvalidDataException("Invalid APK: corrupt Central Directory header.");

                ushort nameLen = BinaryPrimitives.ReadUInt16LittleEndian(cdFixed.AsSpan(28, 2));
                ushort extraLen = BinaryPrimitives.ReadUInt16LittleEndian(cdFixed.AsSpan(30, 2));
                ushort fileCommentLen = BinaryPrimitives.ReadUInt16LittleEndian(cdFixed.AsSpan(32, 2));
                uint localOffset = BinaryPrimitives.ReadUInt32LittleEndian(cdFixed.AsSpan(42, 4));

                byte[] nameBytes = new byte[nameLen];
                if (nameLen > 0) src.ReadExactly(nameBytes);
                byte[] cdExtra = new byte[extraLen];
                if (extraLen > 0) src.ReadExactly(cdExtra);
                byte[] fileComment = new byte[fileCommentLen];
                if (fileCommentLen > 0) src.ReadExactly(fileComment);

                entries.Add(new ZipAlignEntry
                {
                    CdFixed = cdFixed,
                    NameBytes = nameBytes,
                    CdExtra = cdExtra,
                    FileComment = fileComment,
                    OldLocalOffset = localOffset,
                    Name = Encoding.UTF8.GetString(nameBytes)
                });
            }

            string tempOut = outputApkPath + ".align_tmp";
            try
            {
                using (var dst = new FileStream(tempOut, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] copyBuf = new byte[64 * 1024];

                    foreach (var entry in entries)
                    {
                        src.Position = entry.OldLocalOffset;
                        byte[] lfh = new byte[30];
                        src.ReadExactly(lfh);
                        if (BinaryPrimitives.ReadUInt32LittleEndian(lfh.AsSpan(0, 4)) != LocalFileHeaderSig)
                            throw new InvalidDataException($"Invalid APK: corrupt local header for '{entry.Name}'.");

                        ushort method = BinaryPrimitives.ReadUInt16LittleEndian(lfh.AsSpan(8, 2));
                        ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(lfh.AsSpan(6, 2));
                        uint compSize = BinaryPrimitives.ReadUInt32LittleEndian(lfh.AsSpan(18, 4));
                        ushort lfhNameLen = BinaryPrimitives.ReadUInt16LittleEndian(lfh.AsSpan(26, 2));
                        ushort lfhExtraLen = BinaryPrimitives.ReadUInt16LittleEndian(lfh.AsSpan(28, 2));

                        byte[] lfhName = new byte[lfhNameLen];
                        if (lfhNameLen > 0) src.ReadExactly(lfhName);
                        byte[] lfhExtra = new byte[lfhExtraLen];
                        if (lfhExtraLen > 0) src.ReadExactly(lfhExtra);

                        long newLocalOffset = dst.Position;
                        entry.NewLocalOffset = (uint)newLocalOffset;

                        // Align uncompressed (STORE) entries.
                        byte[] newExtra = lfhExtra;
                        if (method == 0 && compSize > 0)
                        {
                            int align = entry.Name.EndsWith(".so", StringComparison.OrdinalIgnoreCase) ? 4096 : 4;
                            long dataStart = newLocalOffset + 30 + lfhName.Length + lfhExtra.Length;
                            int rem = (int)(dataStart % align);
                            if (rem != 0)
                            {
                                int pad = align - rem;
                                newExtra = new byte[lfhExtra.Length + pad];
                                Buffer.BlockCopy(lfhExtra, 0, newExtra, 0, lfhExtra.Length);
                            }
                        }

                        BinaryPrimitives.WriteUInt16LittleEndian(lfh.AsSpan(28, 2), (ushort)newExtra.Length);
                        dst.Write(lfh);
                        dst.Write(lfhName);
                        dst.Write(newExtra);

                        // Copy entry payload bytes
                        long remaining = compSize;
                        while (remaining > 0)
                        {
                            int toRead = (int)Math.Min(copyBuf.Length, remaining);
                            int read = src.Read(copyBuf, 0, toRead);
                            if (read <= 0)
                                throw new EndOfStreamException($"Unexpected EOF reading entry '{entry.Name}'.");
                            dst.Write(copyBuf, 0, read);
                            remaining -= read;
                        }

                        // Preserve optional data descriptor (bit 3)
                        if ((flags & 0x08) != 0)
                        {
                            byte[] dd = new byte[12];
                            int ddRead = src.Read(dd, 0, 4);
                            if (ddRead == 4)
                            {
                                uint sig = BinaryPrimitives.ReadUInt32LittleEndian(dd.AsSpan(0, 4));
                                dst.Write(dd, 0, 4);
                                if (sig == 0x08074b50)
                                {
                                    src.ReadExactly(dd.AsSpan(0, 12));
                                    dst.Write(dd, 0, 12);
                                }
                                else
                                {
                                    src.ReadExactly(dd.AsSpan(0, 8));
                                    dst.Write(dd, 0, 8);
                                }
                            }
                        }
                    }

                    long newCdOffset = dst.Position;
                    foreach (var entry in entries)
                    {
                        BinaryPrimitives.WriteUInt32LittleEndian(entry.CdFixed.AsSpan(42, 4), entry.NewLocalOffset);
                        dst.Write(entry.CdFixed);
                        dst.Write(entry.NameBytes);
                        dst.Write(entry.CdExtra);
                        dst.Write(entry.FileComment);
                    }
                    long newCdSize = dst.Position - newCdOffset;

                    byte[] newEocd = new byte[22];
                    BinaryPrimitives.WriteUInt32LittleEndian(newEocd.AsSpan(0, 4), EndOfCentralDirSig);
                    BinaryPrimitives.WriteUInt16LittleEndian(newEocd.AsSpan(8, 2), (ushort)entries.Count);
                    BinaryPrimitives.WriteUInt16LittleEndian(newEocd.AsSpan(10, 2), (ushort)entries.Count);
                    BinaryPrimitives.WriteUInt32LittleEndian(newEocd.AsSpan(12, 4), (uint)newCdSize);
                    BinaryPrimitives.WriteUInt32LittleEndian(newEocd.AsSpan(16, 4), (uint)newCdOffset);
                    BinaryPrimitives.WriteUInt16LittleEndian(newEocd.AsSpan(20, 2), (ushort)eocdComment.Length);
                    dst.Write(newEocd);
                    if (eocdComment.Length > 0)
                        dst.Write(eocdComment);
                }

                if (File.Exists(outputApkPath))
                    File.Delete(outputApkPath);
                File.Move(tempOut, outputApkPath);
            }
            catch
            {
                try { if (File.Exists(tempOut)) File.Delete(tempOut); } catch { /* ignore */ }
                throw;
            }
        }
    }

    /// <summary>
    /// Loads or creates a persistent self-signed RSA-2048 X.509 certificate for APK v2 signing.
    /// Reusing the same key allows updated mods to install cleanly over previous builds.
    /// </summary>
    public static X509Certificate2 GetOrCreateDefaultCertificate()
    {
        if (File.Exists(DefaultPfxPath))
        {
            try
            {
                var loaded = X509CertificateLoader.LoadPkcs12FromFile(
                    DefaultPfxPath,
                    DefaultPfxPassword,
                    X509KeyStorageFlags.Exportable);
                if (loaded.HasPrivateKey && loaded.NotAfter > DateTime.UtcNow.AddDays(30))
                    return loaded;
                loaded.Dispose();
            }
            catch
            {
                // Regenerate below if corrupted
            }
        }

        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(
            "CN=AssetSalad Mod Signer, O=AssetSalad",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, false));

        var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(25));
        byte[] pfxBytes = cert.Export(X509ContentType.Pfx, DefaultPfxPassword);

        string? dir = Path.GetDirectoryName(DefaultPfxPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllBytes(DefaultPfxPath, pfxBytes);

        return X509CertificateLoader.LoadPkcs12(pfxBytes, DefaultPfxPassword, X509KeyStorageFlags.Exportable);
    }

    /// <summary>
    /// Signs an aligned APK using Android APK Signature Scheme v2 (RSA-PKCS1-v1_5 SHA-256).
    /// </summary>
    public static void SignApkV2(string inputApkPath, string outputApkPath, X509Certificate2? certificate = null)
    {
        bool ownsCert = certificate == null;
        var cert = certificate ?? GetOrCreateDefaultCertificate();
        try
        {
            using var rsa = cert.GetRSAPrivateKey()
                ?? throw new InvalidOperationException("Signing certificate does not contain an RSA private key.");

            byte[] certDer = cert.RawData;
            byte[] spkiDer = rsa.ExportSubjectPublicKeyInfo();

            long cdOffset;
            long eocdOffset;
            long fileLen;
            byte[] eocdBytes;
            byte[] cdBytes;

            using (var src = new FileStream(inputApkPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                fileLen = src.Length;
                eocdOffset = FindEocdOffset(src);
                if (eocdOffset < 0)
                    throw new InvalidDataException("Invalid APK: End of Central Directory record not found.");

                int eocdLen = (int)(fileLen - eocdOffset);
                src.Position = eocdOffset;
                eocdBytes = new byte[eocdLen];
                src.ReadExactly(eocdBytes);

                cdOffset = BinaryPrimitives.ReadUInt32LittleEndian(eocdBytes.AsSpan(16, 4));
                if (cdOffset < 0 || cdOffset > eocdOffset)
                    throw new InvalidDataException("Invalid APK: corrupt Central Directory offset.");

                // Strip any pre-existing APK Signing Block before re-signing.
                long contentsEnd = StripExistingSigBlockOffset(src, cdOffset);

                int cdLen = (int)(eocdOffset - cdOffset);
                src.Position = cdOffset;
                cdBytes = new byte[cdLen];
                src.ReadExactly(cdBytes);

                // EOCD used in digest computation has cdOffset set to contentsEnd.
                byte[] eocdForDigest = (byte[])eocdBytes.Clone();
                BinaryPrimitives.WriteUInt32LittleEndian(eocdForDigest.AsSpan(16, 4), (uint)contentsEnd);

                // Compute APK v2 chunked SHA-256 content digest across sections 1, 3, and 4.
                byte[] contentDigest = ComputeApkV2Digest(src, contentsEnd, cdBytes, eocdForDigest);

                // Build signed_data
                byte[] digestEntry = Concat(
                    UInt32Le(SignatureAlgorithmRsaPkcs1V15Sha256),
                    LengthPrefixed(contentDigest));
                byte[] digestsSeq = LengthPrefixed(LengthPrefixed(digestEntry));
                byte[] certsSeq = LengthPrefixed(LengthPrefixed(certDer));
                byte[] attrsSeq = LengthPrefixed(Array.Empty<byte>());
                byte[] signedData = Concat(digestsSeq, certsSeq, attrsSeq);

                // Sign signed_data
                byte[] sigBytes = rsa.SignData(signedData, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                byte[] sigEntry = Concat(
                    UInt32Le(SignatureAlgorithmRsaPkcs1V15Sha256),
                    LengthPrefixed(sigBytes));
                byte[] sigsSeq = LengthPrefixed(LengthPrefixed(sigEntry));

                // Build signer & v2 block
                byte[] signer = Concat(
                    LengthPrefixed(signedData),
                    sigsSeq,
                    LengthPrefixed(spkiDer));
                byte[] v2BlockValue = LengthPrefixed(LengthPrefixed(signer));

                byte[] idValuePair = Concat(
                    UInt64Le((ulong)(4 + v2BlockValue.Length)),
                    UInt32Le(ApkSignatureSchemeV2BlockId),
                    v2BlockValue);

                ulong sizeOfBlock = (ulong)(idValuePair.Length + 8 + 16);
                byte[] sigBlock = Concat(
                    UInt64Le(sizeOfBlock),
                    idValuePair,
                    UInt64Le(sizeOfBlock),
                    ApkSigBlockMagic);

                // Update EOCD with the new Central Directory offset.
                byte[] updatedEocd = (byte[])eocdBytes.Clone();
                BinaryPrimitives.WriteUInt32LittleEndian(updatedEocd.AsSpan(16, 4), (uint)(contentsEnd + sigBlock.Length));

                string tempOut = outputApkPath + ".sign_tmp";
                try
                {
                    using (var dst = new FileStream(tempOut, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        src.Position = 0;
                        CopyExact(src, dst, contentsEnd);
                        dst.Write(sigBlock);
                        dst.Write(cdBytes);
                        dst.Write(updatedEocd);
                    }

                    if (File.Exists(outputApkPath))
                        File.Delete(outputApkPath);
                    File.Move(tempOut, outputApkPath);
                }
                catch
                {
                    try { if (File.Exists(tempOut)) File.Delete(tempOut); } catch { /* ignore */ }
                    throw;
                }
            }
        }
        finally
        {
            if (ownsCert)
                cert.Dispose();
        }
    }

    public static bool HasV2Signature(string apkPath)
    {
        if (!File.Exists(apkPath))
            return false;

        using var fs = new FileStream(apkPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        long eocdPos = FindEocdOffset(fs);
        if (eocdPos < 0)
            return false;

        fs.Position = eocdPos + 16;
        byte[] cdBuf = new byte[4];
        fs.ReadExactly(cdBuf);
        uint cdOffset = BinaryPrimitives.ReadUInt32LittleEndian(cdBuf);
        if (cdOffset < 32 || cdOffset > fs.Length)
            return false;

        fs.Position = cdOffset - 16;
        byte[] magic = new byte[16];
        fs.ReadExactly(magic);
        if (!magic.AsSpan().SequenceEqual(ApkSigBlockMagic))
            return false;

        fs.Position = cdOffset - 24;
        byte[] sizeBuf = new byte[8];
        fs.ReadExactly(sizeBuf);
        ulong blockSize = BinaryPrimitives.ReadUInt64LittleEndian(sizeBuf);
        long blockStart = cdOffset - 8 - (long)blockSize;
        if (blockStart < 0)
            return false;

        fs.Position = blockStart + 8;
        long pairsEnd = cdOffset - 24;
        while (fs.Position + 12 <= pairsEnd)
        {
            byte[] pairHdr = new byte[12];
            fs.ReadExactly(pairHdr);
            ulong pairLen = BinaryPrimitives.ReadUInt64LittleEndian(pairHdr.AsSpan(0, 8));
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(pairHdr.AsSpan(8, 4));
            if (id == ApkSignatureSchemeV2BlockId)
                return true;
            if (pairLen < 4)
                break;
            fs.Position += (long)pairLen - 4;
        }
        return false;
    }

    private static long StripExistingSigBlockOffset(FileStream fs, long cdOffset)
    {
        if (cdOffset < 32)
            return cdOffset;

        fs.Position = cdOffset - 16;
        byte[] magic = new byte[16];
        fs.ReadExactly(magic);
        if (!magic.AsSpan().SequenceEqual(ApkSigBlockMagic))
            return cdOffset;

        fs.Position = cdOffset - 24;
        byte[] sizeBuf = new byte[8];
        fs.ReadExactly(sizeBuf);
        ulong footerSize = BinaryPrimitives.ReadUInt64LittleEndian(sizeBuf);
        long blockStart = cdOffset - 8 - (long)footerSize;
        if (blockStart < 0)
            return cdOffset;

        fs.Position = blockStart;
        fs.ReadExactly(sizeBuf);
        ulong headerSize = BinaryPrimitives.ReadUInt64LittleEndian(sizeBuf);
        return headerSize == footerSize ? blockStart : cdOffset;
    }

    private static byte[] ComputeApkV2Digest(FileStream src, long section1Len, byte[] cdBytes, byte[] eocdBytes)
    {
        var chunkDigests = new List<byte[]>();
        byte[] buffer = new byte[ChunkSize];
        byte[] prefix = new byte[5];
        prefix[0] = 0xA5;

        // Section 1: ZIP entries before Central Directory / Signing Block
        src.Position = 0;
        long remaining = section1Len;
        while (remaining > 0)
        {
            int toRead = (int)Math.Min(ChunkSize, remaining);
            src.ReadExactly(buffer.AsSpan(0, toRead));
            chunkDigests.Add(HashChunk(buffer, toRead, prefix));
            remaining -= toRead;
        }

        // Section 3: Central Directory
        HashByteArrayChunks(cdBytes, buffer, prefix, chunkDigests);

        // Section 4: EOCD (with cdOffset = section1Len)
        HashByteArrayChunks(eocdBytes, buffer, prefix, chunkDigests);

        // Top-level digest: SHA256(0x5A || uint32_le(chunkCount) || concat(chunkDigests))
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] topPrefix = new byte[5];
        topPrefix[0] = 0x5A;
        BinaryPrimitives.WriteUInt32LittleEndian(topPrefix.AsSpan(1, 4), (uint)chunkDigests.Count);
        sha.AppendData(topPrefix);
        foreach (var d in chunkDigests)
            sha.AppendData(d);
        return sha.GetHashAndReset();
    }

    private static void HashByteArrayChunks(byte[] data, byte[] buffer, byte[] prefix, List<byte[]> outDigests)
    {
        int offset = 0;
        while (offset < data.Length)
        {
            int len = Math.Min(ChunkSize, data.Length - offset);
            Buffer.BlockCopy(data, offset, buffer, 0, len);
            outDigests.Add(HashChunk(buffer, len, prefix));
            offset += len;
        }
    }

    private static byte[] HashChunk(byte[] buffer, int length, byte[] prefix)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        BinaryPrimitives.WriteUInt32LittleEndian(prefix.AsSpan(1, 4), (uint)length);
        sha.AppendData(prefix);
        sha.AppendData(buffer, 0, length);
        return sha.GetHashAndReset();
    }

    private static long FindEocdOffset(FileStream fs)
    {
        long maxSearch = Math.Min(fs.Length, 65535 + 22);
        long start = fs.Length - maxSearch;
        byte[] tail = new byte[maxSearch];
        fs.Position = start;
        fs.ReadExactly(tail);

        for (int i = tail.Length - 22; i >= 0; i--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(i, 4)) == EndOfCentralDirSig)
            {
                ushort commentLen = BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(i + 20, 2));
                if (i + 22 + commentLen == tail.Length)
                    return start + i;
            }
        }
        return -1;
    }

    private static void CopyExact(Stream src, Stream dst, long count)
    {
        byte[] buf = new byte[64 * 1024];
        long rem = count;
        while (rem > 0)
        {
            int toRead = (int)Math.Min(buf.Length, rem);
            int read = src.Read(buf, 0, toRead);
            if (read <= 0)
                throw new EndOfStreamException("Unexpected end of stream while copying APK contents.");
            dst.Write(buf, 0, read);
            rem -= read;
        }
    }

    private static byte[] UInt32Le(uint v)
    {
        byte[] b = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, v);
        return b;
    }

    private static byte[] UInt64Le(ulong v)
    {
        byte[] b = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(b, v);
        return b;
    }

    private static byte[] LengthPrefixed(byte[] payload) =>
        Concat(UInt32Le((uint)payload.Length), payload);

    private static byte[] Concat(params byte[][] parts)
    {
        int total = 0;
        foreach (var p in parts) total += p.Length;
        byte[] res = new byte[total];
        int pos = 0;
        foreach (var p in parts)
        {
            Buffer.BlockCopy(p, 0, res, pos, p.Length);
            pos += p.Length;
        }
        return res;
    }

    private sealed class ZipAlignEntry
    {
        public byte[] CdFixed { get; init; } = Array.Empty<byte>();
        public byte[] NameBytes { get; init; } = Array.Empty<byte>();
        public byte[] CdExtra { get; init; } = Array.Empty<byte>();
        public byte[] FileComment { get; init; } = Array.Empty<byte>();
        public uint OldLocalOffset { get; init; }
        public uint NewLocalOffset { get; set; }
        public string Name { get; init; } = string.Empty;
    }
}
