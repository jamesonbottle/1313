using ScreenShare.Core.Net;
using ScreenShare.Core.Protocol;
using Xunit;

namespace ScreenShare.Core.Tests;

public class OutboxTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class BrokenStream : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException(new IOException("broken"));
    }

    [Fact]
    public async Task FramesGoOutInOrder_WithTheLastOneLast_ThenPostIsRefused()
    {
        var stream = new MemoryStream();
        var outbox = new Outbox(stream, () => { });

        Assert.True(outbox.Post(FrameType.Accept));
        Assert.True(outbox.Post(FrameType.RequestKeyframe));
        await outbox.CloseAsync(new Frame(FrameType.Bye, [1]), TimeSpan.FromSeconds(5));
        Assert.False(outbox.Post(FrameType.RequestKeyframe));

        stream.Position = 0;
        Assert.Equal(FrameType.Accept, (await FrameCodec.ReadAsync(stream, Ct))!.Value.Type);
        Assert.Equal(FrameType.RequestKeyframe, (await FrameCodec.ReadAsync(stream, Ct))!.Value.Type);
        var bye = (await FrameCodec.ReadAsync(stream, Ct))!.Value;
        Assert.Equal(FrameType.Bye, bye.Type);
        Assert.Equal(new byte[] { 1 }, bye.Payload);

        Assert.Null(await FrameCodec.ReadAsync(stream, Ct));
    }

    [Fact]
    public async Task AFailedWrite_IsReported()
    {
        var failed = new TaskCompletionSource();
        var outbox = new Outbox(new BrokenStream(), failed.SetResult);

        outbox.Post(FrameType.Accept);
        await failed.Task.WaitAsync(Ct);

        Assert.IsType<IOException>(outbox.Error);
        await outbox.CloseAsync(null, TimeSpan.Zero);
    }
}
