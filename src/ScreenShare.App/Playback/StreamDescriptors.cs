using ScreenShare.Core.Protocol;
using ScreenShare.Core.Video;
using Windows.Media.Core;
using Windows.Media.MediaProperties;

namespace ScreenShare.App.Playback;

// How Media Foundation is told what the streams of a session carry.
internal static class StreamDescriptors
{
    // MFAudioFormat_Opus. The system decoder needs no codec data beside rate and channels.
    private const string OpusSubtype = "{0000704F-0000-0010-8000-00AA00389B71}";

    public static VideoStreamDescriptor Video(VideoFormat format)
    {
        var video = Properties(format.Codec);
        video.Width = (uint)format.Width;
        video.Height = (uint)format.Height;
        video.FrameRate.Numerator = (uint)format.Fps;
        video.FrameRate.Denominator = 1;
        return new VideoStreamDescriptor(video);
    }

    public static AudioStreamDescriptor Audio(AudioFormat sound) => new(sound.Codec == AudioCodec.Opus
        ? new AudioEncodingProperties
        {
            Subtype = OpusSubtype,
            SampleRate = (uint)sound.SampleRate,
            ChannelCount = (uint)sound.Channels,
            Bitrate = (uint)sound.Bitrate,
        }
        : AudioEncodingProperties.CreateAacAdts(
            (uint)sound.SampleRate, (uint)sound.Channels, (uint)sound.Bitrate));

    // Both are Annex B with the parameter sets in the stream, one whole picture per sample.
    private static VideoEncodingProperties Properties(VideoCodec codec)
    {
        if (codec != VideoCodec.H265)
        {
            return VideoEncodingProperties.CreateH264();
        }

        // The subtype stays HEVC, which means whole pictures; HEVC_ES is a fragmented bitstream.
        var hevc = VideoEncodingProperties.CreateHevc();
        hevc.ProfileId = HevcProfileIds.MainChromaSubsampling420BitDepth8;
        return hevc;
    }
}
