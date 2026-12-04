using System.Text.Json.Serialization;

namespace FlyScreen.Tool.FileVault.Store;

public sealed class VaultManifestDto
{
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;

    [JsonPropertyName("vaultId")]
    public string VaultId { get; set; } = "";

    [JsonPropertyName("createdUtc")]
    public string CreatedUtc { get; set; } = "";

    /// <summary>V1 扁平字段；V2 请用 <see cref="Kdf"/>。</summary>
    [JsonPropertyName("kdf")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public object? KdfRaw { get; set; }

    [JsonIgnore]
    public VaultKdfDto? Kdf
    {
        get
        {
            if (KdfRaw is VaultKdfDto dto) return dto;
            if (KdfRaw is System.Text.Json.JsonElement el && el.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                return System.Text.Json.JsonSerializer.Deserialize<VaultKdfDto>(el.GetRawText());
            }
            return null;
        }
        set => KdfRaw = value;
    }

    /// <summary>V1 字符串形式 kdf（反序列化兼容）。</summary>
    [JsonIgnore]
    public string? KdfLegacyName =>
        KdfRaw is string s ? s
        : KdfRaw is System.Text.Json.JsonElement el && el.ValueKind == System.Text.Json.JsonValueKind.String
            ? el.GetString()
            : null;

    [JsonPropertyName("pbkdf2Iterations")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Pbkdf2Iterations { get; set; }

    [JsonPropertyName("saltBase64")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SaltBase64 { get; set; }

    [JsonPropertyName("slots")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<VaultKeySlotDto>? Slots { get; set; }

    [JsonPropertyName("deviceBinding")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DeviceBinding { get; set; }

    [JsonPropertyName("recoveryKeyId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RecoveryKeyId { get; set; }

    [JsonPropertyName("chunkSize")]
    public int ChunkSize { get; set; } = Crypto.VaultCrypto.DefaultChunkSize;

    [JsonPropertyName("entryCount")]
    public int EntryCount { get; set; }

    [JsonPropertyName("totalBytes")]
    public long TotalBytes { get; set; }

    [JsonIgnore]
    public bool IsV2 => SchemaVersion >= 2;

    public string ResolveSaltBase64()
    {
        if (Kdf != null && !string.IsNullOrEmpty(Kdf.SaltBase64))
            return Kdf.SaltBase64;
        return SaltBase64 ?? "";
    }
}

public sealed class VaultKdfDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "argon2id";

    [JsonPropertyName("memoryKiB")]
    public int MemoryKiB { get; set; } = Crypto.VaultCrypto.Argon2DefaultMemoryKiB;

    [JsonPropertyName("iterations")]
    public int Iterations { get; set; } = Crypto.VaultCrypto.Argon2DefaultIterations;

    [JsonPropertyName("parallelism")]
    public int Parallelism { get; set; } = Crypto.VaultCrypto.Argon2DefaultParallelism;

    [JsonPropertyName("saltBase64")]
    public string SaltBase64 { get; set; } = "";

    [JsonPropertyName("aadVersion")]
    public int AadVersion { get; set; } = 2;
}

public sealed class VaultKeySlotDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("file")]
    public string File { get; set; } = "";

    [JsonPropertyName("type")]
    public string Type { get; set; } = "";
}

public sealed class VaultIndexDto
{
    [JsonPropertyName("entries")]
    public List<VaultEntryDto> Entries { get; set; } = [];
}

public sealed class VaultEntryDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("parentId")]
    public string? ParentId { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("isDir")]
    public bool IsDir { get; set; }

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("modifiedUtc")]
    public string ModifiedUtc { get; set; } = "";

    [JsonPropertyName("contentHash")]
    public string? ContentHash { get; set; }

    [JsonPropertyName("dekWrappedBase64")]
    public string? DekWrappedBase64 { get; set; }

    [JsonPropertyName("chunkCount")]
    public int ChunkCount { get; set; }
}

public sealed class VaultSettingsDto
{
    [JsonPropertyName("activeVaultRoot")]
    public string? ActiveVaultRoot { get; set; }

    /// <summary>解锁后是否自动全量物化挂载；默认 false（大库慢）。</summary>
    [JsonPropertyName("autoMount")]
    public bool AutoMount { get; set; } = false;

    [JsonPropertyName("idleLockMinutes")]
    public int IdleLockMinutes { get; set; } = 10;

    [JsonPropertyName("secureDeleteSource")]
    public bool SecureDeleteSource { get; set; } = true;

    [JsonPropertyName("unlockFailCount")]
    public int UnlockFailCount { get; set; }

    [JsonPropertyName("unlockBackoffUntilUtc")]
    public string? UnlockBackoffUntilUtc { get; set; }

    /// <summary>V2 主口令连续成功解锁次数（用于移除 legacy slot）。</summary>
    [JsonPropertyName("v2UnlockSuccessCount")]
    public int V2UnlockSuccessCount { get; set; }
}

public enum VaultUninstallAction
{
    Cancel = 0,
    DecryptAndKeep = 1,
    Destroy = 2,
    KeepEncryptedUninstallTool = 3
}

public sealed class VaultEntryView
{
    public required string Id { get; init; }
    public string? ParentId { get; init; }
    public required string Name { get; init; }
    public bool IsDir { get; init; }
    public long Size { get; init; }
    public DateTimeOffset ModifiedUtc { get; init; }
}

public sealed class VaultProgress
{
    public string Phase { get; init; } = "";
    public string? CurrentName { get; init; }
    public long Done { get; init; }
    public long Total { get; init; }
}

/// <summary>创建或迁移后需向用户展示的恢复密钥。</summary>
public sealed class VaultRecoveryMaterial
{
    public required string FormattedKey { get; init; }
    public required string RecoveryKeyId { get; init; }
    public bool IsMigration { get; init; }
}
