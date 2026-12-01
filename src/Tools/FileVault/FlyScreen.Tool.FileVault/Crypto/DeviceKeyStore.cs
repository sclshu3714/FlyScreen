using System.Security.Cryptography;
using System.Text;

namespace FlyScreen.Tool.FileVault.Crypto;

/// <summary>
/// 设备密钥存放在 VaultRoot 之外的稳定用户目录（不跟 Tools 安装目录，避免编译/重装丢失）。
/// Windows 用 DPAPI；其它平台写受限文件。
/// </summary>
internal sealed class DeviceKeyStore
{
    private readonly string _rootDir;

    /// <summary>稳定根：%LocalAppData%\FlyScreen\Vaults\.devices</summary>
    public static string StableRoot { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FlyScreen", "Vaults", ".devices");

    public DeviceKeyStore(string? toolDataDirectory = null)
    {
        // 主存稳定路径；toolDataDirectory 仅作旧位置迁移源
        _rootDir = StableRoot;
        Directory.CreateDirectory(_rootDir);

        if (!string.IsNullOrWhiteSpace(toolDataDirectory))
            TryMigrateFromLegacyDir(Path.Combine(toolDataDirectory, "devices"));

        // 兼容早期误写到 LocalAppData\FlyScreen\ToolData\file-vault\devices
        TryMigrateFromLegacyDir(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FlyScreen", "ToolData", "file-vault", "devices"));
    }

    public string GetPath(string vaultId)
    {
        ArgumentException.ThrowIfNullOrEmpty(vaultId);
        foreach (var c in Path.GetInvalidFileNameChars())
            if (vaultId.Contains(c))
                throw new ArgumentException("非法 vaultId", nameof(vaultId));
        return Path.Combine(_rootDir, vaultId + ".bin");
    }

    public bool Exists(string vaultId) => File.Exists(GetPath(vaultId));

    public byte[] GetOrCreate(string vaultId)
    {
        if (TryLoad(vaultId, out var existing) && existing != null)
            return existing;

        var key = VaultCrypto.GenerateKey();
        Persist(vaultId, key);
        return key;
    }

    public bool TryLoad(string vaultId, out byte[]? key)
    {
        key = null;
        var path = GetPath(vaultId);
        if (!File.Exists(path))
            return false;

        try
        {
            var blob = File.ReadAllBytes(path);
            key = Unprotect(blob, vaultId);
            return key.Length == VaultCrypto.MasterKeySize;
        }
        catch
        {
            key = null;
            return false;
        }
    }

    public void Replace(string vaultId, byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length != VaultCrypto.MasterKeySize)
            throw new ArgumentException("设备密钥须为 32 字节", nameof(key));
        Persist(vaultId, key);
    }

    public void Delete(string vaultId)
    {
        var path = GetPath(vaultId);
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>从旧 ToolData/devices 拷到稳定目录（不覆盖已有）。</summary>
    public void ImportLegacyDirectory(string? legacyDevicesDir)
    {
        if (!string.IsNullOrWhiteSpace(legacyDevicesDir))
            TryMigrateFromLegacyDir(legacyDevicesDir);
    }

    private void TryMigrateFromLegacyDir(string legacyDir)
    {
        try
        {
            if (!Directory.Exists(legacyDir)) return;
            foreach (var src in Directory.EnumerateFiles(legacyDir, "*.bin"))
            {
                var name = Path.GetFileName(src);
                var dest = Path.Combine(_rootDir, name);
                if (File.Exists(dest)) continue;
                File.Copy(src, dest, overwrite: false);
                TryRestrictUnixPermissions(dest);
            }
        }
        catch
        {
            // ignore
        }
    }

    private void Persist(string vaultId, byte[] key)
    {
        var path = GetPath(vaultId);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var protectedBlob = Protect(key, vaultId);
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, protectedBlob);
        File.Move(tmp, path, overwrite: true);
        TryRestrictUnixPermissions(path);
    }

    private static byte[] Protect(byte[] key, string vaultId)
    {
        if (OperatingSystem.IsWindows())
        {
            return ProtectedData.Protect(
                key,
                optionalEntropy: Encoding.UTF8.GetBytes(vaultId),
                scope: DataProtectionScope.CurrentUser);
        }

        return key.ToArray();
    }

    private static byte[] Unprotect(byte[] blob, string vaultId)
    {
        if (OperatingSystem.IsWindows())
        {
            return ProtectedData.Unprotect(
                blob,
                optionalEntropy: Encoding.UTF8.GetBytes(vaultId),
                scope: DataProtectionScope.CurrentUser);
        }

        return blob.ToArray();
    }

    private static void TryRestrictUnixPermissions(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        try
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch
        {
            // ignore
        }
    }
}
