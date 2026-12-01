using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FlyScreen.Tool.FileVault.Crypto;

namespace FlyScreen.Tool.FileVault.Store;

/// <summary>保险箱落盘仓库：创建/打开/索引/对象读写（V1 + V2）。</summary>
internal sealed class VaultRepository
{
    public const string ManifestName = "vault.manifest.json";
    public const string KeyWrapName = "keywrap.bin";
    public const string KeyWrapV1Name = "keywrap.v1.bin";
    public const string KeyWrapV2Name = "keywrap.v2.bin";
    public const string KeyWrapRecoveryName = "keywrap.recovery.bin";
    public const string IndexName = "vault.db.enc";
    public const string ObjectsDir = "objects";
    public const string FlyVaultExt = ".flyvault";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    private byte[]? _mk;
    private byte[]? _kIndex;
    private byte[]? _kDekWrap;
    private VaultManifestDto? _manifest;
    private VaultIndexDto _index = new();
    private Dictionary<string, VaultEntryDto> _byId = new(StringComparer.Ordinal);
    private DeviceKeyStore _deviceKeys = new();
    private bool _needsRebind;

    public string Root { get; private set; } = "";
    public bool IsUnlocked => _mk != null;
    public VaultManifestDto? Manifest => _manifest;
    public IReadOnlyDictionary<string, VaultEntryDto> Entries => _byId;
    public bool NeedsDeviceRebind => _needsRebind;
    public VaultRecoveryMaterial? LastRecoveryMaterial { get; private set; }

    public void SetDeviceKeyStore(DeviceKeyStore store) => _deviceKeys = store;

    public static bool LooksLikeVault(string root)
    {
        if (!Directory.Exists(root)) return false;
        if (!File.Exists(Path.Combine(root, ManifestName))) return false;
        return File.Exists(Path.Combine(root, KeyWrapV2Name))
               || File.Exists(Path.Combine(root, KeyWrapName))
               || File.Exists(Path.Combine(root, KeyWrapV1Name));
    }

    /// <summary>创建 V2 保险箱；返回恢复密钥材料（须由 UI 强制抄写）。</summary>
    public VaultRecoveryMaterial Create(string root, string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        root = Path.GetFullPath(root);
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.Combine(root, ObjectsDir));

        if (LooksLikeVault(root))
            throw new InvalidOperationException("目标目录已是保险箱");

        var vaultId = Guid.NewGuid().ToString("N");
        var (memKiB, iters, lanes) = VaultCrypto.CalibrateArgon2();
        var salt = VaultCrypto.GenerateKey(VaultCrypto.SaltSize);
        var kdf = new VaultKdfDto
        {
            Id = "argon2id",
            MemoryKiB = memKiB,
            Iterations = iters,
            Parallelism = lanes,
            SaltBase64 = Convert.ToBase64String(salt),
            AadVersion = 2
        };

        var mk = VaultCrypto.GenerateKey();
        var kDev = _deviceKeys.GetOrCreate(vaultId);
        var recoveryKey = VaultCrypto.GenerateKey(VaultCrypto.RecoveryKeySize);
        var recoveryKeyId = Guid.NewGuid().ToString("N");

        try
        {
            WriteV2KeyMaterial(root, vaultId, password, kdf, mk, kDev, recoveryKey);
        }
        catch
        {
            _deviceKeys.Delete(vaultId);
            throw;
        }

        var manifest = new VaultManifestDto
        {
            SchemaVersion = 2,
            VaultId = vaultId,
            CreatedUtc = DateTimeOffset.UtcNow.ToString("O"),
            Kdf = kdf,
            DeviceBinding = true,
            RecoveryKeyId = recoveryKeyId,
            ChunkSize = VaultCrypto.DefaultChunkSize,
            Slots =
            [
                new VaultKeySlotDto { Id = "main", File = KeyWrapV2Name, Type = "pwd+device" },
                new VaultKeySlotDto { Id = "recovery", File = KeyWrapRecoveryName, Type = "recovery-key" }
            ]
        };

        Root = root;
        _manifest = manifest;
        SetMasterKey(mk);
        _index = new VaultIndexDto();
        RebuildMap();
        PersistManifest();
        PersistIndexUnlocked();

