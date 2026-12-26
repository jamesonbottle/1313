using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using ScreenShare.Core.Playback;
using ScreenShare.Core.Protocol;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Playback;

namespace ScreenShare.App.Playback;

// One Media Foundation decoder: a MediaStreamSource that pulls from the FrameQueue, and from the
// AudioQueue when the session has audio, into a MediaPlayer.
// Never recovers; after Failed it is disposed and a new one made. Events fire on media threads.
internal sealed class DecoderRun : IDisposable
{
    private readonly FrameQueue _frames;
    private readonly Action _onSample;
    private readonly Action<TimeSpan> _onRendered;
    private readonly AudioQueue _audio;
    private readonly DecoderGate _gate;
    private readonly TimeSpan _audioDuration;
    private readonly bool _hasAudio;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly CancellationTokenSource _stop = new();
    private readonly TimeSpan _frameDuration;
    private readonly MediaSource _source;
    private int _playing;

    // eAVEncH265VProfile_Main_420_8. The HEVC decoder wants the profile from the source.
    private const int HevcMainProfile = 1;

    public DecoderRun(
        FrameQueue frames,
        AudioQueue audio,
        HelloMessage hello,
        VideoCodec codec,
        Action onSample,
        Action<TimeSpan> onRendered)
    {
        _frames = frames;
        _audio = audio;
        _hasAudio = hello.Audio is not null;
        _gate = new DecoderGate(hello.Audio is null ? null : new PlaybackTimeline(), codec);
        _onSample = onSample;
        _onRendered = onRendered;
        _frameDuration = TimeSpan.FromSeconds(1.0 / hello.Fps);

        var video = codec == VideoCodec.Hevc
            ? VideoEncodingProperties.CreateHevc()
            : VideoEncodingProperties.CreateH264();
        if (codec == VideoCodec.Hevc)
        {
            video.ProfileId = HevcMainProfile;
        }

        video.Width = (uint)hello.Width;
        video.Height = (uint)hello.Height;
        video.FrameRate.Numerator = (uint)hello.Fps;
        video.FrameRate.Denominator = 1;

        var stream = new MediaStreamSource(new VideoStreamDescriptor(video))
        {
            IsLive = true,
            BufferTime = TimeSpan.Zero,
            CanSeek = false,
        };
        if (hello.Audio is { } sound)
        {
            stream.AddStreamDescriptor(new AudioStreamDescriptor(Describe(sound)));
            _audioDuration = TimeSpan.FromSeconds((double)sound.SamplesPerFrame / sound.SampleRate);
        }

        stream.Starting += (_, args) => args.Request.SetActualStartPosition(TimeSpan.Zero);
        stream.SampleRequested += OnSampleRequested;
        stream.SampleRendered += (_, args) => _onRendered(args.SampleLag);

        _source = MediaSource.CreateFromMediaStreamSource(stream);
        Player = new MediaPlayer { RealTimePlayback = true, AutoPlay = true };
        Player.MediaFailed += (_, args) => Failed?.Invoke($"Playback failed: {args.Error} {args.ErrorMessage}");
        Player.PlaybackSession.PositionChanged += (session, _) =>
        {
            if (session.Position > TimeSpan.Zero && Interlocked.Exchange(ref _playing, 1) == 0)
            {
                Playing?.Invoke();
            }
        };
        Player.Source = _source;
    }

    // MFAudioFormat_Opus. The system decoder (Windows 11 24H2) needs no codec data beside rate and channels.
    private const string OpusSubtype = "{0000704F-0000-0010-8000-00AA00389B71}";

    private static AudioEncodingProperties Describe(AudioFormat sound) => sound.Codec == AudioCodec.Opus
        ? new AudioEncodingProperties
        {
            Subtype = OpusSubtype,
            SampleRate = (uint)sound.SampleRate,
            ChannelCount = (uint)sound.Channels,
            Bitrate = (uint)sound.Bitrate,
        }
        : AudioEncodingProperties.CreateAacAdts(
            (uint)sound.SampleRate, (uint)sound.Channels, (uint)sound.Bitrate);

    public MediaPlayer Player { get; }

    // Size of the decoded picture; 0 until the player knows it.
    public int Width => (int)Player.PlaybackSession.NaturalVideoWidth;

    public int Height => (int)Player.PlaybackSession.NaturalVideoHeight;

    // Raised once, when decoded video starts to advance.
    public event Action? Playing;

    public event Action<string>? Failed;

    // Cancel first: a pending request must not take another frame from the queue.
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
            request.Sample = request.StreamDescriptor is AudioStreamDescriptor
                ? await NextAudioAsync()
                : await NextSampleAsync();
        }
        catch (OperationCanceledException)
        {
            // Disposed.
        }
        catch (Exception ex)
        {
            // An escaped exception in an async void handler would end the process.
            Failed?.Invoke($"Playback failed: {ex.Message}");
        }
        finally
        {
            deferral.Complete();
        }
    }

    private async Task<MediaStreamSample?> NextAudioAsync()
    {
        while (await _audio.Reader.WaitToReadAsync(_stop.Token))
        {
            _stop.Token.ThrowIfCancellationRequested();
            if (!_audio.Reader.TryRead(out var frame) ||
                !_gate.TryAdmit(frame, _clock.Elapsed, out var timestamp))
            {
                continue;
            }

            var sample = MediaStreamSample.CreateFromBuffer(frame.Data.ToArray().AsBuffer(), timestamp);
            sample.Duration = _audioDuration;
            sample.KeyFrame = true;
            return sample;
        }

        return null;
    }

    // null = the queue is complete, which ends the stream.
    private async Task<MediaStreamSample?> NextSampleAsync()
    {
        while (await _frames.Reader.WaitToReadAsync(_stop.Token))
        {
            _stop.Token.ThrowIfCancellationRequested();
            if (!_frames.Reader.TryRead(out var frame))
            {
                continue;
            }

            // Held back until the sound of the same moment is here, so the two play together.
            if (_hasAudio)
            {
                await _audio.WaitForAsync(frame.PtsUs, _stop.Token);
            }

            if (!_gate.TryAdmit(frame, _clock.Elapsed, out var timestamp, out var keyframe))
            {
                continue;
            }

            var sample = MediaStreamSample.CreateFromBuffer(frame.AccessUnit.ToArray().AsBuffer(), timestamp);
            sample.Duration = _frameDuration;
            sample.KeyFrame = keyframe;
            _onSample();
            return sample;
        }

        return null;
    }
}
