using ScreenShare.Core.Display;

namespace ScreenShare.Core.Video;

// The video of a session as Hello announced it, fixed for the session.
public sealed record VideoFormat(VideoCodec Codec, int Width, int Height, int Fps)
{
    public VideoShape Shape => new(Width, Height);
}
