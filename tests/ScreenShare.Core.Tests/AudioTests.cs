using System.Text;
using ScreenShare.Core.Playback;
using ScreenShare.Core.Protocol;
using Xunit;

namespace ScreenShare.Core.Tests;

public class AudioTests
{
    private const string Hello =
        """{"proto":2,"name":"p","videoCodec":"h264","width":2,"height":2,"fps":30,"input":false,"nonce":"a0a1a2a3a4a5a6a7a8a9aaabacadaeaf" """;

    private static HelloMessage Parse(string extra) =>
        HelloMessage.Parse(Encoding.UTF8.GetBytes(Hello + extra + "}"));

    [Fact]
    public void Hello_AudioIsOptionalAndRoundTrips()
    {
        Assert.Null(Parse("").Audio);

        var parsed = Parse(""","audio":{"sampleRate":48000,"channels":2,"bitrate":192000,"codec":"aac"}""");
        Assert.Equal(new AudioFormat(48000, 2, 192000, AudioCodec.Aac), parsed.Audio);
        Assert.Equal(parsed.Audio, HelloMessage.Parse(parsed.Serialize()).Audio);
    }

    [Theory]
    [InlineData(""","audio":true""")]
    [InlineData(""","audio":{"sampleRate":8000,"channels":2,"bitrate":128000,"codec":"aac"}""")]
    [InlineData(""","audio":{"sampleRate":48000,"channels":6,"bitrate":128000,"codec":"aac"}""")]
    [InlineData(""","audio":{"sampleRate":48000,"channels":2,"bitrate":32000,"codec":"aac"}""")]
    [InlineData(""","audio":{"sampleRate":48000,"channels":2,"codec":"aac"}""")]
    [InlineData(""","audio":{"sampleRate":48000,"channels":2,"bitrate":128000}""")]
    [InlineData(""","audio":{"sampleRate":44100,"channels":2,"bitrate":128000,"codec":"opus"}""")]
    public void Hello_BadAudioIsRefused(string extra) =>
        Assert.Throws<InvalidDataException>(() => Parse(extra));

    [Fact]
    public void Sample_SplitsPtsAndAdtsFrame()
    {
        var sample = AudioSample.Parse([0, 0, 0, 0, 0, 0, 1, 0, 0xFF, 0xF1, 0x4C, 0x80, 1, 0x5F, 0xFC, 7], AudioCodec.Aac);

        Assert.Equal(256, sample.PtsUs);
        Assert.Equal(8, sample.Data.Length);
        Assert.Throws<InvalidDataException>(() => AudioSample.Parse(new byte[16], AudioCodec.Aac));
        Assert.Throws<InvalidDataException>(() => AudioSample.Parse(new byte[15], AudioCodec.Aac));
    }

    [Fact]
    public void Opus_IsNamedInHello_AndItsPacketsNeedNoHeader()
    {
        var parsed = Parse(""","audio":{"sampleRate":48000,"channels":2,"bitrate":128000,"codec":"opus"}""");

        Assert.Equal(AudioCodec.Opus, parsed.Audio!.Codec);
        Assert.Equal(parsed.Audio, HelloMessage.Parse(parsed.Serialize()).Audio);
        Assert.Equal(1, AudioSample.Parse([0, 0, 0, 0, 0, 0, 0, 5, 0xFC], AudioCodec.Opus).Data.Length);
        Assert.Throws<InvalidDataException>(() => AudioSample.Parse(new byte[8], AudioCodec.Opus));
        Assert.Throws<InvalidDataException>(
            () => Parse(""","audio":{"sampleRate":48000,"channels":2,"bitrate":128000,"codec":"mp3"}"""));
    }

    [Fact]
    public void Queue_DropsTheOldestWhenFull()
    {
        var queue = new AudioQueue();
        for (var i = 0; i <= AudioQueue.Capacity; i++)
        {
            queue.Offer(new AudioSample(i, new byte[] { 1 }));
        }

        Assert.Equal(AudioQueue.Capacity + 1, queue.Received);
        Assert.True(queue.Reader.TryRead(out var first));
        Assert.Equal(1, first.PtsUs);
    }

    private static AudioSample At(long ptsUs) => new(ptsUs, new byte[] { 1 });

    [Fact]
    public async Task VideoWaits_UntilAudioOfItsMomentArrives()
    {
        var queue = new AudioQueue();
        queue.Offer(At(1_000));
        var wait = queue.WaitForAsync(2_000, TestContext.Current.CancellationToken);
        Assert.False(wait.IsCompleted);

        queue.Offer(At(2_000));
        await wait;
    }

    [Fact]
    public async Task SilentAudio_StopsHoldingVideo_UntilItReturns()
    {
        var ct = TestContext.Current.CancellationToken;
        var queue = new AudioQueue();

        await queue.WaitForAsync(1_000, ct); // gives up after Patience
        Assert.True(queue.WaitForAsync(2_000, ct).IsCompleted);

        queue.Offer(At(2_000));
        var wait = queue.WaitForAsync(3_000, ct);
        Assert.False(wait.IsCompleted);
        queue.Complete();
        await wait;
    }
}
