using ScreenShare.Core.Playback;
using ScreenShare.Core.Protocol;
using Xunit;

namespace ScreenShare.Core.Tests;

public class ClipRecorderTests
{
    [Fact]
    public void WritesVideoBytesAndOneIndexLinePerFrame_AndNothingAfterDispose()
    {
        byte[] key = [0, 0, 0, 1, 19 << 1, 1, 3];
        byte[] delta = [0, 0, 1, 1 << 1, 1, 9];
        var path = Path.Combine(Path.GetTempPath(), $"clip-{Guid.NewGuid():N}");
        try
        {
            var recorder = new ClipRecorder(path, VideoCodec.H265);
            recorder.Write(new VideoSample(0, key));
            recorder.Write(new VideoSample(33_000, delta));
            recorder.Dispose();
            recorder.Write(new VideoSample(66_000, key));

            Assert.Equal(key.Concat(delta).ToArray(), File.ReadAllBytes(path + ".h265"));
            var lines = File.ReadAllLines(path + ".csv");
            Assert.Equal(3, lines.Length);
            Assert.EndsWith(",0,7,1", lines[1]);
            Assert.EndsWith(",33000,6,0", lines[2]);
        }
        finally
        {
            File.Delete(path + ".h265");
            File.Delete(path + ".csv");
        }
    }
}
