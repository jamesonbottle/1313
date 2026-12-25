using System.Buffers;
using System.Text.Json;
using ScreenShare.Core.Video;

namespace ScreenShare.Core.Protocol;

// Audio null = the session has none.
public sealed record HelloMessage(string Name, VideoFormat Video, bool Input, byte[] Nonce, AudioFormat? Audio)
{
    public const int ProtoVersion = 2;
    public const int NonceSize = 16;
    public const int MaxNameLength = 64;
    public const int MaxDimension = 8192;
    public const int MaxFps = 120;

    // ProtocolVersionException for a Hello of another version, InvalidDataException for any other
    // violation of PROTOCOL.md.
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

            var proto = ReadInt(root, "proto");
            if (proto != ProtoVersion)
            {
                throw new ProtocolVersionException(proto);
            }

            var name = ReadString(root, "name");
            if (string.IsNullOrWhiteSpace(name) || name.Length > MaxNameLength || name.Any(char.IsControl))
            {
                throw Invalid("Hello name must be 1 to 64 printable characters.");
            }

            return new HelloMessage(name, ReadVideo(root), ReadBool(root, "input"), ReadNonce(root), ReadAudio(root));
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
            writer.WriteString("videoCodec", Video.Codec.WireName);
            writer.WriteNumber("width", Video.Width);
            writer.WriteNumber("height", Video.Height);
            writer.WriteNumber("fps", Video.Fps);
            writer.WriteBoolean("input", Input);
            writer.WriteString("nonce", Convert.ToHexStringLower(Nonce));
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

    private static bool ReadBool(JsonElement root, string key)
    {
        if (!root.TryGetProperty(key, out var element) || element.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw Invalid($"Hello field '{key}' is missing or not a boolean.");
        }

        return element.GetBoolean();
    }

    private static VideoFormat ReadVideo(JsonElement root)
    {
        var codec = VideoCodec.FromWireName(ReadString(root, "videoCodec"))
            ?? throw Invalid("Hello video codec is not supported.");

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

        return new VideoFormat(codec, width, height, fps);
    }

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

        var codec = ReadString(audio, "codec") switch
        {
            "aac" => AudioCodec.Aac,
            "opus" when sampleRate == 48000 => AudioCodec.Opus,
            _ => throw Invalid("Hello audio codec is not supported."),
        };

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
