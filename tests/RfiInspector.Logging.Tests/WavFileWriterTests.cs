using System.Buffers.Binary;
using RfiInspector.Logging;
using Xunit;

namespace RfiInspector.Logging.Tests;

public sealed class WavFileWriterTests : IDisposable
{
    private readonly string _dir;

    public WavFileWriterTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "rfi-inspector-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, recursive: true);
            }
        }
        catch
        {
            // Best-effort.
        }
    }

    [Fact]
    public void WriteMono16_ProducesValidHeaderAndSampleCount()
    {
        string path = Path.Combine(_dir, "tone.wav");
        float[] samples = [0f, 0.5f, -0.5f, 1f, -1f];
        WavFileWriter.WriteMono16(path, samples, sampleRate: 8000);

        byte[] bytes = File.ReadAllBytes(path);
        Assert.True(bytes.Length >= 44 + samples.Length * 2);
        Assert.Equal((byte)'R', bytes[0]);
        Assert.Equal((byte)'I', bytes[1]);
        Assert.Equal((byte)'F', bytes[2]);
        Assert.Equal((byte)'F', bytes[3]);
        Assert.Equal((byte)'W', bytes[8]);
        Assert.Equal((byte)'A', bytes[9]);
        Assert.Equal((byte)'V', bytes[10]);
        Assert.Equal((byte)'E', bytes[11]);

        int sampleRate = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(24, 4));
        Assert.Equal(8000, sampleRate);

        int dataBytes = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(40, 4));
        Assert.Equal(samples.Length * 2, dataBytes);

        short first = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(44, 2));
        Assert.Equal(0, first);
        short peak = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(44 + 6, 2));
        Assert.Equal(32767, peak);
    }

    [Theory]
    [InlineData(0f, 0)]
    [InlineData(1f, 32767)]
    [InlineData(-1f, -32767)]
    [InlineData(2f, 32767)]
    public void FloatToPcm16_Clamps(float input, short expected)
    {
        Assert.Equal(expected, WavFileWriter.FloatToPcm16(input));
    }
}