        var material = new VaultRecoveryMaterial
        {
            FormattedKey = VaultCrypto.FormatRecoveryKey(recoveryKey),
            RecoveryKeyId = recoveryKeyId,
            IsMigration = false
        };
        LastRecoveryMaterial = material;
        CryptographicOperations.ZeroMemory(recoveryKey);
        CryptographicOperations.ZeroMemory(kDev);
        return material;
    }

    public void OpenLocked(string root)
    {
        root = Path.GetFullPath(root);
        if (!LooksLikeVault(root))
            throw new InvalidOperationException("不是有效的保险箱目录");
        var json = File.ReadAllText(Path.Combine(root, ManifestName));
        _manifest = JsonSerializer.Deserialize<VaultManifestDto>(json, JsonOptions)
                    ?? throw new InvalidDataException("manifest 损坏");
        // 兼容 V1：kdf 可能是字符串
        if (_manifest.SchemaVersion < 2 && _manifest.Kdf == null)
        {
            _manifest.KdfRaw = _manifest.KdfLegacyName ?? "PBKDF2-SHA256";
        }
        Root = root;
        Lock();
    }

    /// <summary>
    /// 口令解锁。V1 成功后默认静默迁 V2，并通过 <see cref="LastRecoveryMaterial"/> 交出恢复密钥。
    /// </summary>
    /// <param name="migrateToV2">
    /// 卸载解密等一次性读出场景应传 false，避免仅为导出而改写库并依赖 Argon2 迁移路径。
    /// </param>
    public void Unlock(string password, bool migrateToV2 = true)
    {
        if (_manifest == null || string.IsNullOrEmpty(Root))
            throw new InvalidOperationException("保险箱未打开");
        ArgumentException.ThrowIfNullOrEmpty(password);
        LastRecoveryMaterial = null;
        _needsRebind = false;

        if (_manifest.IsV2)
        {
            UnlockV2Password(password);
            return;
        }

        UnlockV1Password(password);
        if (migrateToV2)
            LastRecoveryMaterial = MigrateToV2InPlace(password);
    }

    public void UnlockWithRecoveryKey(string recoveryKeyFormatted)
    {
        if (_manifest == null || string.IsNullOrEmpty(Root))
            throw new InvalidOperationException("保险箱未打开");
        if (!_manifest.IsV2)
            throw new InvalidOperationException("当前保险箱不支持恢复密钥");

        var kdf = RequireKdf();
        var salt = Convert.FromBase64String(kdf.SaltBase64);
        var aad = VaultCrypto.BuildKeyWrapAad(_manifest.VaultId, ToKdfParams(kdf));
        var recoveryKey = VaultCrypto.ParseRecoveryKey(recoveryKeyFormatted);
        byte[]? wrapKey = null;
        try
        {
            if (recoveryKey.Length != VaultCrypto.RecoveryKeySize)
                throw new UnauthorizedAccessException("解锁失败");

            wrapKey = VaultCrypto.DeriveRecoveryWrappingKey(recoveryKey, salt, _manifest.VaultId);
            var wrapPath = ResolveSlotFile("recovery") ?? Path.Combine(Root, KeyWrapRecoveryName);
            var wrap = File.ReadAllBytes(wrapPath);
            var mk = VaultCrypto.UnwrapKey(wrapKey, wrap, aad);
            SetMasterKey(mk);
            _needsRebind = true;
            LoadIndexUnlocked();
        }
        catch (CryptographicException)
        {
            throw new UnauthorizedAccessException("解锁失败");
        }
        catch (FormatException)
        {
            throw new UnauthorizedAccessException("解锁失败");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(recoveryKey);
            if (wrapKey != null) CryptographicOperations.ZeroMemory(wrapKey);
        }
    }

    /// <summary>恢复成功后重新绑定本机：新设备密钥 + 新恢复密钥。</summary>
    public VaultRecoveryMaterial RebindDeviceAfterRecovery(string password)
    {
        EnsureUnlocked();
        if (_manifest == null || !_manifest.IsV2)
            throw new InvalidOperationException("仅 V2 可重绑");
        ArgumentException.ThrowIfNullOrEmpty(password);

        var kdf = RequireKdf();
        var vaultId = _manifest.VaultId;
        var newDev = VaultCrypto.GenerateKey();
        var recoveryKey = VaultCrypto.GenerateKey(VaultCrypto.RecoveryKeySize);
        var recoveryKeyId = Guid.NewGuid().ToString("N");

        WriteV2KeyMaterial(Root, vaultId, password, kdf, _mk!, newDev, recoveryKey);
        _deviceKeys.Replace(vaultId, newDev);
        _manifest.RecoveryKeyId = recoveryKeyId;
        _manifest.DeviceBinding = true;
        PersistManifest();
        _needsRebind = false;

        var material = new VaultRecoveryMaterial
        {
            FormattedKey = VaultCrypto.FormatRecoveryKey(recoveryKey),
            RecoveryKeyId = recoveryKeyId,
            IsMigration = false
        };
        LastRecoveryMaterial = material;
        CryptographicOperations.ZeroMemory(recoveryKey);
        CryptographicOperations.ZeroMemory(newDev);
        return material;
    }

    public void RemoveLegacySlot()
    {
        if (_manifest == null || string.IsNullOrEmpty(Root) || !_manifest.IsV2)
            return;
        var legacy = Path.Combine(Root, KeyWrapV1Name);
        if (File.Exists(legacy))
        {
            try { File.Delete(legacy); } catch { /* ignore */ }
        }
        if (_manifest.Slots != null)
            _manifest.Slots.RemoveAll(s => string.Equals(s.Id, "legacy", StringComparison.OrdinalIgnoreCase));
        PersistManifest();
    }

    public void Lock()
    {
        ZeroKey(ref _mk);
        ZeroKey(ref _kIndex);
        ZeroKey(ref _kDekWrap);
        _needsRebind = false;
        _index = new VaultIndexDto();
        _byId = new Dictionary<string, VaultEntryDto>(StringComparer.Ordinal);
    }

    public IReadOnlyList<VaultEntryView> ListChildren(string? parentId)
    {
        EnsureUnlocked();
        return _index.Entries
            .Where(e => SameParent(e.ParentId, parentId))
            .OrderByDescending(e => e.IsDir)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .Select(ToView)
            .ToList();
    }

    private static bool SameParent(string? a, string? b)
        => string.IsNullOrEmpty(a)
            ? string.IsNullOrEmpty(b)
            : string.Equals(a, b, StringComparison.Ordinal);

    public VaultEntryView? Get(string id)
    {
        EnsureUnlocked();
        return _byId.TryGetValue(id, out var e) ? ToView(e) : null;
    }

    public string GetVirtualPath(string id)
    {
        EnsureUnlocked();
        var parts = new List<string>();
        var cur = id;
        var guard = 0;
        while (!string.IsNullOrEmpty(cur) && guard++ < 256)
        {
            if (!_byId.TryGetValue(cur, out var e))
                break;
            parts.Add(e.Name);
            cur = e.ParentId ?? "";
            if (string.IsNullOrEmpty(e.ParentId))
                break;
        }
        parts.Reverse();
        return "/" + string.Join("/", parts);
    }

    public bool TryResolveVirtualPath(string virtualPath, out string? folderId)
    {
        folderId = null;
        EnsureUnlocked();
        var raw = (virtualPath ?? "").Trim().Replace('\\', '/');
        if (string.IsNullOrEmpty(raw) || raw == "/")
            return true;

        var parts = raw.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string? parent = null;
        foreach (var name in parts)
        {
            var hit = _index.Entries.FirstOrDefault(e =>
                e.IsDir
                && string.Equals(e.ParentId, parent, StringComparison.Ordinal)
                && string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
            if (hit == null)
            {
                folderId = null;
                return false;
            }
            parent = hit.Id;
        }
        folderId = parent;
        return true;
    }

    public VaultEntryDto EnsureDirectory(string? parentId, string name)
    {
        EnsureUnlocked();
        name = SanitizeName(name);
        var existing = _index.Entries.FirstOrDefault(e =>
            e.IsDir
            && string.Equals(e.ParentId, parentId, StringComparison.Ordinal)
            && string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing != null) return existing;

        var entry = new VaultEntryDto
        {
            Id = Guid.NewGuid().ToString("N"),
            ParentId = parentId,
            Name = name,
            IsDir = true,
            ModifiedUtc = DateTimeOffset.UtcNow.ToString("O")
        };
        _index.Entries.Add(entry);
        _byId[entry.Id] = entry;
        PersistIndexUnlocked();
        return entry;
    }

    public VaultEntryDto CreateUniqueDirectory(string? parentId, string baseName)
    {
        EnsureUnlocked();
        baseName = SanitizeName(baseName);
        return EnsureDirectory(parentId, ResolveUniqueName(parentId, baseName, isDir: true));
    }

    public VaultEntryDto ImportFile(
        string? parentId,
        string sourcePath,
        bool secureDeleteSource,
        IProgress<VaultProgress>? progress,
        CancellationToken ct)
    {
        EnsureUnlocked();
        var name = SanitizeName(Path.GetFileName(sourcePath));
        var info = new FileInfo(sourcePath);
        if (!info.Exists)
            throw new FileNotFoundException(sourcePath);

        var dek = VaultCrypto.GenerateKey();
        var id = Guid.NewGuid().ToString("N");
        var blobPath = Path.Combine(Root, ObjectsDir, id + ".blob");
        var chunkSize = _manifest!.ChunkSize;
        var chunkCount = 0;
        string contentHash;

        using (var src = File.OpenRead(sourcePath))
        {
            contentHash = VaultCrypto.Sha256Hex(src);
            using var dst = File.Create(blobPath);
            var buf = new byte[chunkSize];
            long done = 0;
            int read;
            while ((read = src.Read(buf, 0, buf.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                var enc = VaultCrypto.EncryptChunk(dek, chunkCount, buf.AsSpan(0, read));
                var lenPrefix = new byte[4];
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(lenPrefix, enc.Length);
                dst.Write(lenPrefix);
                dst.Write(enc);
                chunkCount++;
                done += read;
                progress?.Report(new VaultProgress
                {
                    Phase = "import",
                    CurrentName = name,
                    Done = done,
                    Total = info.Length
                });
            }
        }

        var wrappedDek = WrapDek(dek);
        CryptographicOperations.ZeroMemory(dek);

        var entry = new VaultEntryDto
        {
            Id = id,
            ParentId = parentId,
            Name = ResolveUniqueName(parentId, name, isDir: false),
            IsDir = false,
            Size = info.Length,
            ModifiedUtc = info.LastWriteTimeUtc.ToString("O"),
            ContentHash = contentHash,
            DekWrappedBase64 = Convert.ToBase64String(wrappedDek),
            ChunkCount = chunkCount
        };
        _index.Entries.Add(entry);
        _byId[entry.Id] = entry;
        UpdateManifestStats();
        PersistIndexUnlocked();

        if (secureDeleteSource)
            SecureDelete.File(sourcePath);

        return entry;
    }

    public void ExportFile(string entryId, string destPath, IProgress<VaultProgress>? progress, CancellationToken ct)
    {
        EnsureUnlocked();
        if (!_byId.TryGetValue(entryId, out var entry) || entry.IsDir)
            throw new InvalidOperationException("不是文件条目");

        var dek = UnwrapDek(entry);
        var blobPath = Path.Combine(Root, ObjectsDir, entry.Id + ".blob");
        var destDir = Path.GetDirectoryName(destPath);
        if (!string.IsNullOrEmpty(destDir))
            Directory.CreateDirectory(destDir);

        try
        {
            using var src = File.OpenRead(blobPath);
            using var dst = File.Create(destPath);
            long done = 0;
            for (var i = 0; i < entry.ChunkCount; i++)
            {
                ct.ThrowIfCancellationRequested();
                var lenBuf = new byte[4];
                if (src.Read(lenBuf, 0, 4) != 4)
                    throw new InvalidDataException("blob 损坏");
                var len = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(lenBuf);
                var enc = new byte[len];
                if (src.Read(enc, 0, len) != len)
                    throw new InvalidDataException("blob 损坏");
                var plain = VaultCrypto.DecryptChunk(dek, i, enc);
                dst.Write(plain);
                done += plain.Length;
                progress?.Report(new VaultProgress
                {
                    Phase = "export",
                    CurrentName = entry.Name,
                    Done = done,
                    Total = entry.Size
                });
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dek);
        }
    }

    public void ExportTree(string? parentId, string destDir, IProgress<VaultProgress>? progress, CancellationToken ct)
    {
        EnsureUnlocked();
        Directory.CreateDirectory(destDir);
        foreach (var child in ListChildren(parentId))
        {
            ct.ThrowIfCancellationRequested();
            var target = Path.Combine(destDir, child.Name);
            if (child.IsDir)
                ExportTree(child.Id, target, progress, ct);
            else
                ExportFile(child.Id, target, progress, ct);
        }
    }

    public void DeleteEntry(string id, bool recursive)
    {
        EnsureUnlocked();
        if (!_byId.TryGetValue(id, out var entry))
            return;

        if (entry.IsDir)
        {
            var children = _index.Entries
                .Where(e => string.Equals(e.ParentId, id, StringComparison.Ordinal))
                .Select(e => e.Id)
                .ToList();
            if (children.Count > 0 && !recursive)
                throw new InvalidOperationException("目录非空");
            foreach (var c in children)
                DeleteEntry(c, recursive: true);
        }
        else
        {
            var blob = Path.Combine(Root, ObjectsDir, entry.Id + ".blob");
            SecureDelete.File(blob);
        }

        _index.Entries.RemoveAll(e => string.Equals(e.Id, id, StringComparison.Ordinal));
        _byId.Remove(id);
        UpdateManifestStats();
        PersistIndexUnlocked();
    }

    public void RenameEntry(string id, string newName)
    {
        EnsureUnlocked();
        if (!_byId.TryGetValue(id, out var entry))
            throw new InvalidOperationException("条目不存在");
        newName = SanitizeName(newName);
        if (string.Equals(entry.Name, newName, StringComparison.OrdinalIgnoreCase))
            return;
        if (NameTaken(entry.ParentId, newName, id))
            throw new InvalidOperationException("名称已存在");
        entry.Name = newName;
        entry.ModifiedUtc = DateTimeOffset.UtcNow.ToString("O");
        PersistIndexUnlocked();
    }

    public void MoveEntry(string id, string? newParentId)
    {
        EnsureUnlocked();
        if (!_byId.TryGetValue(id, out var entry))
            throw new InvalidOperationException("条目不存在");
        if (string.Equals(entry.ParentId, newParentId, StringComparison.Ordinal))
            return;
        if (entry.IsDir && IsUnder(newParentId, id))
            throw new InvalidOperationException("不能移动到自身内部");
        var name = entry.Name;
        entry.ParentId = newParentId;
        if (NameTaken(newParentId, name, entry.Id))
            entry.Name = ResolveUniqueName(newParentId, name, entry.IsDir);
        entry.ModifiedUtc = DateTimeOffset.UtcNow.ToString("O");
        PersistIndexUnlocked();
    }

    public void CopyEntry(string id, string? newParentId)
    {
        EnsureUnlocked();
        if (!_byId.TryGetValue(id, out var entry))
            throw new InvalidOperationException("条目不存在");
        if (entry.IsDir && IsUnder(newParentId, id))
            throw new InvalidOperationException("不能复制到自身内部");
        CopyEntryCore(entry, newParentId);
        UpdateManifestStats();
        PersistIndexUnlocked();
    }

    public void DestroyVault()
    {
        var vaultId = _manifest?.VaultId;
        Lock();
        if (string.IsNullOrEmpty(Root) || !Directory.Exists(Root))
            return;
        SecureDelete.DirectoryTree(Root);
        if (!string.IsNullOrEmpty(vaultId))
            _deviceKeys.Delete(vaultId);
        Root = "";
        _manifest = null;
        LastRecoveryMaterial = null;
    }

    public void ExportArchive(string flyVaultPath, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(Root) || !Directory.Exists(Root))
            throw new InvalidOperationException("保险箱不存在");
        if (IsUnlocked)
            throw new InvalidOperationException("请先锁定再导出备份包");

        var dest = Path.GetFullPath(flyVaultPath);
        var destDir = Path.GetDirectoryName(dest);
        if (!string.IsNullOrEmpty(destDir))
            Directory.CreateDirectory(destDir);
        if (File.Exists(dest))
            File.Delete(dest);

        ZipFile.CreateFromDirectory(Root, dest, CompressionLevel.Optimal, includeBaseDirectory: false);
        ct.ThrowIfCancellationRequested();
    }

    public static void ImportArchive(string flyVaultPath, string destRoot)
    {
        destRoot = Path.GetFullPath(destRoot);
        if (Directory.Exists(destRoot) && Directory.EnumerateFileSystemEntries(destRoot).Any())
            throw new InvalidOperationException("目标目录非空");
        Directory.CreateDirectory(destRoot);
        ZipFile.ExtractToDirectory(flyVaultPath, destRoot);
        if (!LooksLikeVault(destRoot))
        {
            SecureDelete.DirectoryTree(destRoot);
            throw new InvalidDataException("备份包不是有效保险箱");
        }
    }

    public void RelocateRoot(string newRoot)
    {
        newRoot = Path.GetFullPath(newRoot);
        Root = newRoot;
    }

    public IEnumerable<VaultEntryDto> EnumerateFiles()
    {
        EnsureUnlocked();
        return _index.Entries.Where(e => !e.IsDir);
    }

    private void UnlockV1Password(string password)
    {
        var saltB64 = _manifest!.SaltBase64 ?? "";
        if (string.IsNullOrEmpty(saltB64))
            throw new InvalidDataException("manifest 缺少 salt");
        var salt = Convert.FromBase64String(saltB64);
        var iterations = _manifest.Pbkdf2Iterations > 0
            ? _manifest.Pbkdf2Iterations
            : VaultCrypto.DefaultPbkdf2Iterations;
        var kek = VaultCrypto.DeriveKek(password, salt, iterations);
        var wrapPath = File.Exists(Path.Combine(Root, KeyWrapName))
            ? Path.Combine(Root, KeyWrapName)
            : Path.Combine(Root, KeyWrapV1Name);
        var wrap = File.ReadAllBytes(wrapPath);
        try
        {
            var mk = VaultCrypto.UnwrapKey(kek, wrap);
            // V1：index/DEK 直接用 MK
            ZeroKey(ref _mk);
            ZeroKey(ref _kIndex);
            ZeroKey(ref _kDekWrap);
            _mk = mk;
            _kIndex = mk.ToArray();
            _kDekWrap = mk.ToArray();
        }
        catch (CryptographicException)
        {
            throw new UnauthorizedAccessException("解锁失败");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }

        LoadIndexUnlocked();
    }

    private void UnlockV2Password(string password)
    {
        var kdf = RequireKdf();
        var salt = Convert.FromBase64String(kdf.SaltBase64);
        var hasDevice = _deviceKeys.TryLoad(_manifest!.VaultId, out var kDev) && kDev != null;
        if (!hasDevice)
        {
            // 设备密钥丢失（常见于 Tools/ToolData 被清理）：先试 legacy 口令槽，成功则重新绑定本机
            if (TryUnlockLegacySlot(password))
            {
                ResealMainSlotWithDevice(password);
                return;
            }
            throw new UnauthorizedAccessException("device-missing");
        }

        byte[]? kPwd = null;
        byte[]? kek = null;
        try
        {
            kPwd = VaultCrypto.DeriveKekV2(password, salt, kdf.MemoryKiB, kdf.Iterations, kdf.Parallelism);
            kek = VaultCrypto.CombineKek(kPwd, kDev!, salt, _manifest.VaultId);
            var aad = VaultCrypto.BuildKeyWrapAad(_manifest.VaultId, ToKdfParams(kdf));
            var wrapPath = ResolveSlotFile("main") ?? Path.Combine(Root, KeyWrapV2Name);
            var wrap = File.ReadAllBytes(wrapPath);
            var mk = VaultCrypto.UnwrapKey(kek, wrap, aad);
            SetMasterKey(mk);
            LoadIndexUnlocked();
        }
        catch (CryptographicException)
        {
            // 尝试 legacy PBKDF2 slot（迁移期）
            if (TryUnlockLegacySlot(password))
            {
                // 口令正确但主槽失败（设备密钥与 wrap 不一致）→ 用当前 MK 重封主槽
                ResealMainSlotWithDevice(password);
                return;
            }
            throw new UnauthorizedAccessException("解锁失败");
        }
        finally
        {
            if (kPwd != null) CryptographicOperations.ZeroMemory(kPwd);
            if (kek != null) CryptographicOperations.ZeroMemory(kek);
            if (kDev != null) CryptographicOperations.ZeroMemory(kDev);
        }
    }

    /// <summary>用当前已解锁的 MK + 口令重写 main/recovery 设备绑定（不换 MK）。</summary>
    private void ResealMainSlotWithDevice(string password)
    {
        EnsureUnlocked();
        if (_manifest == null || !_manifest.IsV2 || _mk == null)
            return;

        var kdf = RequireKdf();
        var vaultId = _manifest.VaultId;
        var kDev = _deviceKeys.GetOrCreate(vaultId);
        var recoveryKey = VaultCrypto.GenerateKey(VaultCrypto.RecoveryKeySize);
        var recoveryKeyId = Guid.NewGuid().ToString("N");
        try
        {
            WriteV2KeyMaterial(Root, vaultId, password, kdf, _mk, kDev, recoveryKey);
            _manifest.RecoveryKeyId = recoveryKeyId;
            _manifest.DeviceBinding = true;
            PersistManifest();
            LastRecoveryMaterial = new VaultRecoveryMaterial
            {
                FormattedKey = VaultCrypto.FormatRecoveryKey(recoveryKey),
                RecoveryKeyId = recoveryKeyId,
                IsMigration = false
            };
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kDev);
            CryptographicOperations.ZeroMemory(recoveryKey);
        }
    }

    private bool TryUnlockLegacySlot(string password)
    {
        var legacyPath = Path.Combine(Root, KeyWrapV1Name);
        if (!File.Exists(legacyPath)) return false;
        var saltB64 = _manifest!.ResolveSaltBase64();
        if (string.IsNullOrEmpty(saltB64) && !string.IsNullOrEmpty(_manifest.SaltBase64))
            saltB64 = _manifest.SaltBase64;
        // V2 manifest 的 salt 是 Argon2 salt；legacy 仍用原 PBKDF2 salt（保存在迁移前写入的 v1 文件旁）
        // 迁移时我们把原 salt 留在 legacy 不可用——实际上迁移后 V1 salt 已进 kdf 对象。
        // legacy slot 仅在「仍可用旧 PBKDF2 + 旧 salt」时有意义；若 salt 已是 Argon2，legacy 用同一 salt+PBKDF2 无意义。
        // 按计划：legacy 是迁移后保留的 keywrap.v1.bin，须用**迁移前**的 PBKDF2 参数。
        // 我们在迁移时把旧 iterations/salt 写入 slot 旁的 sidecar？更简单：legacy unwrap 用 manifest 迁移前写入的
        // pbkdf2Iterations + 若 Kdf 存在则不行。
        // 实现：迁移时在 manifest 保留 pbkdf2Iterations + 额外字段 legacySaltBase64。
        var legacySalt = _manifest.SaltBase64;
        var iters = _manifest.Pbkdf2Iterations;
        if (string.IsNullOrEmpty(legacySalt) || iters < 100_000)
            return false;

        var salt = Convert.FromBase64String(legacySalt);
        var kek = VaultCrypto.DeriveKek(password, salt, iters);
        try
        {
            var wrap = File.ReadAllBytes(legacyPath);
            var mk = VaultCrypto.UnwrapKey(kek, wrap);
            SetMasterKey(mk);
            LoadIndexUnlocked();
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    private VaultRecoveryMaterial MigrateToV2InPlace(string password)
    {
        if (_manifest == null || string.IsNullOrEmpty(Root) || _mk == null)
            throw new InvalidOperationException("无法迁移");

        var vaultId = string.IsNullOrEmpty(_manifest.VaultId)
            ? Guid.NewGuid().ToString("N")
            : _manifest.VaultId;
        _manifest.VaultId = vaultId;

        var legacySalt = _manifest.SaltBase64 ?? "";
        var legacyIters = _manifest.Pbkdf2Iterations > 0
            ? _manifest.Pbkdf2Iterations
            : VaultCrypto.DefaultPbkdf2Iterations;

        var v2Path = Path.Combine(Root, KeyWrapV2Name);
        var recPath = Path.Combine(Root, KeyWrapRecoveryName);
        var wroteDevice = false;

        try
        {
            var (memKiB, iters, lanes) = VaultCrypto.CalibrateArgon2();
            var salt = VaultCrypto.GenerateKey(VaultCrypto.SaltSize);
            var kdf = new VaultKdfDto
            {
                Id = "argon2id",
                MemoryKiB = memKiB,
                Iterations = iters,
                Parallelism = lanes,
                SaltBase64 = Convert.ToBase64String(salt),
                AadVersion = 2
            };

            var kDev = _deviceKeys.GetOrCreate(vaultId);
            wroteDevice = true;
            var recoveryKey = VaultCrypto.GenerateKey(VaultCrypto.RecoveryKeySize);
            var recoveryKeyId = Guid.NewGuid().ToString("N");

            WriteV2KeyMaterial(Root, vaultId, password, kdf, _mk, kDev, recoveryKey);

            // 校验反向解包
            var kPwd = VaultCrypto.DeriveKekV2(password, salt, memKiB, iters, lanes);
            var kek = VaultCrypto.CombineKek(kPwd, kDev, salt, vaultId);
            var aad = VaultCrypto.BuildKeyWrapAad(vaultId, ToKdfParams(kdf));
            var check = VaultCrypto.UnwrapKey(kek, File.ReadAllBytes(v2Path), aad);
            if (!CryptographicOperations.FixedTimeEquals(check, _mk))
                throw new CryptographicException("迁移校验失败");
            CryptographicOperations.ZeroMemory(check);
            CryptographicOperations.ZeroMemory(kPwd);
            CryptographicOperations.ZeroMemory(kek);
            CryptographicOperations.ZeroMemory(kDev);

            // 重 wrap 所有 DEK：旧 MK → 新 k_dekwrap
            var oldMk = _mk.ToArray();
            SetMasterKey(_mk); // 重建 k_index / k_dekwrap
            foreach (var entry in _index.Entries.Where(e => !e.IsDir && !string.IsNullOrEmpty(e.DekWrappedBase64)))
            {
                var dek = VaultCrypto.UnwrapKey(oldMk, Convert.FromBase64String(entry.DekWrappedBase64!));
                try
                {
                    entry.DekWrappedBase64 = Convert.ToBase64String(WrapDek(dek));
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(dek);
                }
            }
            CryptographicOperations.ZeroMemory(oldMk);

            // 原子写 index
            PersistIndexUnlocked();

            // 重命名 v1 keywrap
            var oldWrap = Path.Combine(Root, KeyWrapName);
            var v1Dest = Path.Combine(Root, KeyWrapV1Name);
            if (File.Exists(oldWrap) && !File.Exists(v1Dest))
                File.Move(oldWrap, v1Dest);

            _manifest.SchemaVersion = 2;
            _manifest.Kdf = kdf;
            _manifest.DeviceBinding = true;
            _manifest.RecoveryKeyId = recoveryKeyId;
            // 保留 legacy PBKDF2 参数以便 legacy slot
            _manifest.SaltBase64 = legacySalt;
            _manifest.Pbkdf2Iterations = legacyIters;
            _manifest.Slots =
            [
                new VaultKeySlotDto { Id = "main", File = KeyWrapV2Name, Type = "pwd+device" },
                new VaultKeySlotDto { Id = "recovery", File = KeyWrapRecoveryName, Type = "recovery-key" },
                new VaultKeySlotDto { Id = "legacy", File = KeyWrapV1Name, Type = "pbkdf2-v1" }
            ];
            PersistManifest();

            var material = new VaultRecoveryMaterial
            {
                FormattedKey = VaultCrypto.FormatRecoveryKey(recoveryKey),
                RecoveryKeyId = recoveryKeyId,
                IsMigration = true
            };
            CryptographicOperations.ZeroMemory(recoveryKey);
            return material;
        }
        catch
        {
            try { if (File.Exists(v2Path)) File.Delete(v2Path); } catch { /* ignore */ }
            try { if (File.Exists(recPath)) File.Delete(recPath); } catch { /* ignore */ }
            if (wroteDevice) _deviceKeys.Delete(vaultId);
            throw;
        }
    }

    private void WriteV2KeyMaterial(
        string root,
        string vaultId,
        string password,
        VaultKdfDto kdf,
        byte[] mk,
        byte[] kDev,
        byte[] recoveryKey)
    {
        var salt = Convert.FromBase64String(kdf.SaltBase64);
        var aad = VaultCrypto.BuildKeyWrapAad(vaultId, ToKdfParams(kdf));

        var kPwd = VaultCrypto.DeriveKekV2(password, salt, kdf.MemoryKiB, kdf.Iterations, kdf.Parallelism);
        byte[]? kek = null;
        byte[]? recWrapKey = null;
        try
        {
            kek = VaultCrypto.CombineKek(kPwd, kDev, salt, vaultId);
            var mainWrap = VaultCrypto.WrapKey(kek, mk, aad);
            File.WriteAllBytes(Path.Combine(root, KeyWrapV2Name), mainWrap);

            recWrapKey = VaultCrypto.DeriveRecoveryWrappingKey(recoveryKey, salt, vaultId);
            var recWrap = VaultCrypto.WrapKey(recWrapKey, mk, aad);
            File.WriteAllBytes(Path.Combine(root, KeyWrapRecoveryName), recWrap);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kPwd);
            if (kek != null) CryptographicOperations.ZeroMemory(kek);
            if (recWrapKey != null) CryptographicOperations.ZeroMemory(recWrapKey);
        }
    }

    private void SetMasterKey(byte[] mk)
    {
        ZeroKey(ref _mk);
        ZeroKey(ref _kIndex);
        ZeroKey(ref _kDekWrap);
        _mk = mk;
        if (_manifest?.IsV2 == true)
        {
            _kIndex = VaultCrypto.DeriveSubkey(mk, VaultCrypto.InfoIndexV2);
            _kDekWrap = VaultCrypto.DeriveSubkey(mk, VaultCrypto.InfoDekV2);
        }
        else
        {
            _kIndex = mk.ToArray();
            _kDekWrap = mk.ToArray();
        }
    }

    private byte[] WrapDek(byte[] dek)
    {
        EnsureUnlocked();
        return VaultCrypto.WrapKey(_kDekWrap!, dek);
    }

    private byte[] UnwrapDek(VaultEntryDto entry)
    {
        EnsureUnlocked();
        var package = Convert.FromBase64String(entry.DekWrappedBase64!);
        try
        {
            return VaultCrypto.UnwrapKey(_kDekWrap!, package);
        }
        catch (CryptographicException) when (_manifest?.IsV2 == true && _mk != null)
        {
            // 迁移前残留：可能仍是裸 MK wrap
            return VaultCrypto.UnwrapKey(_mk, package);
        }
    }

    private void LoadIndexUnlocked()
    {
        EnsureUnlocked();
        var path = Path.Combine(Root, IndexName);
        if (!File.Exists(path))
        {
            _index = new VaultIndexDto();
            RebuildMap();
            return;
        }

        var enc = File.ReadAllBytes(path);
        byte[] plain;
        try
        {
            plain = VaultCrypto.AesGcmDecrypt(_kIndex!, enc);
        }
        catch (CryptographicException) when (_manifest?.IsV2 == true && _mk != null)
        {
            // 刚迁完前的 V1 index（用 MK）
            plain = VaultCrypto.AesGcmDecrypt(_mk, enc);
        }

        _index = JsonSerializer.Deserialize<VaultIndexDto>(plain, JsonOptions) ?? new VaultIndexDto();
        CryptographicOperations.ZeroMemory(plain);
        RebuildMap();
    }

    private void PersistIndexUnlocked()
    {
        EnsureUnlocked();
        var plain = JsonSerializer.SerializeToUtf8Bytes(_index, JsonOptions);
        var enc = VaultCrypto.AesGcmEncrypt(_kIndex!, plain);
        CryptographicOperations.ZeroMemory(plain);
        var path = Path.Combine(Root, IndexName);
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, enc);
        File.Move(tmp, path, overwrite: true);
        PersistManifest();
    }

    private void PersistManifest()
    {
        if (_manifest == null || string.IsNullOrEmpty(Root)) return;
        File.WriteAllText(
            Path.Combine(Root, ManifestName),
            JsonSerializer.Serialize(_manifest, JsonOptions));
    }

    private void UpdateManifestStats()
    {
        if (_manifest == null) return;
        _manifest.EntryCount = _index.Entries.Count;
        _manifest.TotalBytes = _index.Entries.Where(e => !e.IsDir).Sum(e => e.Size);
    }

    private void RebuildMap()
    {
        _byId = _index.Entries.ToDictionary(e => e.Id, StringComparer.Ordinal);
    }

    private void EnsureUnlocked()
    {
        if (_mk == null || _manifest == null)
            throw new InvalidOperationException("保险箱未解锁");
    }

    private VaultKdfDto RequireKdf()
        => _manifest?.Kdf ?? throw new InvalidDataException("manifest 缺少 KDF 参数");

    private string? ResolveSlotFile(string slotId)
    {
        var slot = _manifest?.Slots?.FirstOrDefault(s =>
            string.Equals(s.Id, slotId, StringComparison.OrdinalIgnoreCase));
        if (slot == null || string.IsNullOrEmpty(slot.File)) return null;
        return Path.Combine(Root, slot.File);
    }

    private static VaultKdfParams ToKdfParams(VaultKdfDto dto) => new()
    {
        Id = dto.Id,
        MemoryKiB = dto.MemoryKiB,
        Iterations = dto.Iterations,
        Parallelism = dto.Parallelism,
        SaltBase64 = dto.SaltBase64,
        AadVersion = dto.AadVersion
    };

    private void CopyEntryCore(VaultEntryDto src, string? parentId)
    {
        var id = Guid.NewGuid().ToString("N");
        string? dekWrapped = null;
        var chunkCount = 0;
        long size = src.Size;
        string? contentHash = src.ContentHash;

        if (!src.IsDir)
        {
            // 生成新 DEK，读明文再加密 — 禁止复用 DEK/nonce
            var newDek = VaultCrypto.GenerateKey();
            var srcBlob = Path.Combine(Root, ObjectsDir, src.Id + ".blob");
            var dstBlob = Path.Combine(Root, ObjectsDir, id + ".blob");
            if (!File.Exists(srcBlob))
                throw new FileNotFoundException(srcBlob);

            var oldDek = UnwrapDek(src);
            try
            {
                using var input = File.OpenRead(srcBlob);
                using var output = File.Create(dstBlob);
                for (var i = 0; i < src.ChunkCount; i++)
                {
                    var lenBuf = new byte[4];
                    if (input.Read(lenBuf, 0, 4) != 4)
                        throw new InvalidDataException("blob 损坏");
                    var len = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(lenBuf);
                    var enc = new byte[len];
                    if (input.Read(enc, 0, len) != len)
                        throw new InvalidDataException("blob 损坏");
                    var plain = VaultCrypto.DecryptChunk(oldDek, i, enc);
                    try
                    {
                        var reenc = VaultCrypto.EncryptChunk(newDek, i, plain);
                        var prefix = new byte[4];
                        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(prefix, reenc.Length);
                        output.Write(prefix);
                        output.Write(reenc);
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(plain);
                    }
                }
                chunkCount = src.ChunkCount;
                dekWrapped = Convert.ToBase64String(WrapDek(newDek));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(oldDek);
                CryptographicOperations.ZeroMemory(newDek);
            }
        }

        var copy = new VaultEntryDto
        {
            Id = id,
            ParentId = parentId,
            Name = ResolveUniqueName(parentId, src.Name, src.IsDir),
            IsDir = src.IsDir,
            Size = size,
            ModifiedUtc = DateTimeOffset.UtcNow.ToString("O"),
            ContentHash = contentHash,
            DekWrappedBase64 = dekWrapped,
            ChunkCount = chunkCount
        };
        _index.Entries.Add(copy);
        _byId[copy.Id] = copy;
        if (!src.IsDir)
            return;
        foreach (var child in _index.Entries.Where(e => string.Equals(e.ParentId, src.Id, StringComparison.Ordinal)).ToList())
            CopyEntryCore(child, id);
    }

    private bool NameTaken(string? parentId, string name, string exceptId) =>
        _index.Entries.Any(e =>
            !string.Equals(e.Id, exceptId, StringComparison.Ordinal)
            && string.Equals(e.ParentId, parentId, StringComparison.Ordinal)
            && string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));

    private bool IsUnder(string? nodeId, string ancestorId)
    {
        var cur = nodeId;
        while (!string.IsNullOrEmpty(cur))
        {
            if (string.Equals(cur, ancestorId, StringComparison.Ordinal))
                return true;
            cur = _byId.TryGetValue(cur, out var e) ? e.ParentId : null;
        }
        return false;
    }

    private string ResolveUniqueName(string? parentId, string name, bool isDir)
    {
        var ext = isDir ? "" : Path.GetExtension(name);
        var stem = isDir ? name : Path.GetFileNameWithoutExtension(name);
        var i = 1;
        while (_index.Entries.Any(e =>
                   string.Equals(e.ParentId, parentId, StringComparison.Ordinal)
                   && string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            name = isDir ? $"{stem} ({i})" : $"{stem} ({i}){ext}";
            i++;
            if (i > 10_000) throw new InvalidOperationException("无法生成唯一文件名");
        }
        return name;
    }

    private static string SanitizeName(string name)
    {
        name = Path.GetFileName(name.Trim());
        if (string.IsNullOrWhiteSpace(name) || name is "." or "..")
            throw new ArgumentException("非法名称");
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name;
    }

    private static VaultEntryView ToView(VaultEntryDto e) => new()
    {
        Id = e.Id,
        ParentId = e.ParentId,
        Name = e.Name,
        IsDir = e.IsDir,
        Size = e.Size,
        ModifiedUtc = DateTimeOffset.TryParse(e.ModifiedUtc, out var dt) ? dt : DateTimeOffset.UnixEpoch
    };

    private static void ZeroKey(ref byte[]? key)
    {
        if (key == null) return;
        CryptographicOperations.ZeroMemory(key);
        key = null;
    }
}
