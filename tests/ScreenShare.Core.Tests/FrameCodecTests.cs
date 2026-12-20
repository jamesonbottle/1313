using ScreenShare.Core.Protocol;
using Xunit;

namespace ScreenShare.Core.Tests;

public class FrameCodecTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(FrameType.Hello)]
    [InlineData(FrameType.Accept)]
    [InlineData(FrameType.Reject)]
    [InlineData(FrameType.Video)]
    [InlineData(FrameType.RequestKeyframe)]
    [InlineData(FrameType.Bye)]
    [InlineData(FrameType.Pointer)]
    [InlineData(FrameType.Scroll)]
    [InlineData(FrameType.Nav)]
    public async Task RoundTrip_KeepsTypeAndPayload(FrameType type)
    {
        byte[] payload = [1, 2, 3, 250];
        using var stream = new MemoryStream();

        await FrameCodec.WriteAsync(stream, type, payload, Ct);
        stream.Position = 0;
        var frame = await FrameCodec.ReadAsync(stream, Ct);

        Assert.NotNull(frame);
        Assert.Equal(type, frame.Value.Type);
        Assert.Equal(payload, frame.Value.Payload);
    }

    [Fact]
    public async Task Write_EmitsTypeThenBigEndianLengthThenPayload()
    {
        var payload = new byte[258];
        using var stream = new MemoryStream();

        await FrameCodec.WriteAsync(stream, FrameType.Video, payload, Ct);

        var bytes = stream.ToArray();
        Assert.Equal(5 + 258, bytes.Length);
        Assert.Equal(new byte[] { 0x04, 0x00, 0x00, 0x01, 0x02 }, bytes[..5]);
    }

    [Fact]
    public async Task RoundTrip_EmptyPayload()
    {
        using var stream = new MemoryStream();

        await FrameCodec.WriteAsync(stream, FrameType.Accept, ReadOnlyMemory<byte>.Empty, Ct);

        Assert.Equal(new byte[] { 0x02, 0, 0, 0, 0 }, stream.ToArray());
        stream.Position = 0;
        var frame = await FrameCodec.ReadAsync(stream, Ct);
        Assert.NotNull(frame);
        Assert.Equal(FrameType.Accept, frame.Value.Type);
        Assert.Empty(frame.Value.Payload);
    }

    [Fact]
    public async Task RoundTrip_PayloadAtLimit()
    {
        var payload = new byte[FrameCodec.MaxPayload];
        payload[^1] = 7;
        using var stream = new MemoryStream();

        await FrameCodec.WriteAsync(stream, FrameType.Video, payload, Ct);
        stream.Position = 0;
        var frame = await FrameCodec.ReadAsync(stream, Ct);

        Assert.NotNull(frame);
        Assert.Equal(FrameCodec.MaxPayload, frame.Value.Payload.Length);
        Assert.Equal((byte)7, frame.Value.Payload[^1]);
    }

    [Fact]
    public async Task Read_SeveralFrames_ThenNullAtCleanEnd()
    {
        using var stream = new MemoryStream();
        await FrameCodec.WriteAsync(stream, FrameType.Hello, new byte[] { 1 }, Ct);
        await FrameCodec.WriteAsync(stream, FrameType.Bye, ReadOnlyMemory<byte>.Empty, Ct);
        stream.Position = 0;

        var first = await FrameCodec.ReadAsync(stream, Ct);
        var second = await FrameCodec.ReadAsync(stream, Ct);
        var end = await FrameCodec.ReadAsync(stream, Ct);

        Assert.Equal(FrameType.Hello, first!.Value.Type);
        Assert.Equal(FrameType.Bye, second!.Value.Type);
        Assert.Null(end);
    }

    [Fact]
    public async Task Read_EmptyStream_ReturnsNull()
    {
        using var stream = new MemoryStream();

        Assert.Null(await FrameCodec.ReadAsync(stream, Ct));
    }

    [Fact]
    public async Task Read_OversizeLength_ThrowsBeforeReadingPayload()
    {
        // 8 MiB + 1 in the header, no payload bytes behind it: the cap must be checked first.
        using var stream = new MemoryStream(new byte[] { 0x04, 0x00, 0x80, 0x00, 0x01 });

        await Assert.ThrowsAsync<InvalidDataException>(() => FrameCodec.ReadAsync(stream, Ct).AsTask());
    }

    [Fact]
    public async Task Write_OversizePayload_Throws()
    {
        var payload = new byte[FrameCodec.MaxPayload + 1];
        using var stream = new MemoryStream();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => FrameCodec.WriteAsync(stream, FrameType.Video, payload, Ct).AsTask());
        Assert.Equal(0, stream.Length);
    }

    [Theory]
    [InlineData(new byte[] { 0x04 })]
    [InlineData(new byte[] { 0x04, 0x00, 0x00 })]
    [InlineData(new byte[] { 0x04, 0x00, 0x00, 0x00 })]
    public async Task Read_TruncatedHeader_Throws(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);

        await Assert.ThrowsAsync<EndOfStreamException>(() => FrameCodec.ReadAsync(stream, Ct).AsTask());
    }

    [Fact]
    public async Task Read_TruncatedPayload_Throws()
    {
        using var stream = new MemoryStream(new byte[] { 0x04, 0x00, 0x00, 0x00, 0x05, 1, 2 });

        await Assert.ThrowsAsync<EndOfStreamException>(() => FrameCodec.ReadAsync(stream, Ct).AsTask());
    }

    [Theory]
    [InlineData((byte)0x00)]
    [InlineData((byte)0x0A)]
    [InlineData((byte)0x10)]
    [InlineData((byte)0xFF)]
    public async Task Read_UnknownOrReservedType_Throws(byte type)
    {
        using var stream = new MemoryStream(new byte[] { type, 0, 0, 0, 0 });

        await Assert.ThrowsAsync<InvalidDataException>(() => FrameCodec.ReadAsync(stream, Ct).AsTask());
    }

    [Fact]
    public async Task Write_UnknownType_Throws()
    {
        using var stream = new MemoryStream();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => FrameCodec.WriteAsync(stream, (FrameType)0x10, ReadOnlyMemory<byte>.Empty, Ct).AsTask());
    }
}
