using Windows.Media.Core;

namespace ScreenShare.App.Playback;

// H.264 ships with Windows. H.265 needs "HEVC Video Extensions" from the Microsoft Store or the PC maker.
internal static class HevcDecoder
{
    // false also when Windows cannot list its codecs.
    public static async Task<bool> IsPresentAsync()
    {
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
