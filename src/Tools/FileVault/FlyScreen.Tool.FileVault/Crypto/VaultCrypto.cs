using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;

namespace FlyScreen.Tool.FileVault.Crypto;

/// <summary>保险箱密码学原语：V1 PBKDF2 + V2 Argon2id/HKDF + AES-256-GCM。</summary>
internal static class VaultCrypto
{
    public const int MasterKeySize = 32;
    public const int NonceSize = 12;
    public const int TagSize = 16;
    public const int SaltSize = 16;
    public const int RecoveryKeySize = 16;
    public const int DefaultChunkSize = 1 * 1024 * 1024;
    public const int DefaultPbkdf2Iterations = 600_000;

    public const int Argon2DefaultMemoryKiB = 65536;
    public const int Argon2DefaultIterations = 3;
    public const int Argon2DefaultParallelism = 2;
    public const int Argon2FallbackMemoryKiB = 32768;
    public const int Argon2FallbackIterations = 4;

    public const string InfoKekV2Prefix = "flyvault/kek/v2/";
    public const string InfoIndexV2 = "flyvault/index/v2";
    public const string InfoDekV2 = "flyvault/dek/v2";
    public const string InfoRecoveryV2 = "flyvault/recovery/v2";

    public static byte[] GenerateKey(int size = MasterKeySize)
    {
        var key = new byte[size];
        RandomNumberGenerator.Fill(key);
        return key;
    }

    public static byte[] DeriveKek(string password, byte[] salt, int iterations)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        ArgumentNullException.ThrowIfNull(salt);
        if (iterations < 100_000)
            throw new ArgumentOutOfRangeException(nameof(iterations));

