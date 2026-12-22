using Windows.Media.Core;

namespace ScreenShare.App.Playback;

// Whether Media Foundation has an H.265 decoder. Many PCs need "HEVC Video Extensions" from the Microsoft Store.
internal static class HevcDecoder
{
    // false also when Windows cannot list its codecs.
    public static async Task<bool> IsInstalledAsync()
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
