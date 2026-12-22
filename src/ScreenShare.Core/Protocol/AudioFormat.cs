namespace ScreenShare.Core.Protocol;

// The audio the phone announced in Hello: AAC-LC in ADTS frames. Bitrate is in bit/s.
public sealed record AudioFormat(int SampleRate, int Channels, int Bitrate)
{
    public const int SamplesPerFrame = 1024;
    public const int MinBitrate = 64_000;
    public const int MaxBitrate = 320_000;
}
