using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using TNServicesApp_API.Common.Configuration;

namespace TNServicesApp_API.Common.Security;

/// <summary>
/// [17-12-2026] New. Encryption and code fingerprints with the server's own key (Crypto:DataKey), so what the database
/// keeps can't be read or checked without this server:
/// - <see cref="Encrypt"/>: AES-GCM (built into .NET). Layout: version (1 byte) | nonce (12) | tag (16) | cipher text.
///   The version byte lets a later key change keep reading older data.
/// - <see cref="CodeHash"/>: HMAC-SHA256 of a mail code with its step id. A plain SHA-256 of a 6-digit code could be
///   worked out from a copy of the database in a second; without the key it can't.
/// - <see cref="Aadhaar"/> [22-12-2026]: an Aadhaar number as the database keeps it (change 023).
/// Each use gets its own key, derived from the one secret (HKDF), so the two uses never share a key.
/// Thread-safe: no shared mutable state (an AesGcm object is made per call; it is cheap).
/// </summary>
public sealed class DataCrypto
{
    private const byte Version = 1;
    private const int NonceSize = 12, TagSize = 16, Header = 1 + NonceSize + TagSize;

    private readonly byte[] _encryptionKey;
    private readonly byte[] _codeKey;
    private readonly byte[] _aadhaarKey;   // [22-12-2026] change 023

    public DataCrypto(IOptions<CryptoOptions> options)
    {
        var secret = Convert.FromBase64String(options.Value.DataKey);   // checked at start-up (CryptoOptions.IsValid)
        _encryptionKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, info: "tns:data-encryption:v1"u8.ToArray());
        _codeKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, info: "tns:mail-code:v1"u8.ToArray());
        _aadhaarKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, info: "tns:aadhaar-fingerprint:v1"u8.ToArray());   // [22-12-2026]
        CryptographicOperations.ZeroMemory(secret);
    }

    public byte[] Encrypt(ReadOnlySpan<byte> plain)
    {
        var output = new byte[Header + plain.Length];
        output[0] = Version;
        var nonce = output.AsSpan(1, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_encryptionKey, TagSize);
        aes.Encrypt(nonce, plain, output.AsSpan(Header), output.AsSpan(1 + NonceSize, TagSize));
        return output;
    }

    /// <returns>null when the data was changed, is damaged, or was made with another key.</returns>
    public byte[]? Decrypt(ReadOnlySpan<byte> data)
    {
        if (data.Length < Header || data[0] != Version) return null;
        var plain = new byte[data.Length - Header];
        try
        {
            using var aes = new AesGcm(_encryptionKey, TagSize);
            aes.Decrypt(data.Slice(1, NonceSize), data[Header..], data.Slice(1 + NonceSize, TagSize), plain);
            return plain;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>Fingerprint of a mail code, tied to its step: the same code in another step gives another value.</summary>
    public string CodeHash(Guid challengeId, string code)
    {
        Span<byte> mac = stackalloc byte[32];
        HMACSHA256.HashData(_codeKey, Encoding.ASCII.GetBytes(challengeId.ToString("N") + ":" + code), mac);
        return Convert.ToHexStringLower(mac);   // 64 characters: dbo.MailCodes.CodeHash CHAR(64)
    }

    /// <summary>
    /// [22-12-2026] New (change 023). An Aadhaar number as the database keeps it, never plain (UIDAI: protected storage,
    /// masked display): Enc = encrypted (base64; only this server can read it back), Hash = keyed fingerprint (the same
    /// number always gives the same value, so the database can refuse a second account / registration with it, but a copy
    /// of the database can't be searched for a number without the key), Last4 = the only part ever shown (XXXX XXXX 1234).
    /// null when no number was given (a change that keeps the saved one).
    /// </summary>
    public AadhaarSecret? Aadhaar(string? text)
    {
        var digits = Security.Aadhaar.Clean(text);   // checked by [Aadhaar] already: a bad one never gets here
        if (digits is null) return null;
        var bytes = Encoding.ASCII.GetBytes(digits);
        Span<byte> mac = stackalloc byte[32];
        HMACSHA256.HashData(_aadhaarKey, bytes, mac);
        var secret = new AadhaarSecret(Convert.ToBase64String(Encrypt(bytes)), Convert.ToHexStringLower(mac), digits[8..]);
        CryptographicOperations.ZeroMemory(bytes);
        return secret;
    }
}

/// <summary>[22-12-2026] What the procedures get instead of the number (TNS_SP_Users / TNS_SP_Students: aadhaarEnc, aadhaarHash, aadhaarLast4).</summary>
public sealed record AadhaarSecret(string Enc, string Hash, string Last4);
