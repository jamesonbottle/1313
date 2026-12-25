namespace ScreenShare.Core.Protocol;

public enum AudioCodec
{
    Aac, // AAC-LC in ADTS frames
    Opus, // bare 20 ms packets, 48 kHz
}

// The audio the phone announced in Hello. Bitrate is in bit/s.
public sealed record AudioFormat(int SampleRate, int Channels, int Bitrate, AudioCodec Codec)
{
    public const int MinBitrate = 64_000;
    public const int MaxBitrate = 320_000;

    // Samples in one Audio frame.
    public int SamplesPerFrame => Codec == AudioCodec.Opus ? 960 : 1024;

    // The Hello `audio.codec` value.
    public string CodecName => Codec == AudioCodec.Opus ? "opus" : "aac";

    public string CodecLabel => Codec == AudioCodec.Opus ? "Opus" : "AAC";
}
