using System.Security.Cryptography;
using System.Text;

namespace AuthZ.Core.Security;

// Enkripsi AES-256-GCM + PBKDF2-SHA256 untuk Master Passphrase Vault & Backup Portabel (.authz)
public static class VaultCryptoService
{
    private static readonly byte[] MagicHeader = Encoding.ASCII.GetBytes("AUTHZ1\0\0"); // 8 byte
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32;
    private const int DefaultIterations = 310_000;

    public static byte[] EncryptWithPassphrase(byte[] plaintext, string passphrase, int iterations = DefaultIterations)
    {
        if (string.IsNullOrEmpty(passphrase))
        {
            throw new ArgumentException("Passphrase cannot be empty.", nameof(passphrase));
        }

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var key = DeriveKey(passphrase, salt, iterations);

        try
        {
            var ciphertext = new byte[plaintext.Length];
            var tag = new byte[TagSize];

            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, plaintext, ciphertext, tag, MagicHeader);

            using var ms = new MemoryStream(MagicHeader.Length + 4 + SaltSize + NonceSize + TagSize + ciphertext.Length);
            ms.Write(MagicHeader);
            ms.Write(BitConverter.GetBytes(iterations));
            ms.Write(salt);
            ms.Write(nonce);
            ms.Write(tag);
            ms.Write(ciphertext);
            return ms.ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public static byte[] DecryptWithPassphrase(byte[] envelope, string passphrase)
    {
        if (string.IsNullOrEmpty(passphrase))
        {
            throw new ArgumentException("Passphrase cannot be empty.", nameof(passphrase));
        }

        var minLen = MagicHeader.Length + 4 + SaltSize + NonceSize + TagSize;
        if (envelope.Length < minLen)
        {
            throw new CryptographicException("Invalid encrypted AuthZ payload (too short).");
        }

        if (!envelope.AsSpan(0, MagicHeader.Length).SequenceEqual(MagicHeader))
        {
            throw new CryptographicException("Unrecognized AuthZ encrypted file header.");
        }

        var offset = MagicHeader.Length;
        var iterations = BitConverter.ToInt32(envelope, offset);
        offset += 4;
        if (iterations < 10_000 || iterations > 2_000_000)
        {
            throw new CryptographicException("Invalid PBKDF2 iteration count in payload.");
        }

        var salt = envelope.AsSpan(offset, SaltSize);
        offset += SaltSize;

        var nonce = envelope.AsSpan(offset, NonceSize);
        offset += NonceSize;

        var tag = envelope.AsSpan(offset, TagSize);
        offset += TagSize;

        var ciphertext = envelope.AsSpan(offset);
        var key = DeriveKey(passphrase, salt, iterations);

        try
        {
            var plaintext = new byte[ciphertext.Length];
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, MagicHeader);
            return plaintext;
        }
        catch (AuthenticationTagMismatchException)
        {
            throw new CryptographicException("Incorrect passphrase or corrupted encrypted payload.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public static bool HasEncryptedHeader(byte[] data)
        => data.Length >= MagicHeader.Length && data.AsSpan(0, MagicHeader.Length).SequenceEqual(MagicHeader);

    private static byte[] DeriveKey(string passphrase, ReadOnlySpan<byte> salt, int iterations)
    {
        var passBytes = Encoding.UTF8.GetBytes(passphrase);
        try
        {
            return Rfc2898DeriveBytes.Pbkdf2(passBytes, salt, iterations, HashAlgorithmName.SHA256, KeySize);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passBytes);
        }
    }
}
