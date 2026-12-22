using ScreenShare.Core.Protocol;
using Windows.Media.Core;
using Windows.Media.MediaProperties;

namespace ScreenShare.App.Playback;

// The Media Foundation side of each codec: the stream description and whether this PC can decode it.
internal static class VideoDecoders
{
    public static VideoEncodingProperties Describe(VideoCodec codec) => codec == VideoCodec.H265
        ? VideoEncodingProperties.CreateHevc()
        : VideoEncodingProperties.CreateH264();

    // H.264 ships with Windows. H.265 needs "HEVC Video Extensions" from the Microsoft Store or the PC maker.
    // false also when Windows cannot list its codecs.
    public static async Task<bool> IsPresentAsync(VideoCodec codec)
    {
        if (codec != VideoCodec.H265)
        {
            return true;
        }

        try
        {
            var found = await new CodecQuery().FindAllAsync(
                CodecKind.Video, CodecCategory.Decoder, CodecSubtypes.VideoFormatHevc);
            return found.Count > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
