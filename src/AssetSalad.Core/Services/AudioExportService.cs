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
            if (!inlineData.IsDummy && inlineData.AsByteArray is { Length: > 0 } bytes)
            {
                audioBytes = bytes;
                extension = DetectAudioExtension(audioBytes);
                return true;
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

    private static string DetectAudioExtension(byte[] data)
    {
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
