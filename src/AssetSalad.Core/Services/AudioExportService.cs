using AssetsTools.NET;
using AssetSalad.Core.Models;
using Fmod5Sharp;
using NAudio.Wave;
using NVorbis;

namespace AssetSalad.Core.Services;

/// <summary>
/// Exports Unity AudioClip assets as raw FSB/audio or decoded PCM .wav.
/// </summary>
public static class AudioExportService
{
    public static bool TryExportAudio(
        OpenAssetsDocument doc,
        AssetTypeValueField audioField,
        out byte[] audioBytes,
        out string extension,
        out string? error)
    {
        audioBytes = Array.Empty<byte>();
        extension = ".bin";
        error = null;

        try
        {
            var resource = audioField["m_Resource"];
            if (!resource.IsDummy)
            {
                string source = resource["m_Source"].AsString ?? string.Empty;
                ulong offset = resource["m_Offset"].AsULong;
                ulong size = resource["m_Size"].AsULong;

                if (!string.IsNullOrEmpty(source) && size > 0)
                {
                    string? dir = Path.GetDirectoryName(doc.FilePath);
                    string resPath = Path.Combine(dir ?? string.Empty, Path.GetFileName(source));
                    if (!File.Exists(resPath))
                    {
                        error = $"External audio resource not found: {Path.GetFileName(source)}";
                        return false;
                    }

                    using var fs = File.OpenRead(resPath);
                    fs.Seek((long)offset, SeekOrigin.Begin);
                    audioBytes = new byte[size];
                    int read = fs.Read(audioBytes, 0, (int)size);
                    if (read != (int)size)
                    {
                        error = "Unexpected EOF reading audio resource.";
                        return false;
                    }

                    extension = DetectAudioExtension(audioBytes);
                    return true;
                }
            }

            var inlineData = audioField["m_AudioData"];
            if (!inlineData.IsDummy)
            {
                byte[]? bytes = null;
                if (inlineData.Value?.ValueType == AssetValueType.ByteArray)
                    bytes = inlineData.AsByteArray;
                else
                {
                    var arr = inlineData["Array"];
                    if (!arr.IsDummy && arr.Value?.ValueType == AssetValueType.ByteArray)
                        bytes = arr.AsByteArray;
                }

                if (bytes is { Length: > 0 })
                {
                    audioBytes = bytes;
                    extension = DetectAudioExtension(audioBytes);
                    return true;
                }
            }

            error = "AudioClip has no audio data.";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static bool TryExportWav(
        OpenAssetsDocument doc,
        AssetTypeValueField audioField,
        out byte[] wavBytes,
        out string? error)
    {
        wavBytes = Array.Empty<byte>();
        if (!TryExportAudio(doc, audioField, out byte[] rawBytes, out string ext, out error))
            return false;

        if (ext == ".wav")
        {
            wavBytes = rawBytes;
            return true;
        }

        try
        {
            if (ext == ".fsb")
                return TryDecodeFsb5ToWav(rawBytes, out wavBytes, out error);

            if (ext == ".ogg")
            {
                wavBytes = ConvertOggToWav(rawBytes);
                return true;
            }

            if (ext == ".aiff")
            {
                return TryConvertAiffToWav(rawBytes, out wavBytes, out error);
            }

            error = $"Audio format '{ext}' cannot be decoded to WAV.";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static bool TryDecodeFsb5ToWav(byte[] fsbBytes, out byte[] wavBytes, out string? error)
    {
        wavBytes = Array.Empty<byte>();
        error = null;
        try
        {
            if (!FsbLoader.TryLoadFsbFromByteArray(fsbBytes, out var bank) || bank == null || bank.Samples.Count == 0)
            {
                error = "Failed to parse FSB5 sound bank.";
                return false;
            }

            if (!bank.Samples[0].RebuildAsStandardFileFormat(out byte[]? rebuilt, out string? rebuiltExt) || rebuilt == null)
            {
                error = "Unsupported FSB5 sample codec.";
                return false;
            }

            if (string.Equals(rebuiltExt, "wav", StringComparison.OrdinalIgnoreCase))
            {
                wavBytes = rebuilt;
                return true;
            }

            if (string.Equals(rebuiltExt, "ogg", StringComparison.OrdinalIgnoreCase))
            {
                wavBytes = ConvertOggToWav(rebuilt);
                return true;
            }

            error = $"FSB5 rebuilt to '{rebuiltExt}', which cannot be converted to WAV directly.";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static byte[] ConvertOggToWav(byte[] oggBytes)
    {
        using var oggStream = new MemoryStream(oggBytes);
        using var vorbis = new VorbisReader(oggStream, closeOnDispose: false);
        using var outMs = new MemoryStream();

        var waveFormat = new WaveFormat(vorbis.SampleRate, 16, vorbis.Channels);
        using (var writer = new WaveFileWriter(outMs, waveFormat))
        {
            float[] floatBuf = new float[vorbis.SampleRate * vorbis.Channels];
            int samplesRead;
            while ((samplesRead = vorbis.ReadSamples(floatBuf, 0, floatBuf.Length)) > 0)
            {
                writer.WriteSamples(floatBuf, 0, samplesRead);
            }
        }

        return outMs.ToArray();
    }

    private static bool TryConvertAiffToWav(byte[] aiffBytes, out byte[] wavBytes, out string? error)
    {
        wavBytes = Array.Empty<byte>();
        error = null;

        if (aiffBytes.Length < 12 ||
            aiffBytes[0] != 'F' || aiffBytes[1] != 'O' || aiffBytes[2] != 'R' || aiffBytes[3] != 'M' ||
            aiffBytes[8] != 'A' || aiffBytes[9] != 'I' || aiffBytes[10] != 'F' || aiffBytes[11] != 'F')
        {
            error = "Invalid AIFF header.";
            return false;
        }

        int channels = 0;
        int sampleRate = 0;
        int bitsPerSample = 0;
        int pcmOffset = -1;
        int pcmLength = 0;

        int pos = 12;
        while (pos + 8 <= aiffBytes.Length)
        {
            string chunkId = System.Text.Encoding.ASCII.GetString(aiffBytes, pos, 4);
            int chunkSize = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(aiffBytes.AsSpan(pos + 4, 4));
            if (chunkSize < 0 || pos + 8 + chunkSize > aiffBytes.Length)
                break;

            int dataStart = pos + 8;
            if (chunkId == "COMM" && chunkSize >= 18)
            {
                channels = System.Buffers.Binary.BinaryPrimitives.ReadInt16BigEndian(aiffBytes.AsSpan(dataStart, 2));
                bitsPerSample = System.Buffers.Binary.BinaryPrimitives.ReadInt16BigEndian(aiffBytes.AsSpan(dataStart + 6, 2));
                sampleRate = (int)Math.Round(ReadIeee80Extended(aiffBytes.AsSpan(dataStart + 8, 10)));
            }
            else if (chunkId == "SSND" && chunkSize >= 8)
            {
                int ssndOffset = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(aiffBytes.AsSpan(dataStart, 4));
                pcmOffset = dataStart + 8 + ssndOffset;
                pcmLength = Math.Max(0, chunkSize - 8 - ssndOffset);
            }

            pos = dataStart + chunkSize + (chunkSize & 1); // AIFF chunks are word-aligned
        }

        if (channels <= 0 || sampleRate <= 0 || bitsPerSample is not (8 or 16 or 24 or 32) || pcmOffset < 0 || pcmOffset + pcmLength > aiffBytes.Length)
        {
            error = $"Unsupported or incomplete AIFF data (ch={channels}, rate={sampleRate}, bits={bitsPerSample}).";
            return false;
        }

        int bytesPerSample = bitsPerSample / 8;
        int alignedLen = pcmLength - (pcmLength % bytesPerSample);

        using var outMs = new MemoryStream(44 + alignedLen);
        var wf = new WaveFormat(sampleRate, bitsPerSample, channels);
        using (var writer = new WaveFileWriter(outMs, wf))
        {
            byte[] leData = new byte[alignedLen];
            if (bytesPerSample == 1)
            {
                // AIFF 8-bit PCM is signed; WAV 8-bit PCM is unsigned.
                for (int i = 0; i < alignedLen; i++)
                    leData[i] = (byte)(aiffBytes[pcmOffset + i] + 128);
            }
            else if (bytesPerSample == 2)
            {
                for (int i = 0; i < alignedLen; i += 2)
                {
                    leData[i] = aiffBytes[pcmOffset + i + 1];
                    leData[i + 1] = aiffBytes[pcmOffset + i];
                }
            }
            else if (bytesPerSample == 3)
            {
                for (int i = 0; i < alignedLen; i += 3)
                {
                    leData[i] = aiffBytes[pcmOffset + i + 2];
                    leData[i + 1] = aiffBytes[pcmOffset + i + 1];
                    leData[i + 2] = aiffBytes[pcmOffset + i];
                }
            }
            else // 4
            {
                for (int i = 0; i < alignedLen; i += 4)
                {
                    leData[i] = aiffBytes[pcmOffset + i + 3];
                    leData[i + 1] = aiffBytes[pcmOffset + i + 2];
                    leData[i + 2] = aiffBytes[pcmOffset + i + 1];
                    leData[i + 3] = aiffBytes[pcmOffset + i];
                }
            }
            writer.Write(leData, 0, alignedLen);
        }

        wavBytes = outMs.ToArray();
        return true;
    }

    private static double ReadIeee80Extended(ReadOnlySpan<byte> bytes)
    {
        int sign = (bytes[0] & 0x80) != 0 ? -1 : 1;
        int exponent = ((bytes[0] & 0x7F) << 8) | bytes[1];
        ulong hiMant = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(2, 4));
        ulong loMant = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(6, 4));

        if (exponent == 0 && hiMant == 0 && loMant == 0)
            return 0.0;
        if (exponent == 0x7FFF)
            return double.PositiveInfinity * sign;

        exponent -= 16383;
        double f = hiMant * Math.Pow(2.0, exponent - 31) + loMant * Math.Pow(2.0, exponent - 63);
        return sign * f;
    }

    private static string DetectAudioExtension(byte[] data)
    {
        if (data.Length >= 12 &&
            data[0] == 'F' && data[1] == 'O' && data[2] == 'R' && data[3] == 'M' &&
            data[8] == 'A' && data[9] == 'I' && data[10] == 'F' && data[11] == 'F')
            return ".aiff";

        if (data.Length >= 4)
        {
            if (data[0] == 'F' && data[1] == 'S' && data[2] == 'B' && data[3] == '5')
                return ".fsb";
            if (data[0] == 'O' && data[1] == 'g' && data[2] == 'g' && data[3] == 'S')
                return ".ogg";
            if (data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F')
                return ".wav";
            if (data[0] == 'I' && data[1] == 'D' && data[2] == '3')
                return ".mp3";
        }
        return ".fsb";
    }
}
