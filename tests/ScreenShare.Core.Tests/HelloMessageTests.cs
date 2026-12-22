using System.Text;
using ScreenShare.Core.Protocol;
using Xunit;

namespace ScreenShare.Core.Tests;

public class HelloMessageTests
{
    private const string NonceHex = "000102030405060708090a0b0c0d0e0f";

    // Valid Hello with one field replaced by raw JSON text; null removes the field.
    private static byte[] WithField(string field, string? rawJson)
    {
        var fields = new Dictionary<string, string>
        {
            ["proto"] = "1",
            ["name"] = "\"Pixel 9\"",
            ["width"] = "1920",
            ["height"] = "1080",
            ["fps"] = "30",
            ["input"] = "false",
            ["nonce"] = $"\"{NonceHex}\"",
        };
        if (rawJson is null)
        {
            fields.Remove(field);
        }
        else
        {
            fields[field] = rawJson;
        }

        var body = string.Join(",", fields.Select(pair => $"\"{pair.Key}\":{pair.Value}"));
        return Encoding.UTF8.GetBytes("{" + body + "}");
    }

    [Fact]
    public void Parse_SpecShape()
    {
        var json = Encoding.UTF8.GetBytes(
            "{\"proto\":1,\"name\":\"Pixel 9\",\"width\":1920,\"height\":1080,\"fps\":30,\"input\":false,"
            + "\"nonce\":\"" + NonceHex + "\"}");

        var hello = HelloMessage.Parse(json);

        Assert.Equal("Pixel 9", hello.Name);
        Assert.Equal(1920, hello.Width);
        Assert.Equal(1080, hello.Height);
        Assert.Equal(30, hello.Fps);
        Assert.False(hello.Input);
        Assert.Equal(Convert.FromHexString(NonceHex), hello.Nonce);
    }

    [Fact]
    public void Serialize_ThenParse_RoundTrips()
    {
        var original = new HelloMessage("Galaxy S25", 1080, 2340, 60, true, Convert.FromHexString(NonceHex));

        var parsed = HelloMessage.Parse(original.Serialize());

        Assert.Equal(original.Name, parsed.Name);
        Assert.Equal(original.Width, parsed.Width);
        Assert.Equal(original.Height, parsed.Height);
        Assert.Equal(original.Fps, parsed.Fps);
        Assert.True(parsed.Input);
        Assert.Equal(original.Nonce, parsed.Nonce);
    }

    [Fact]
    public void Serialize_WritesLowercaseNonceAndProto()
    {
        var hello = new HelloMessage("P", 1, 1, 1, false, Convert.FromHexString("ABCDEF00000000000000000000000000"));

        var json = Encoding.UTF8.GetString(hello.Serialize());

        Assert.Contains("\"proto\":1", json);
        Assert.Contains("\"nonce\":\"abcdef00000000000000000000000000\"", json);
    }

    [Fact]
    public void Parse_InputAbsent_MeansFalse()
    {
        var hello = HelloMessage.Parse(WithField("input", null));

        Assert.False(hello.Input);
    }

    [Fact]
    public void Parse_InputTrue()
    {
        var hello = HelloMessage.Parse(WithField("input", "true"));

        Assert.True(hello.Input);
    }

    [Fact]
    public void Parse_IgnoresUnknownFields()
    {
        var hello = HelloMessage.Parse(WithField("extra", "{\"a\":[1,2]}"));

        Assert.Equal("Pixel 9", hello.Name);
    }

    [Fact]
    public void Parse_AcceptsUppercaseNonce()
    {
        var hello = HelloMessage.Parse(WithField("nonce", $"\"{NonceHex.ToUpperInvariant()}\""));

        Assert.Equal(Convert.FromHexString(NonceHex), hello.Nonce);
    }

    [Theory]
    [InlineData("width", "1")]
    [InlineData("width", "8192")]
    [InlineData("height", "1")]
    [InlineData("height", "8192")]
    [InlineData("fps", "1")]
    [InlineData("fps", "120")]
    public void Parse_AcceptsLimits(string field, string value)
    {
        var hello = HelloMessage.Parse(WithField(field, value));

        Assert.NotNull(hello);
    }

    [Fact]
    public void Parse_AcceptsNameOf64Characters()
    {
        var hello = HelloMessage.Parse(WithField("name", $"\"{new string('a', 64)}\""));

        Assert.Equal(64, hello.Name.Length);
    }

    [Theory]
    [InlineData("proto", null)]
    [InlineData("proto", "2")]
    [InlineData("proto", "0")]
    [InlineData("proto", "\"1\"")]
    [InlineData("name", null)]
    [InlineData("name", "\"\"")]
    [InlineData("name", "\"   \"")]
    [InlineData("name", "\"a\\u0007b\"")]
    [InlineData("name", "\"a\\nb\"")]
    [InlineData("name", "123")]
    [InlineData("width", null)]
    [InlineData("width", "0")]
    [InlineData("width", "-1")]
    [InlineData("width", "8193")]
    [InlineData("width", "1920.5")]
    [InlineData("width", "\"1920\"")]
    [InlineData("height", null)]
    [InlineData("height", "0")]
    [InlineData("height", "8193")]
    [InlineData("fps", null)]
    [InlineData("fps", "0")]
    [InlineData("fps", "121")]
    [InlineData("input", "1")]
    [InlineData("input", "null")]
    [InlineData("input", "\"true\"")]
    [InlineData("nonce", null)]
    [InlineData("nonce", "\"\"")]
    [InlineData("nonce", "\"0001\"")]
    [InlineData("nonce", "\"000102030405060708090a0b0c0d0e0f00\"")]
    [InlineData("nonce", "\"zz0102030405060708090a0b0c0d0e0f\"")]
    [InlineData("nonce", "12345")]
    public void Parse_RejectsInvalidField(string field, string? rawJson)
    {
        Assert.Throws<InvalidDataException>(() => HelloMessage.Parse(WithField(field, rawJson)));
    }

    [Fact]
    public void Parse_VideoCodecAbsent_MeansH264()
    {
        Assert.Equal(VideoCodec.H264, HelloMessage.Parse(WithField("videoCodec", null)).Video);
    }

    [Fact]
    public void Serialize_H265_RoundTrips()
    {
        var original = new HelloMessage(
            "P", 288, 640, 30, false, Convert.FromHexString(NonceHex), Video: VideoCodec.H265);

        Assert.Equal(VideoCodec.H265, HelloMessage.Parse(original.Serialize()).Video);
    }

    [Theory]
    [InlineData("\"vp9\"")]
    [InlineData("1")]
    [InlineData("null")]
    public void Parse_RejectsUnknownVideoCodec(string rawJson)
    {
        Assert.Throws<InvalidDataException>(() => HelloMessage.Parse(WithField("videoCodec", rawJson)));
    }

    [Fact]
    public void Parse_RejectsNameOf65Characters()
    {
        Assert.Throws<InvalidDataException>(
            () => HelloMessage.Parse(WithField("name", $"\"{new string('a', 65)}\"")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("42")]
    [InlineData("[]")]
    [InlineData("{\"proto\":1")]
    public void Parse_RejectsNonObjectOrBrokenJson(string text)
    {
        Assert.Throws<InvalidDataException>(() => HelloMessage.Parse(Encoding.UTF8.GetBytes(text)));
    }
}
