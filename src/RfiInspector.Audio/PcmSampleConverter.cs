using NAudio.Wave;

namespace RfiInspector.Audio;

/// <summary>
/// Converts interleaved PCM capture buffers to mono float samples and level metrics.
/// </summary>
internal static class PcmSampleConverter
{
    /// <summary>
    /// Mixes all channels to mono floats in <paramref name="destination"/>.
    /// Returns the number of mono frames written, or 0 if the format is unsupported.
    /// </summary>
    public static int ToMonoFloat(byte[] buffer, int bytesRecorded, WaveFormat format, float[] destination)
    {
        if (bytesRecorded <= 0 || format.Channels < 1 || destination.Length == 0)
        {
            return 0;
        }

        int channels = format.Channels;
        int framesWritten = 0;

        if (format.Encoding == WaveFormatEncoding.IeeeFloat && format.BitsPerSample == 32)
        {
            int floats = bytesRecorded / 4;
            int frames = floats / channels;
            frames = Math.Min(frames, destination.Length);
            for (int f = 0; f < frames; f++)
            {
                float sum = 0f;
                int baseIndex = f * channels;
                for (int c = 0; c < channels; c++)
                {
                    sum += BitConverter.ToSingle(buffer, (baseIndex + c) * 4);
                }

                destination[f] = sum / channels;
            }

            framesWritten = frames;
        }
        else if (format.BitsPerSample == 16)
        {
            int shorts = bytesRecorded / 2;
            int frames = shorts / channels;
            frames = Math.Min(frames, destination.Length);
            for (int f = 0; f < frames; f++)
            {
                float sum = 0f;
                int baseIndex = f * channels;
                for (int c = 0; c < channels; c++)
                {
                    short s = BitConverter.ToInt16(buffer, (baseIndex + c) * 2);
                    sum += s / 32768f;
                }

                destination[f] = sum / channels;
            }

            framesWritten = frames;
        }
        else if (format.BitsPerSample == 24)
        {
            int bytesPerFrame = 3 * channels;
            int frames = bytesRecorded / bytesPerFrame;
            frames = Math.Min(frames, destination.Length);
            for (int f = 0; f < frames; f++)
            {
                float sum = 0f;
                int frameOffset = f * bytesPerFrame;
                for (int c = 0; c < channels; c++)
                {
                    int offset = frameOffset + c * 3;
                    int raw = buffer[offset] | (buffer[offset + 1] << 8) | (buffer[offset + 2] << 16);
                    if ((raw & 0x800000) != 0)
                    {
                        raw |= unchecked((int)0xFF000000);
                    }

                    sum += raw / 8388608f;
                }

                destination[f] = sum / channels;
            }

            framesWritten = frames;
        }
        else if (format.BitsPerSample == 32 && format.Encoding == WaveFormatEncoding.Pcm)
        {
            int ints = bytesRecorded / 4;
            int frames = ints / channels;
            frames = Math.Min(frames, destination.Length);
            for (int f = 0; f < frames; f++)
            {
                float sum = 0f;
                int baseIndex = f * channels;
                for (int c = 0; c < channels; c++)
                {
                    int s = BitConverter.ToInt32(buffer, (baseIndex + c) * 4);
                    sum += s / 2147483648f;
                }

                destination[f] = sum / channels;
            }

            framesWritten = frames;
        }

        return framesWritten;
    }

    public static AudioLevelSample ComputeLevels(ReadOnlySpan<float> mono, DateTimeOffset utc)
    {
        if (mono.IsEmpty)
        {
            return new AudioLevelSample(0f, 0f, utc);
        }

        double sumSquares = 0;
        float peak = 0f;
        for (int i = 0; i < mono.Length; i++)
        {
            float sample = mono[i];
            float abs = Math.Abs(sample);
            if (abs > peak)
            {
                peak = abs;
            }

            sumSquares += sample * (double)sample;
        }

        float rms = (float)Math.Sqrt(sumSquares / mono.Length);
        if (peak > 1f)
        {
            peak = 1f;
        }

        if (rms > 1f)
        {
            rms = 1f;
        }

        return new AudioLevelSample(rms, peak, utc);
    }
}
