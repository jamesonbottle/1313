using ScreenShare.Core.Protocol;
using Windows.Media.Core;
using Windows.Media.MediaProperties;

namespace ScreenShare.App.Playback;

// The Media Foundation side of each codec: the stream description and whether this PC can decode it.
internal static class VideoDecoders
{
    // MF_MT_MPEG_SEQUENCE_HEADER.
    private static readonly Guid SequenceHeaderKey = new("3c036de7-3ad0-4c9e-9216-ee6d6ac21cb3");

    // sequenceHeader: VideoCodec.SequenceHeader of the first keyframe, empty for none.
    public static VideoEncodingProperties Describe(VideoCodec codec, byte[] sequenceHeader)
    {
        var video = codec == VideoCodec.H265
            ? VideoEncodingProperties.CreateHevc()
            : VideoEncodingProperties.CreateH264();
        if (sequenceHeader.Length > 0)
        {
            video.Properties[SequenceHeaderKey] = sequenceHeader;
        }

        return video;
    }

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
