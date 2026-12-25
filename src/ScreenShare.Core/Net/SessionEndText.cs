using System.Globalization;
using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Net;

// What the window says about how a session ended.
public static class SessionEndText
{
    // null = nothing to say.
    public static string? For(SessionEnd end) => end switch
    {
        SessionEnd.Refused refused => Refusal(refused),
        SessionEnd.CaptureFailed => "The phone's screen capture failed.",
        SessionEnd.Broken broken => $"The connection failed: {broken.Error.Message}",
        _ => null,
    };

    private static string Refusal(SessionEnd.Refused refused) => (refused.Reason, refused.Hello) switch
    {
        (RejectReason.ProtocolVersion, _) =>
            "A phone was refused: its app and this one are different versions. Update both.",
        (RejectReason.NoH265Decoder, _) =>
            "A phone was refused: this PC has no H.265 decoder. " +
            "Install HEVC Video Extensions, or choose H.264 on the phone.",
        (RejectReason.SizeNotDecodable, { Video: var video }) => string.Create(
            CultureInfo.InvariantCulture,
            $"A phone was refused: this PC cannot decode {video.Codec.Label} at {video.Width}x{video.Height} " +
            $"(at most {video.Codec.MaxWidth} wide and {video.Codec.MaxHeight} high)."),
        _ => $"A phone was refused: {refused.Reason}.",
    };
}
