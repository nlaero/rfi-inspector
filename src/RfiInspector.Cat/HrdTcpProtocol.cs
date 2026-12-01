using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace RfiInspector.Cat;

/// <summary>
/// Wire helpers for Ham Radio Deluxe Rig Control's TCP IP Server (default port 7809).
/// Supports the v5/v6 binary framing used by current HRD builds (same layout as WSJT-X).
/// </summary>
public static class HrdTcpProtocol
{
    public const int DefaultPort = 7809;

    public const int HeaderSize = 16;

    public const int Magic1 = unchecked((int)0x1234ABCD);

    public const int Magic2 = unchecked((int)0xABCD1234);

    /// <summary>Maximum accepted frame size (header + UTF-16 payload).</summary>
    public const int MaxFrameSize = 64 * 1024;

    /// <summary>
    /// Encodes a v5/v6 command frame: little-endian header + UTF-16LE payload with NUL terminator.
    /// </summary>
    public static byte[] EncodeV5Frame(string command)
    {
        ArgumentNullException.ThrowIfNull(command);

        // UTF-16LE code units + trailing NUL (QChar terminator).
        int payloadChars = command.Length + 1;
        int payloadBytes = payloadChars * 2;
        int totalSize = HeaderSize + payloadBytes;
        var frame = new byte[totalSize];

        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), (uint)totalSize);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4, 4), Magic1);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(8, 4), Magic2);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(12, 4), 0); // checksum unused

        Encoding.Unicode.GetBytes(command, frame.AsSpan(HeaderSize, command.Length * 2));
        // Trailing NUL already zero-filled by array allocation.
        return frame;
    }

    /// <summary>
    /// Tries to parse a complete v5/v6 reply starting at <paramref name="buffer"/>[0].
    /// Returns false when more bytes are needed or the header is invalid.
    /// </summary>
    public static bool TryDecodeV5Frame(
        ReadOnlySpan<byte> buffer,
        out string payload,
        out int frameLength)
    {
        payload = string.Empty;
        frameLength = 0;
        if (buffer.Length < HeaderSize)
        {
            return false;
        }

        uint size = BinaryPrimitives.ReadUInt32LittleEndian(buffer);
        int magic1 = BinaryPrimitives.ReadInt32LittleEndian(buffer[4..]);
        int magic2 = BinaryPrimitives.ReadInt32LittleEndian(buffer[8..]);

        // Invalid only when both magic fields mismatch (matches WSJT-X tolerance).
        if (magic1 != Magic1 && magic2 != Magic2)
        {
            throw new InvalidOperationException("Ham Radio Deluxe sent an invalid TCP frame header.");
        }

        if (size < HeaderSize || size > MaxFrameSize)
        {
            throw new InvalidOperationException(
                $"Ham Radio Deluxe frame size {size} is out of range.");
        }

        frameLength = (int)size;
        if (buffer.Length < frameLength)
        {
            return false;
        }

        ReadOnlySpan<byte> payloadBytes = buffer.Slice(HeaderSize, frameLength - HeaderSize);
        payload = DecodeUtf16LeZ(payloadBytes);
        return true;
    }

    /// <summary>Encodes a legacy v4 text command (ASCII + CR).</summary>
    public static byte[] EncodeV4Command(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        string line = command.EndsWith('\r') ? command : command + "\r";
        return Encoding.ASCII.GetBytes(line);
    }

    public static bool TryParseFrequencyHz(string? reply, out long hz)
    {
        hz = 0;
        if (string.IsNullOrWhiteSpace(reply))
        {
            return false;
        }

        string token = reply.Trim();
        // Some builds return "14250000" or "14,250,000".
        token = token.Replace(",", "", StringComparison.Ordinal);
        if (long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed)
            && parsed > 0)
        {
            hz = parsed;
            return true;
        }

        // Rare: floating MHz — only accept when clearly fractional and in HF/VHF range.
        if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double mhz)
            && mhz is > 0.1 and < 10000
            && token.Contains('.', StringComparison.Ordinal))
        {
            hz = (long)Math.Round(mhz * 1_000_000d, MidpointRounding.AwayFromZero);
            return hz > 0;
        }

        return false;
    }

    /// <summary>
    /// Picks the Mode dropdown name from a comma-separated <c>get dropdowns</c> reply.
    /// </summary>
    public static string? FindModeDropdownName(string? dropdownsReply)
    {
        if (string.IsNullOrWhiteSpace(dropdownsReply))
        {
            return null;
        }

        foreach (string part in dropdownsReply.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.Equals("Mode", StringComparison.OrdinalIgnoreCase)
                || part.Equals("Main Mode", StringComparison.OrdinalIgnoreCase)
                || part.Equals("Mode A", StringComparison.OrdinalIgnoreCase))
            {
                return part;
            }
        }

        return null;
    }

    private static string DecodeUtf16LeZ(ReadOnlySpan<byte> payloadBytes)
    {
        if (payloadBytes.IsEmpty)
        {
            return string.Empty;
        }

        // Stop at first UTF-16 NUL; ignore HRD's trailing NUL padding.
        int charCount = payloadBytes.Length / 2;
        int end = charCount;
        for (int i = 0; i < charCount; i++)
        {
            char c = (char)BinaryPrimitives.ReadUInt16LittleEndian(payloadBytes.Slice(i * 2, 2));
            if (c == '\0')
            {
                end = i;
                break;
            }
        }

        if (end <= 0)
        {
            return string.Empty;
        }

        return Encoding.Unicode.GetString(payloadBytes[..(end * 2)]);
    }
}
