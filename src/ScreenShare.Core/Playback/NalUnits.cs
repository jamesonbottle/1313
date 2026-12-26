using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Playback;

// The only reader of Annex B NAL headers. The codec is always given, never guessed from the bytes:
// an H.264 slice read as HEVC looks like a parameter set or a keyframe.
public static class NalUnits
{
    private const int H264Idr = 5;

    // BLA, IDR and CRA pictures.
    private const int HevcFirstKeyframe = 16;
    private const int HevcLastKeyframe = 21;

    private static ReadOnlySpan<byte> StartCode => [0, 0, 1];

    // A NAL unit follows each 00 00 01; its type is in the next byte.
    public static bool HasKeyframe(ReadOnlySpan<byte> accessUnit, VideoCodec codec)
    {
        while (true)
        {
            var at = accessUnit.IndexOf(StartCode);
            if (at < 0 || at + 3 >= accessUnit.Length)
            {
                return false;
            }

            var header = accessUnit[at + 3];
            var keyframe = codec == VideoCodec.Hevc
                ? ((header >> 1) & 0x3F) is >= HevcFirstKeyframe and <= HevcLastKeyframe
                : (header & 0x1F) == H264Idr;
            if (keyframe)
            {
                return true;
            }

            accessUnit = accessUnit[(at + 3)..];
        }
    }
}
