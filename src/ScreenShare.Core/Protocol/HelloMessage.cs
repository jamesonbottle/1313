using System.Buffers;
using System.Text.Json;

namespace ScreenShare.Core.Protocol;

public sealed record HelloMessage(string Name, int Width, int Height, int Fps, bool Input, byte[] Nonce, AudioFormat? Audio = null)
{
    // Absent on the wire = H.264, which is then not written either.
    public VideoCodec Video { get; init; } = VideoCodec.H264;

    public const int ProtoVersion = 1;
    public const int NonceSize = 16;
    public const int MaxNameLength = 64;
    public const int MaxDimension = 8192;
    public const int MaxFps = 120;

    // Any violation of the PROTOCOL.md limits throws InvalidDataException.
    public static HelloMessage Parse(ReadOnlyMemory<byte> utf8Json)
    {
        try
        {
            using var document = JsonDocument.Parse(utf8Json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw Invalid("Hello must be a JSON object.");
            }

            if (ReadInt(root, "proto") != ProtoVersion)
            {
                throw Invalid("Unsupported protocol version.");
            }

            var name = ReadString(root, "name");
            if (string.IsNullOrWhiteSpace(name) || name.Length > MaxNameLength || name.Any(char.IsControl))
            {
                throw Invalid("Hello name must be 1 to 64 printable characters.");
            }

            var width = ReadInt(root, "width");
            var height = ReadInt(root, "height");
            if (width is < 1 or > MaxDimension || height is < 1 or > MaxDimension)
            {
                throw Invalid("Hello size is out of range.");
            }

            var fps = ReadInt(root, "fps");
            if (fps is < 1 or > MaxFps)
            {
                throw Invalid("Hello fps is out of range.");
            }

            var input = false;
            if (root.TryGetProperty("input", out var inputElement))
            {
                input = inputElement.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => throw Invalid("Hello field 'input' must be a boolean."),
                };
            }

            return new HelloMessage(name, width, height, fps, input, ReadNonce(root), ReadAudio(root))
            {
                Video = ReadVideoCodec(root),
            };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new InvalidDataException("Hello is not valid JSON.", ex);
        }
    }

    public byte[] Serialize()
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("proto", ProtoVersion);
            writer.WriteString("name", Name);
            writer.WriteNumber("width", Width);
            writer.WriteNumber("height", Height);
            writer.WriteNumber("fps", Fps);
            writer.WriteBoolean("input", Input);
            writer.WriteString("nonce", Convert.ToHexStringLower(Nonce));
            if (Video != VideoCodec.H264)
            {
                writer.WriteString("videoCodec", Video.WireName);
            }

            if (Audio is { } audio)
            {
                writer.WriteStartObject("audio");
                writer.WriteNumber("sampleRate", audio.SampleRate);
                writer.WriteNumber("channels", audio.Channels);
                writer.WriteNumber("bitrate", audio.Bitrate);
                writer.WriteString("codec", audio.CodecName);
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    private static InvalidDataException Invalid(string message) => new(message);

    private static int ReadInt(JsonElement root, string key)
    {
        if (!root.TryGetProperty(key, out var element)
            || element.ValueKind != JsonValueKind.Number
            || !element.TryGetInt32(out var value))
        {
            throw Invalid($"Hello field '{key}' is missing or not an integer.");
        }

        return value;
    }

    private static string ReadString(JsonElement root, string key)
    {
        if (!root.TryGetProperty(key, out var element) || element.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"Hello field '{key}' is missing or not a string.");
        }

        return element.GetString()!;
    }

    private static VideoCodec ReadVideoCodec(JsonElement root) =>
        !root.TryGetProperty("videoCodec", out _)
            ? VideoCodec.H264
            : VideoCodec.FromWireName(ReadString(root, "videoCodec"))
                ?? throw Invalid("Hello video codec is not supported.");

    // Absent = no audio.
    private static AudioFormat? ReadAudio(JsonElement root)
    {
        if (!root.TryGetProperty("audio", out var audio))
        {
            return null;
        }

        if (audio.ValueKind != JsonValueKind.Object)
        {
            throw Invalid("Hello field 'audio' must be an object.");
        }

        var sampleRate = ReadInt(audio, "sampleRate");
        var channels = ReadInt(audio, "channels");
        var bitrate = ReadInt(audio, "bitrate");
        if (sampleRate is not (44100 or 48000)
            || channels is < 1 or > 2
            || bitrate is < AudioFormat.MinBitrate or > AudioFormat.MaxBitrate)
        {
            throw Invalid("Hello audio format is out of range.");
        }

        // Absent = AAC.
        var codec = AudioCodec.Aac;
        if (audio.TryGetProperty("codec", out _))
        {
            codec = ReadString(audio, "codec") switch
            {
                "aac" => AudioCodec.Aac,
                "opus" when sampleRate == 48000 => AudioCodec.Opus,
                _ => throw Invalid("Hello audio codec is not supported."),
            };
        }

        return new AudioFormat(sampleRate, channels, bitrate, codec);
    }

    private static byte[] ReadNonce(JsonElement root)
    {
        var hex = ReadString(root, "nonce");
        if (hex.Length != NonceSize * 2)
        {
            throw Invalid("Hello nonce must be 32 hex characters.");
        }

        try
        {
            return Convert.FromHexString(hex);
        }
        catch (FormatException)
        {
            throw Invalid("Hello nonce is not hex.");
        }
    }
}