        return Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            MasterKeySize);
    }

    public static byte[] DeriveKekV2(string passphrase, byte[] salt, int memKiB, int iters, int lanes)
    {
        ArgumentException.ThrowIfNullOrEmpty(passphrase);
        ArgumentNullException.ThrowIfNull(salt);
        if (memKiB < 8_192) throw new ArgumentOutOfRangeException(nameof(memKiB));
        if (iters < 1) throw new ArgumentOutOfRangeException(nameof(iters));
        if (lanes < 1) throw new ArgumentOutOfRangeException(nameof(lanes));

        using var argon = new Argon2id(Encoding.UTF8.GetBytes(passphrase));
        argon.Salt = salt;
        argon.MemorySize = memKiB;
        argon.Iterations = iters;
        argon.DegreeOfParallelism = lanes;
        return argon.GetBytes(MasterKeySize);
    }

    public static byte[] CombineKek(byte[] kPwd, byte[] kDev, byte[] salt, string vaultId)
    {
        ArgumentNullException.ThrowIfNull(kPwd);
        ArgumentNullException.ThrowIfNull(kDev);
        ArgumentNullException.ThrowIfNull(salt);
        ArgumentException.ThrowIfNullOrEmpty(vaultId);

        var ikm = new byte[kPwd.Length + kDev.Length];
        Buffer.BlockCopy(kPwd, 0, ikm, 0, kPwd.Length);
        Buffer.BlockCopy(kDev, 0, ikm, kPwd.Length, kDev.Length);
        try
        {
            return HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                ikm,
                MasterKeySize,
                salt,
                Encoding.UTF8.GetBytes(InfoKekV2Prefix + vaultId));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(ikm);
        }
    }

    public static byte[] DeriveRecoveryWrappingKey(byte[] recoveryKey, byte[] salt, string vaultId)
    {
        ArgumentNullException.ThrowIfNull(recoveryKey);
        ArgumentNullException.ThrowIfNull(salt);
        ArgumentException.ThrowIfNullOrEmpty(vaultId);
        return HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            recoveryKey,
            MasterKeySize,
            salt,
            Encoding.UTF8.GetBytes(InfoRecoveryV2 + "/" + vaultId));
    }

    public static byte[] DeriveSubkey(byte[] masterKey, string info)
    {
        ArgumentNullException.ThrowIfNull(masterKey);
        ArgumentException.ThrowIfNullOrEmpty(info);
        return HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            masterKey,
            MasterKeySize,
            salt: null,
            info: Encoding.UTF8.GetBytes(info));
    }

    public static byte[] BuildKeyWrapAad(string vaultId, VaultKdfParams kdf)
    {
        ArgumentException.ThrowIfNullOrEmpty(vaultId);
        ArgumentNullException.ThrowIfNull(kdf);
        var payload = $"{vaultId}|{kdf.Id}|{kdf.MemoryKiB}|{kdf.Iterations}|{kdf.Parallelism}|{kdf.AadVersion}|{kdf.SaltBase64}";
        return Encoding.UTF8.GetBytes(payload);
    }

    public static (int MemoryKiB, int Iterations, int Parallelism) CalibrateArgon2()
    {
        var memKiB = Argon2DefaultMemoryKiB;
        var iters = Argon2DefaultIterations;
        var lanes = Math.Clamp(Environment.ProcessorCount, 1, Argon2DefaultParallelism);

        try
        {
            var available = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            if (available > 0)
            {
                var capKiB = (int)Math.Min(Argon2DefaultMemoryKiB, Math.Max(8_192, available / 8 / 1024));
                memKiB = capKiB;
            }
        }
        catch
        {
            // keep defaults
        }

        if (memKiB < Argon2DefaultMemoryKiB)
        {
            memKiB = Math.Max(Argon2FallbackMemoryKiB, memKiB);
            iters = Argon2FallbackIterations;
        }

        var salt = GenerateKey(SaltSize);
        var probe = "flyvault-calibrate-" + Guid.NewGuid().ToString("N");
        var sw = Stopwatch.StartNew();
        var derived = DeriveKekV2(probe, salt, memKiB, iters, lanes);
        sw.Stop();
        CryptographicOperations.ZeroMemory(derived);

        // 过快则略增迭代；过慢则降内存
        if (sw.ElapsedMilliseconds < 200 && memKiB >= Argon2DefaultMemoryKiB)
            iters = Math.Min(6, iters + 1);
        else if (sw.ElapsedMilliseconds > 800)
        {
            memKiB = Argon2FallbackMemoryKiB;
            iters = Argon2FallbackIterations;
        }

        return (memKiB, iters, lanes);
    }

    public static byte[] AesGcmEncrypt(byte[] key, ReadOnlySpan<byte> plain, ReadOnlySpan<byte> aad = default)
    {
        var nonce = new byte[NonceSize];
        RandomNumberGenerator.Fill(nonce);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];
        using var gcm = new AesGcm(key, TagSize);
        gcm.Encrypt(nonce, plain, cipher, tag, aad);

        var result = new byte[NonceSize + TagSize + cipher.Length];
        Buffer.BlockCopy(nonce, 0, result, 0, NonceSize);
        Buffer.BlockCopy(tag, 0, result, NonceSize, TagSize);
        Buffer.BlockCopy(cipher, 0, result, NonceSize + TagSize, cipher.Length);
        return result;
    }

    public static byte[] AesGcmDecrypt(byte[] key, ReadOnlySpan<byte> package, ReadOnlySpan<byte> aad = default)
    {
        if (package.Length < NonceSize + TagSize)
            throw new CryptographicException("密文过短");

        var nonce = package[..NonceSize];
        var tag = package.Slice(NonceSize, TagSize);
        var cipher = package[(NonceSize + TagSize)..];
        var plain = new byte[cipher.Length];
        using var gcm = new AesGcm(key, TagSize);
        gcm.Decrypt(nonce, cipher, tag, plain, aad);
        return plain;
    }

    /// <summary>分块加密：每块独立 nonce；前 4 字节为块序号（大端）写入 AAD。</summary>
    public static byte[] EncryptChunk(byte[] dek, int chunkIndex, ReadOnlySpan<byte> plain)
    {
        Span<byte> aad = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(aad, chunkIndex);
        return AesGcmEncrypt(dek, plain, aad);
    }

    public static byte[] DecryptChunk(byte[] dek, int chunkIndex, ReadOnlySpan<byte> package)
    {
        Span<byte> aad = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(aad, chunkIndex);
        return AesGcmDecrypt(dek, package, aad);
    }

    public static byte[] WrapKey(byte[] wrappingKey, byte[] payload, ReadOnlySpan<byte> aad = default)
        => AesGcmEncrypt(wrappingKey, payload, aad);

    public static byte[] UnwrapKey(byte[] wrappingKey, byte[] package, ReadOnlySpan<byte> aad = default)
        => AesGcmDecrypt(wrappingKey, package, aad);

    public static string Sha256Hex(Stream stream)
    {
        stream.Position = 0;
        var hash = SHA256.HashData(stream);
        stream.Position = 0;
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string Sha256Hex(ReadOnlySpan<byte> data)
        => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    /// <summary>128-bit → Base32（无填充），按 XXXXX-XXXXX-… 分组。</summary>
    public static string FormatRecoveryKey(byte[] key16)
    {
        if (key16.Length != RecoveryKeySize)
            throw new ArgumentException("恢复密钥须为 16 字节", nameof(key16));
        var b32 = ToBase32(key16);
        var sb = new StringBuilder(b32.Length + b32.Length / 5);
        for (var i = 0; i < b32.Length; i++)
        {
            if (i > 0 && i % 5 == 0) sb.Append('-');
            sb.Append(b32[i]);
        }
        return sb.ToString();
    }

    public static byte[] ParseRecoveryKey(string formatted)
    {
        ArgumentException.ThrowIfNullOrEmpty(formatted);
        var raw = formatted.Trim().Replace("-", "", StringComparison.Ordinal)
            .Replace(" ", "", StringComparison.Ordinal)
            .ToUpperInvariant();
        return FromBase32(raw);
    }

    private static string ToBase32(byte[] data)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var sb = new StringBuilder((data.Length * 8 + 4) / 5);
        var buffer = 0;
        var bitsLeft = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bitsLeft += 8;
            while (bitsLeft >= 5)
            {
                bitsLeft -= 5;
                sb.Append(alphabet[(buffer >> bitsLeft) & 31]);
            }
        }
        if (bitsLeft > 0)
            sb.Append(alphabet[(buffer << (5 - bitsLeft)) & 31]);
        return sb.ToString();
    }

    private static byte[] FromBase32(string text)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var output = new List<byte>(text.Length * 5 / 8 + 1);
        var buffer = 0;
        var bitsLeft = 0;
        foreach (var c in text)
        {
            var val = alphabet.IndexOf(c);
            if (val < 0) throw new FormatException("恢复密钥格式无效");
            buffer = (buffer << 5) | val;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                bitsLeft -= 8;
                output.Add((byte)((buffer >> bitsLeft) & 0xFF));
            }
        }
        return output.ToArray();
    }
}

/// <summary>V2 KDF 参数快照（写入 manifest 与 AAD）。</summary>
internal sealed class VaultKdfParams
{
    public string Id { get; init; } = "argon2id";
    public int MemoryKiB { get; init; } = VaultCrypto.Argon2DefaultMemoryKiB;
    public int Iterations { get; init; } = VaultCrypto.Argon2DefaultIterations;
    public int Parallelism { get; init; } = VaultCrypto.Argon2DefaultParallelism;
    public string SaltBase64 { get; init; } = "";
    public int AadVersion { get; init; } = 2;
}
