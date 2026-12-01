using RfiInspector.Logging;
using Xunit;

namespace RfiInspector.Logging.Tests;

public sealed class AudioClipBufferTests
{
    [Fact]
    public void Snapshot_ReturnsMostRecentSamplesInOrder()
    {
        var buffer = new AudioClipBuffer(capacitySeconds: 1.0, initialSampleRate: 10);
        buffer.Write(new float[] { 1, 2, 3, 4, 5 });
        buffer.Write(new float[] { 6, 7, 8 });

        float[] snap = buffer.Snapshot();
        Assert.Equal(8, snap.Length);
        Assert.Equal(new float[] { 1, 2, 3, 4, 5, 6, 7, 8 }, snap);
    }

    [Fact]
    public void Write_Overflow_KeepsNewest()
    {
        var buffer = new AudioClipBuffer(capacitySeconds: 1.0, initialSampleRate: 4);
        buffer.Write(new float[] { 1, 2, 3, 4 });
        buffer.Write(new float[] { 5, 6 });

        float[] snap = buffer.Snapshot();
        Assert.Equal(4, snap.Length);
        Assert.Equal(new float[] { 3, 4, 5, 6 }, snap);
    }

    [Fact]
    public void Configure_ResizesAndClears()
    {
        var buffer = new AudioClipBuffer(capacitySeconds: 1.0, initialSampleRate: 8);
        buffer.Write(new float[] { 1, 2, 3 });
        buffer.Configure(16, 1.0);
        Assert.Equal(0, buffer.Count);
        Assert.Equal(16, buffer.SampleRate);
    }
}
