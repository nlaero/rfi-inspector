using System.Buffers.Binary;
using System.Text;
using RfiInspector.Cat;
using Xunit;

namespace RfiInspector.Cat.Tests;

public sealed class HrdTcpProtocolTests
{
    [Fact]
    public void EncodeDecodeV5_RoundTripsCommand()
    {
        byte[] frame = HrdTcpProtocol.EncodeV5Frame("get frequency");
        Assert.True(HrdTcpProtocol.TryDecodeV5Frame(frame, out string payload, out int length));
        Assert.Equal(frame.Length, length);
        Assert.Equal("get frequency", payload);
        Assert.Equal(HrdTcpProtocol.Magic1, BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(4)));
        Assert.Equal(HrdTcpProtocol.Magic2, BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(8)));
    }

    [Fact]
    public void TryDecodeV5_IgnoresTrailingNulPadding()
    {
        byte[] frame = HrdTcpProtocol.EncodeV5Frame("14250000");
        var padded = new byte[frame.Length + 8];
        frame.CopyTo(padded, 0);
        // Extra NULs after the declared frame must not be required to decode.
        Assert.True(HrdTcpProtocol.TryDecodeV5Frame(padded.AsSpan(0, frame.Length), out string payload, out _));
        Assert.Equal("14250000", payload);
    }

    [Fact]
    public void TryParseFrequencyHz_AcceptsPlainHz()
    {
        Assert.True(HrdTcpProtocol.TryParseFrequencyHz("14250000", out long hz));
        Assert.Equal(14_250_000L, hz);
    }

    [Fact]
    public void FindModeDropdownName_PrefersMode()
    {
        Assert.Equal("Mode", HrdTcpProtocol.FindModeDropdownName("Filter,Mode,AGC"));
        Assert.Equal("Main Mode", HrdTcpProtocol.FindModeDropdownName("Main Mode,Width"));
        Assert.Null(HrdTcpProtocol.FindModeDropdownName("Filter,AGC"));
    }

    [Fact]
    public void EncodeV4Command_AppendsCr()
    {
        byte[] bytes = HrdTcpProtocol.EncodeV4Command("get context");
        Assert.Equal("get context\r", Encoding.ASCII.GetString(bytes));
    }
}
