using System.Buffers;
using System.Buffers.Binary;

namespace ScreenShare.Core.Protocol;

public static class FrameCodec
{
    public const int HeaderSize = 5;
    public const int MaxPayload = 8 * 1024 * 1024;

    // One write per frame; callers must not write to the same stream concurrently.
    public static async ValueTask WriteAsync(
        Stream stream,
        FrameType type,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken = default)
    {
        if (!IsKnown(type))
        {
            throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown frame type.");
        }

        if (payload.Length > MaxPayload)
        {
            throw new ArgumentOutOfRangeException(nameof(payload), payload.Length, "Payload exceeds 8 MiB.");
        }

        var size = HeaderSize + payload.Length;
        var buffer = ArrayPool<byte>.Shared.Rent(size);
        try
        {
            buffer[0] = (byte)type;
            BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(1, 4), (uint)payload.Length);
            payload.CopyTo(buffer.AsMemory(HeaderSize));
            await stream.WriteAsync(buffer.AsMemory(0, size), cancellationToken);
            await stream.FlushAsync(cancellationToken);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    // null = peer closed cleanly between frames; EndOfStreamException = closed inside a frame;
    // InvalidDataException = protocol error (unknown type or payload over the cap).
    public static async ValueTask<Frame?> ReadAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        var header = new byte[HeaderSize];
        var read = await stream.ReadAtLeastAsync(header, HeaderSize, throwOnEndOfStream: false, cancellationToken);
        if (read == 0)
        {
            return null;
        }

        if (read < HeaderSize)
        {
            throw new EndOfStreamException("Connection closed inside a frame header.");
        }

        var type = (FrameType)header[0];
        if (!IsKnown(type))
        {
            throw new InvalidDataException($"Unknown frame type 0x{header[0]:X2}.");
        }

        var length = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(1, 4));
        if (length > MaxPayload)
        {
            throw new InvalidDataException($"Frame payload of {length} bytes exceeds the 8 MiB limit.");
        }

        var payload = length == 0 ? Array.Empty<byte>() : new byte[length];
        await stream.ReadExactlyAsync(payload, cancellationToken);
        return new Frame(type, payload);
    }

    private static bool IsKnown(FrameType type) => type is (>= FrameType.Hello and <= FrameType.Nav) or FrameType.Audio;
}
