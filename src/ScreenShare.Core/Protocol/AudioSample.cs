using System.Buffers.Binary;

namespace ScreenShare.Core.Protocol;

public readonly record struct AudioSample(long PtsUs, ReadOnlyMemory<byte> Data)
{
    private const int AdtsHeaderSize = 7;

    // Audio frame payload: ptsUs i64 big-endian, then one AAC frame with its ADTS header, or one Opus packet.
    public static AudioSample Parse(byte[] payload, AudioCodec codec = AudioCodec.Aac)
    {
        var header = codec == AudioCodec.Aac ? AdtsHeaderSize : 0;
        if (payload.Length <= VideoSample.PtsSize + header)
        {
            throw new InvalidDataException("Audio frame is too short.");
        }

        var ptsUs = BinaryPrimitives.ReadInt64BigEndian(payload);
        if (ptsUs < 0)
        {
            throw new InvalidDataException("Audio timestamp is negative.");
        }

        var data = payload.AsMemory(VideoSample.PtsSize);
        if (codec == AudioCodec.Aac && (data.Span[0] != 0xFF || (data.Span[1] & 0xF0) != 0xF0))
        {
            throw new InvalidDataException("Audio frame has no ADTS header.");
        }

        return new AudioSample(ptsUs, data);
    }
}
