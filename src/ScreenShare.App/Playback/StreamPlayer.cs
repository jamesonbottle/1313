using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using ScreenShare.Core.Playback;
using ScreenShare.Core.Protocol;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Playback;

namespace ScreenShare.App.Playback;

// Plays one session's H.264: a MediaStreamSource pulls from the FrameQueue, Media Foundation decodes.
// Events fire on media threads.
public sealed class StreamPlayer : IDisposable
{
    private readonly FrameQueue _frames;
    private readonly CancellationTokenSource _stop = new();
    private readonly MediaSource _source;
    private bool _playing;
    private bool _needKeyframe = true; // a decoder starts clean only on an IDR
    private long _pulled;
    private readonly TimeSpan _frameDuration;
    private readonly Stopwatch _clock = new();

    public StreamPlayer(FrameQueue frames, int width, int height, int fps)
    {
        _frames = frames;
        _frameDuration = TimeSpan.FromSeconds(1.0 / fps);

        var video = VideoEncodingProperties.CreateH264();
        video.Width = (uint)width;
        video.Height = (uint)height;
        video.FrameRate.Numerator = (uint)fps;
        video.FrameRate.Denominator = 1;

        var stream = new MediaStreamSource(new VideoStreamDescriptor(video))
        {
            IsLive = true,
            BufferTime = TimeSpan.Zero,
            CanSeek = false,
        };
        stream.Starting += (_, args) => args.Request.SetActualStartPosition(TimeSpan.Zero);
        stream.SampleRequested += OnSampleRequested;

        _source = MediaSource.CreateFromMediaStreamSource(stream);
        Player = new MediaPlayer { RealTimePlayback = true, AutoPlay = true };
        Player.MediaFailed += (_, args) => Failed?.Invoke($"Playback failed: {args.Error} {args.ErrorMessage}");
        Player.PlaybackSession.PositionChanged += (session, _) =>
        {
            if (!_playing && session.Position > TimeSpan.Zero)
            {
                _playing = true;
                Playing?.Invoke();
            }
        };
        Player.Source = _source;
    }

    public MediaPlayer Player { get; }

    // Samples handed to the decoder so far, for the on-screen stats.
    public long Pulled => Interlocked.Read(ref _pulled);

    // Raised once, when decoded video starts to advance.
    public event Action? Playing;

    public event Action<string>? Failed;

    public void Dispose()
    {
        _stop.Cancel();
        Player.Dispose();
        _source.Dispose();
    }

    private async void OnSampleRequested(MediaStreamSource sender, MediaStreamSourceSampleRequestedEventArgs args)
    {
        var request = args.Request;
        var deferral = request.GetDeferral();
        try
        {
            while (await _frames.Reader.WaitToReadAsync(_stop.Token))
            {
                if (!_frames.Reader.TryRead(out var frame))
                {
                    continue;
                }

                // A replacement player inherits queued delta frames; skip them until the next IDR.
                if (_needKeyframe && !FrameQueue.ContainsIdr(frame.AccessUnit.Span))
                {
                    continue;
                }

                _needKeyframe = false;
                request.Sample = ToSample(frame);
                Interlocked.Increment(ref _pulled);
                break;
            }

            // Leaving Sample null ends the stream.
        }
        catch (OperationCanceledException)
        {
            // Disposed.
        }
        finally
        {
            deferral.Complete();
        }
    }

    // Stamped with the PC's own clock at the moment Media Foundation asks, not the phone's pts: the two
    // clocks drift, and a live renderer drops every sample that is behind its clock. Order is the same
    // because the stream has no B-frames.
    private MediaStreamSample ToSample(VideoSample frame)
    {
        _clock.Start(); // no-op after the first sample
        var accessUnit = frame.AccessUnit.Span;
        var sample = MediaStreamSample.CreateFromBuffer(accessUnit.ToArray().AsBuffer(), _clock.Elapsed);
        sample.Duration = _frameDuration;
        sample.KeyFrame = FrameQueue.ContainsIdr(accessUnit);
        return sample;
    }
}
