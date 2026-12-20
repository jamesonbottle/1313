using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace ScreenShare.Core.Protocol;

public static class PairingCode
{
    public const int CertHashSize = 32;

    // First 4 bytes of SHA-256(certSha256 || nonce) as u32 big-endian, mod 1,000,000, 6 digits.
    public static string Compute(ReadOnlySpan<byte> certSha256, ReadOnlySpan<byte> nonce)
    {
        if (certSha256.Length != CertHashSize)
        {
            throw new ArgumentException("certSha256 must be 32 bytes.", nameof(certSha256));
        }

        if (nonce.Length != HelloMessage.NonceSize)
        {
            throw new ArgumentException("nonce must be 16 bytes.", nameof(nonce));
        }

        Span<byte> input = stackalloc byte[CertHashSize + HelloMessage.NonceSize];
        certSha256.CopyTo(input);
        nonce.CopyTo(input[CertHashSize..]);

        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(input, hash);

        var value = BinaryPrimitives.ReadUInt32BigEndian(hash);
        return (value % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }
}
