using RfiInspector.Analysis;
using Xunit;

namespace RfiInspector.Analysis.Tests;

public class FloatRingBufferTests
{
    [Fact]
    public void Write_DropsOldestOnOverflow_DoesNotBlock()
    {
        var ring = new FloatRingBuffer(4);
        int dropped = ring.Write(new float[] { 1, 2, 3 });
        Assert.Equal(0, dropped);
        Assert.Equal(3, ring.Count);

        dropped = ring.Write(new float[] { 4, 5, 6 });
        Assert.True(dropped > 0);
        Assert.Equal(4, ring.Count);

        var frame = new float[4];
        Assert.True(ring.TryPeek(frame));
        // Newest four should be 3,4,5,6 after overflow from capacity 4.
        Assert.Equal(new float[] { 3, 4, 5, 6 }, frame);
    }

    [Fact]
    public void TryReadFrame_AdvancesByHop()
    {
        var ring = new FloatRingBuffer(16);
        ring.Write(new float[] { 0, 1, 2, 3, 4, 5, 6, 7 });

        var frame = new float[4];
        Assert.True(ring.TryReadFrame(frame, hop: 2));
        Assert.Equal(new float[] { 0, 1, 2, 3 }, frame);
        Assert.Equal(6, ring.Count);

        Assert.True(ring.TryReadFrame(frame, hop: 2));
        Assert.Equal(new float[] { 2, 3, 4, 5 }, frame);
    }
}
