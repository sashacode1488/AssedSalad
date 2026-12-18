using System.Security.Cryptography;
using System.Text;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NVorbis;

namespace AssetSalad.Core.Services;

/// <summary>
/// Converts WAV, MP3, and OGG files into FMOD FSB5 PCM16 banks for Unity AudioClip replacement.
/// </summary>
public static class AudioImportService
{
    private static readonly (int Rate, byte FsbId)[] SupportedRates =
    {
        (8000, 1),
        (11000, 2),
        (11025, 3),
        (16000, 4),
        (22050, 5),
        (24000, 6),
        (32000, 7),
        (44100, 8),
        (48000, 9)
    };

    public static bool TryConvertToFsb5Pcm16(
        string filePath,
        out byte[] fsb5Bytes,
        out int sampleRate,
        out int channels,
        out float durationSeconds,
        out string? error)
    {
        fsb5Bytes = Array.Empty<byte>();
        sampleRate = 0;
        channels = 0;
        durationSeconds = 0f;
        error = null;

        try
        {
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            byte[] pcmBytes;

            if (ext == ".ogg")
            {
                using var vorbis = new VorbisReader(filePath);
                var provider = new VorbisSampleProvider(vorbis);
                (pcmBytes, sampleRate, channels) = NormalizeToPcm16(provider);
            }
            else if (ext == ".mp3")
            {
                using var mp3 = new Mp3FileReader(filePath);
                (pcmBytes, sampleRate, channels) = NormalizeToPcm16(mp3.ToSampleProvider());
            }
            else if (ext == ".wav")
            {
                using var wav = new WaveFileReader(filePath);
                (pcmBytes, sampleRate, channels) = NormalizeToPcm16(wav.ToSampleProvider());
            }
            else
            {
                using var reader = new AudioFileReader(filePath);
                (pcmBytes, sampleRate, channels) = NormalizeToPcm16(reader);
            }

            if (pcmBytes.Length == 0)
            {
                error = "Audio file contains 0 samples.";
                return false;
            }

            int frameCount = pcmBytes.Length / (channels * 2);
            durationSeconds = (float)frameCount / sampleRate;
            fsb5Bytes = BuildFsb5Pcm16(pcmBytes, sampleRate, channels);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static (byte[] pcmBytes, int sampleRate, int channels) NormalizeToPcm16(ISampleProvider source)
    {
        ISampleProvider current = source;

        // Downmix >2 channels to stereo
        if (current.WaveFormat.Channels > 2)
        {
            current = new MultiplexingSampleProvider(new[] { current }, 2);
        }

        // Ensure sample rate is directly supported by FSB5 header frequency table
        int targetRate = current.WaveFormat.SampleRate;
        if (!SupportedRates.Any(r => r.Rate == targetRate))
        {
            targetRate = 44100;
            current = new WdlResamplingSampleProvider(current, targetRate);
        }

        int channels = current.WaveFormat.Channels;
        using var ms = new MemoryStream();
        float[] floatBuf = new float[targetRate * channels];
        byte[] byteBuf = new byte[floatBuf.Length * 2];

        int read;
        while ((read = current.Read(floatBuf, 0, floatBuf.Length)) > 0)
        {
            for (int i = 0; i < read; i++)
            {
                float clamped = Math.Clamp(floatBuf[i], -1f, 1f);
                short s = (short)(clamped * 32767f);
                byteBuf[i * 2] = (byte)(s & 0xFF);
                byteBuf[i * 2 + 1] = (byte)((s >> 8) & 0xFF);
            }
            ms.Write(byteBuf, 0, read * 2);
        }

        return (ms.ToArray(), targetRate, channels);
    }

    public static byte[] BuildFsb5Pcm16(byte[] pcmBytes, int sampleRate, int channels)
    {
        byte freqId = SupportedRates.FirstOrDefault(r => r.Rate == sampleRate).FsbId;
        if (freqId == 0)
            throw new ArgumentException($"Unsupported FSB5 sample rate: {sampleRate}", nameof(sampleRate));

        if (channels is < 1 or > 2)
            throw new ArgumentException($"Unsupported channel count: {channels}", nameof(channels));

        ulong sampleCount = (ulong)(pcmBytes.Length / (channels * 2));
        ulong chanBits = (ulong)(channels == 2 ? 1 : 0); // 0 = mono (1ch), 1 = stereo (2ch)
        ulong sampleMeta =
            0UL | // hasExtraData = 0
            ((ulong)freqId << 1) |
            (chanBits << 5) |
            (0UL << 7) | // dataOffset / 16 = 0
            (sampleCount << 34);

        using var ms = new MemoryStream(68 + pcmBytes.Length);
        using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);

        // FSB5 Header (60 bytes)
        bw.Write(Encoding.ASCII.GetBytes("FSB5"));
        bw.Write(1);                    // version = 1
        bw.Write(1);                    // numSamples = 1
        bw.Write(8);                    // sampleHeadersSize = 8 bytes
        bw.Write(0);                    // nameTableSize = 0
        bw.Write(pcmBytes.Length);      // dataSize
        bw.Write((uint)2);              // mode = FMOD_SOUND_FORMAT_PCM16 (2)
        bw.Write((uint)0);              // zero
        bw.Write((uint)0);              // flags

        // 16-byte hash
        byte[] hash = MD5.HashData(pcmBytes);
        bw.Write(hash);

        // 8-byte dummy
        bw.Write(0UL);

        // Sample Header (8 bytes)
        bw.Write(sampleMeta);

        // PCM16 Data
        bw.Write(pcmBytes);

        return ms.ToArray();
    }

    private sealed class VorbisSampleProvider : ISampleProvider
    {
        private readonly VorbisReader _reader;
        public WaveFormat WaveFormat { get; }

        public VorbisSampleProvider(VorbisReader reader)
        {
            _reader = reader;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(reader.SampleRate, reader.Channels);
        }

        public int Read(float[] buffer, int offset, int count)
        {
            return _reader.ReadSamples(buffer, offset, count);
        }
    }
}
