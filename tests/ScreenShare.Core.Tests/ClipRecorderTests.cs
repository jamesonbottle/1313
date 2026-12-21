using ScreenShare.Core.Playback;
using ScreenShare.Core.Protocol;
using Xunit;

namespace ScreenShare.Core.Tests;

public class ClipRecorderTests
{
    private static readonly byte[] Idr = [0, 0, 0, 1, 0x65, 3];
    private static readonly byte[] Delta = [0, 0, 1, 0x41, 9, 9];

    [Fact]
    public void Writes_VideoBytes_AndOneIndexLinePerFrame()
    {
        var path = Path.Combine(Path.GetTempPath(), $"clip-{Guid.NewGuid():N}");
        try
        {
            using (var recorder = new ClipRecorder(path))
            {
                recorder.Write(new VideoSample(0, Idr));
                recorder.Write(new VideoSample(33_000, Delta));
            }

            Assert.Equal(Idr.Concat(Delta).ToArray(), File.ReadAllBytes(path + ".h264"));
            var lines = File.ReadAllLines(path + ".csv");
            Assert.Equal("arrival_ms,pts_us,bytes,idr", lines[0]);
            Assert.Equal(3, lines.Length);
            Assert.EndsWith(",0,6,1", lines[1]);
            Assert.EndsWith(",33000,6,0", lines[2]);
        }
        finally
        {
            File.Delete(path + ".h264");
            File.Delete(path + ".csv");
        }
    }

    [Fact]
    public void Write_AfterDispose_IsIgnored()
    {
        var path = Path.Combine(Path.GetTempPath(), $"clip-{Guid.NewGuid():N}");
        try
        {
            var recorder = new ClipRecorder(path);
            recorder.Dispose();
            recorder.Write(new VideoSample(0, Idr));
            recorder.Dispose();

            Assert.Empty(File.ReadAllBytes(path + ".h264"));
        }
        finally
        {
            File.Delete(path + ".h264");
            File.Delete(path + ".csv");
        }
    }
}
