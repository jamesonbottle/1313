using ScreenShare.Core.Video;
using Windows.Media.Core;

namespace ScreenShare.App.Playback;

// The codecs this PC can decode, asked once at start.
internal static class VideoDecoders
{
    public static async Task<IReadOnlySet<VideoCodec>> FindAsync()
    {
        // H.264 ships with Windows. The H.265 decoder is an add-on: "HEVC Video Extensions" or the PC maker's.
        var found = new HashSet<VideoCodec> { VideoCodec.H264 };
        var hevc = await new CodecQuery().FindAllAsync(
            CodecKind.Video, CodecCategory.Decoder, CodecSubtypes.VideoFormatHevc);
        if (hevc.Count > 0)
        {
            found.Add(VideoCodec.H265);
        }

        return found;
    }
}
