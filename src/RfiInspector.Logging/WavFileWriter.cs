using System.Buffers.Binary;

namespace RfiInspector.Logging;

/// <summary>
/// Writes mono float PCM (-1..1) as a 16-bit little-endian WAV file.
/// </summary>
public static class WavFileWriter
{
    public static void WriteMono16(string path, ReadOnlySpan<float> samples, int sampleRate)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Path is required.", nameof(path));
        }

        if (sampleRate < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        int dataBytes = samples.Length * sizeof(short);
        int fileSizeMinus8 = 36 + dataBytes;

        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        Span<byte> header = stackalloc byte[44];
        // RIFF chunk
        WriteAscii(header, 0, "RIFF");
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], fileSizeMinus8);
        WriteAscii(header, 8, "WAVE");
        // fmt chunk
        WriteAscii(header, 12, "fmt ");
        BinaryPrimitives.WriteInt32LittleEndian(header[16..], 16); // PCM fmt chunk size
        BinaryPrimitives.WriteInt16LittleEndian(header[20..], 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(header[22..], 1); // mono
        BinaryPrimitives.WriteInt32LittleEndian(header[24..], sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(header[28..], sampleRate * sizeof(short)); // byte rate
        BinaryPrimitives.WriteInt16LittleEndian(header[32..], sizeof(short)); // block align
        BinaryPrimitives.WriteInt16LittleEndian(header[34..], 16); // bits per sample
        // data chunk
        WriteAscii(header, 36, "data");
        BinaryPrimitives.WriteInt32LittleEndian(header[40..], dataBytes);
        stream.Write(header);

        Span<byte> sampleBytes = stackalloc byte[2];
        for (int i = 0; i < samples.Length; i++)
        {
            short pcm = FloatToPcm16(samples[i]);
            BinaryPrimitives.WriteInt16LittleEndian(sampleBytes, pcm);
            stream.Write(sampleBytes);
        }
    }

    public static short FloatToPcm16(float sample)
    {
        float clamped = sample;
        if (clamped > 1f)
        {
            clamped = 1f;
        }
        else if (clamped < -1f)
        {
            clamped = -1f;
        }

        // Map [-1,1] → [-32767, 32767] (avoid -32768 asymmetry).
        return (short)Math.Round(clamped * 32767f);
    }

    private static void WriteAscii(Span<byte> dest, int offset, string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            dest[offset + i] = (byte)text[i];
        }
    }
}
