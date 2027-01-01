using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using FlyScreen.Helpers;
using FlyScreen.Helpers.Localization;
using FlyScreen.Models;
using FlyScreen.Services.Network;

namespace FlyScreen.Services.Clipboard;

/// <summary>
/// 剪贴板与文件传输：
/// 文件 / 内联内容（文本·HTML·RTF·CSV·图片）均为「复制仅宣告，进入粘贴机再拉取」；
/// 文件粘贴时分块流式、无大小限制；收件箱 guid 缓存，粘贴用原名暂存。
/// </summary>
public sealed class FileTransferService
{
    public const int ChunkSize = 512 * 1024;
    private static readonly Regex InboxNameRegex = new(
        @"^(?<id>[0-9a-fA-F]{32})_(?<name>.+)$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions HistoryJson = new() { WriteIndented = true };

    private readonly AppSettings _settings;
    private readonly ConnectionManager _connections;
    private IClipboardApplySink _clipboard;
    private readonly object _gate = new();
    private long _clipboardSequence;
    private long _lastAppliedRemoteSequence;
    private readonly Dictionary<Guid, ReceiveState> _receiving = new();
    private readonly Dictionary<long, BatchReceive> _batches = new();
    /// <summary>文件夹批量在列表中的合并行：(sequence, groupKey) → UI 项。</summary>
    private readonly Dictionary<(long Seq, string Key), TransferItem> _folderUiItems = new();
    private readonly Dictionary<(long Seq, string Key), int> _folderUiCompleted = new();
    /// <summary>按列表项中止发送：TransferItem.Id → CTS。</summary>
    private readonly Dictionary<Guid, CancellationTokenSource> _itemAbort = new();
    /// <summary>当前正在发送的块：TransferItem.Id → (peer, transferId)。</summary>
    private readonly Dictionary<Guid, (string Peer, Guid TransferId)> _activeSends = new();
    /// <summary>发送端等待对端 FileAccept / FileAbort。</summary>
    private readonly Dictionary<Guid, TaskCompletionSource<(string? Abort, long ResumeOffset)>> _acceptWaiters = new();
    private readonly Dictionary<Guid, TaskCompletionSource<string?>> _completeAckWaiters = new();
    private readonly Dictionary<Guid, SendPlan> _sendPlans = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _largeSendGates = new(StringComparer.OrdinalIgnoreCase);
    private int _interactiveSends;
    private int _largeSends;
    private readonly string _inboxDir;
    private readonly string _pasteDir;
    private readonly string _historyPath;
    private LocalPendingOffer? _localPending;
    private RemotePendingOffer? _remotePending;
    private TaskCompletionSource<IReadOnlyList<string>?>? _pullCompleteTcs;
    private int _pullInProgress;
    private int _ownsDelayedClipboard;
    private int _historySaveQueued;

    // 内联剪贴板（文本/HTML/RTF/CSV/图片）：宣告 + 进入本机再拉取
    private byte[]? _localPendingInlineBlob;
    private long _localPendingInlineSeq;
    private string _localPendingInlineSummary = "";
    private RemoteInlinePending? _remoteInlinePending;
    private TaskCompletionSource<byte[]?>? _inlinePullTcs;
    private int _inlinePullInProgress;
    private readonly Dictionary<long, InlineReceiveBuffer> _inlineReceiving = new();
    private TaskCompletionSource<RemoteFoldersPayload?>? _foldersQueryTcs;
    private string? _foldersQueryPeer;
    /// <summary>粘贴占位顶层路径；拉取落盘时直接写入这些路径（含文件夹内容）。</summary>
    private string[]? _pasteMergeRoots;
    /// <summary>最近一次拉取并准备好的粘贴路径（供剪贴板挂载失败时重试）。</summary>
    private string[]? _lastPasteReadyPaths;
    /// <summary>最近一次粘贴批次的全部文件/目录（虚拟剪贴板 FileContents）。</summary>
    private ClipboardPasteEntry[]? _lastPasteEntries;

    /// <summary>文件块写盘队列：有上限，满了就放慢收文件，避免堆进内存。</summary>
    private readonly Channel<ChunkDiskJob> _chunkDiskChannel = Channel.CreateBounded<ChunkDiskJob>(
        new BoundedChannelOptions(FileTransferLimits.DiskQueueJobs)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait
        });

    public ObservableCollection<TransferItem> Items { get; } = [];
    public event Action<string>? StatusMessage;
    /// <summary>收到对端文件宣告，需登记延迟剪贴板。</summary>
    public event Action? RemoteFilesAnnounced;
    /// <summary>收到对端内联剪贴板宣告（文本/富文本/截图等）。</summary>
    public event Action? RemoteInlineAnnounced;
    /// <summary>接收落盘并改成最终路径之后（含同尺寸已存在而跳过）。参数为最终绝对路径。</summary>
    public event Action<string>? FileReceiveFinalized;
    public string InboxDirectory => _inboxDir;

    public bool HasRemotePendingFiles
    {
        get { lock (_gate) return _remotePending != null; }
    }

    public bool HasRemotePendingInline
    {
        get { lock (_gate) return _remoteInlinePending != null; }
    }

    /// <summary>
    /// 对端宣告是否为「纯图片文件」（无文件夹）。此类应同时提供位图粘贴（对话框/文档）与路径粘贴（资源管理器）。
    /// </summary>
    public bool RemotePendingFilesAreImagesOnly
    {
        get
        {
            lock (_gate)
            {
                if (_remotePending == null) return false;
                return ClipboardImagePaths.AreAllImageFiles(
                    _remotePending.Files.Select(f => (
                        string.IsNullOrWhiteSpace(f.FileName) ? "file.bin" : f.FileName,
                        f.IsDirectory)));
            }
        }
    }

    /// <summary>
    /// 穿边/预取时是否应优先挂「纯图片文件」而非内联。
    /// 仅当文件与内联属同一次复制（文件序号 +1 = 内联），或尚无更新内联时为 true；
    /// 避免旧图片文件宣告压住后续截图等独立位图内联。
    /// </summary>
    public bool ShouldArmRemoteImageFilesFirst()
    {
        lock (_gate)
        {
            if (_remotePending == null) return false;
            if (!ClipboardImagePaths.AreAllImageFiles(
                    _remotePending.Files.Select(f => (
                        string.IsNullOrWhiteSpace(f.FileName) ? "file.bin" : f.FileName,
                        f.IsDirectory))))
                return false;

            if (_remoteInlinePending == null) return true;

            // 同一次「复制图片」：先文件宣告 seq=N，再内联 seq=N+1
            if (_remoteInlinePending.Sequence == _remotePending.Sequence + 1)
                return true;

            // 内联更新（如新截图）序号更大且非伴随 → 走内联
            return _remoteInlinePending.Sequence <= _remotePending.Sequence;
        }
    }

    public bool OwnsDelayedClipboard => Volatile.Read(ref _ownsDelayedClipboard) != 0;

    /// <summary>对端宣告的文件名列表（用于剪贴板占位，启用“粘贴”菜单）。</summary>
    public IReadOnlyList<string> GetRemotePendingFileNames()
        => GetRemotePendingEntries().Select(e => e.Name).ToList();

    /// <summary>对端宣告项（含是否文件夹）。</summary>
    public IReadOnlyList<(string Name, bool IsDirectory)> GetRemotePendingEntries()
    {
        lock (_gate)
        {
            if (_remotePending == null) return [];
            return _remotePending.Files
                .Select(f => (
                    Sanitize(string.IsNullOrWhiteSpace(f.FileName) ? (f.IsDirectory ? "folder" : "file.bin") : f.FileName),
                    f.IsDirectory))
                .ToList();
        }
    }

    /// <summary>当前远程文件宣告序号；无 pending 时为 0。</summary>
    public long GetRemotePendingSequence()
    {
        lock (_gate) return _remotePending?.Sequence ?? 0;
    }

    /// <summary>最近一次已准备好的粘贴路径（内容已落盘，可挂 CF_HDROP）。</summary>
    public IReadOnlyList<string>? GetLastPasteReadyPaths()
    {
        lock (_gate) return _lastPasteReadyPaths;
    }

    /// <summary>最近一次粘贴批次明细（虚拟文件剪贴板）。</summary>
    public IReadOnlyList<ClipboardPasteEntry>? GetLastPasteEntries()
    {
        lock (_gate) return _lastPasteEntries;
    }

    /// <summary>按当前远程宣告创建文件/文件夹占位，供资源管理器启用粘贴。</summary>
    public IReadOnlyList<string> CreatePastePlaceholdersFromPending()
        => CreatePastePlaceholders(GetRemotePendingEntries());

    /// <summary>在粘贴目录创建原名空文件/空文件夹占位。</summary>
    public IReadOnlyList<string> CreatePastePlaceholders(IReadOnlyList<(string Name, bool IsDirectory)> entries)
    {
        try
        {
            Directory.CreateDirectory(_pasteDir);

            var batchDir = Path.Combine(_pasteDir, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(batchDir);

            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var paths = new List<string>();
            foreach (var (raw, isDir) in entries)
            {
                var name = MakeUniqueFileName(Sanitize(raw), used);
                var path = Path.Combine(batchDir, name);
                if (isDir)
                    Directory.CreateDirectory(path);
                else
                    using (File.Create(path)) { /* 0 字节占位 */ }
                paths.Add(path);
            }

            return paths;
        }
        catch
        {
            return [];
        }
    }

    /// <summary>兼容旧调用：全部按文件占位。</summary>
    public IReadOnlyList<string> CreatePastePlaceholders(IReadOnlyList<string> fileNames)
        => CreatePastePlaceholders(fileNames.Select(n => (n, false)).ToList());

    public bool IsInboxPath(string path) => IsUnderDirectory(path, _inboxDir) || IsUnderDirectory(path, _pasteDir);

    private static bool IsUnderDirectory(string path, string directory)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetFullPath(directory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public FileTransferService(
        AppSettings settings,
        ConnectionManager connections,
        IClipboardApplySink? clipboard = null)
    {
        _settings = settings;
        _connections = connections;
        _clipboard = clipboard ?? NullClipboardApplySink.Instance;
        // 路径跟 FlyScreenDataPaths（Android 可为公共 com.xuanniao.flyscreen）
        _inboxDir = global::FlyScreen.Services.FlyScreenDataPaths.InboxDirectory;
        // 粘贴暂存与收件箱分开，避免未粘贴时收件箱里出现占位/缓存
        _pasteDir = global::FlyScreen.Services.FlyScreenDataPaths.PasteStagingDirectory;
        _historyPath = global::FlyScreen.Services.FlyScreenDataPaths.TransferHistoryFile;
        Directory.CreateDirectory(_inboxDir);
        Directory.CreateDirectory(_pasteDir);
        _connections.MessageReceived += OnMessage;
        _connections.PeerLinkChanged += OnPeerLinkChanged;
        LoadHistory();
        _ = Task.Run(ChunkDiskLoopAsync);
        _ = Task.Run(ReceiveWatchdogAsync);
    }

    /// <summary>宿主可在 UI 就绪后注入平台剪贴板实现。</summary>
    public void SetClipboardSink(IClipboardApplySink sink)
        => _clipboard = sink ?? NullClipboardApplySink.Instance;

    public long NextSequence() => Interlocked.Increment(ref _clipboardSequence);

    /// <summary>
    /// 本机复制文件：仅向已连接对端宣告元数据，不立即传文件内容。
    /// 返回 true 表示已接受并尝试宣告（调用方据此更新去重 key）。
    /// </summary>
    public async Task<bool> AnnounceLocalFilesAsync(IReadOnlyList<string> paths)
    {
        if (!_settings.TransferFile || !_settings.ShareClipboard)
        {
            NotifyStatus("未启用共享剪贴板或文件传输，无法宣告");
            return false;
        }

        if (paths.Count == 0) return false;

        var items = new List<LocalPendingFile>();
        foreach (var raw in paths)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var path = raw.Trim();
            if (IsInboxPath(path)) continue;

            try
            {
                if (File.Exists(path))
                {
                    var fi = new FileInfo(path);
                    items.Add(new LocalPendingFile(fi.FullName, fi.Name, fi.Length, isDirectory: false));
                }
                else if (Directory.Exists(path))
                {
                    var di = new DirectoryInfo(path);
                    long bytes = 0;
                    try
                    {
                        foreach (var f in di.EnumerateFiles("*", SearchOption.AllDirectories))
                            bytes += f.Length;
                    }
                    catch { /* 部分子项不可读仍宣告文件夹 */ }

                    items.Add(new LocalPendingFile(di.FullName, di.Name, bytes, isDirectory: true));
                }
            }
            catch
            {
                // skip
            }
        }

        if (items.Count == 0)
        {
            NotifyStatus($"剪贴板有 {paths.Count} 个路径但无法读取（可能已移动或无权访问）");
            return false;
        }

        var seq = NextSequence();
        lock (_gate)
        {
            _localPending = new LocalPendingOffer(seq, items);
            _localPendingInlineBlob = null;
            _localPendingInlineSeq = 0;
            _localPendingInlineSummary = "";
        }

        var peers = _connections.ConfiguredPeers().ToList();
        var announce = MessageCodec.JsonBytes(new ClipboardFilesAnnouncePayload
        {
            Sequence = seq,
            SourceMachine = LocalPeerIdentity.MachineName,
            Files = items.Select(f => new ClipboardFileAnnounceItem
            {
                FileName = f.FileName,
                TotalBytes = f.TotalBytes,
                IsDirectory = f.IsDirectory
            }).ToList()
        });

        var sent = 0;
        foreach (var peer in peers)
        {
            if (await _connections.SendToAsync(peer, MessageType.ClipboardFilesAnnounce, announce)
                    .ConfigureAwait(false))
                sent++;
        }

        var fileCount = items.Count(i => !i.IsDirectory);
        var dirCount = items.Count(i => i.IsDirectory);
        var summary = FormatClipboardItemSummary(fileCount, dirCount);

        if (peers.Count == 0)
        {
            NotifyStatus(Loc.T("Status.ClipCopiedNoPeer", summary));
            RecordUnsent("", items.Select(i => i.FullPath).ToList(), Loc.T("Status.ClipCopiedNoPeer", summary));
        }
        else if (sent == 0)
        {
            NotifyStatus(Loc.T("Status.ClipCopiedPeerOffline", summary));
            RecordUnsent("", items.Select(i => i.FullPath).ToList(), Loc.T("Status.ClipCopiedPeerOffline", summary));
        }
        else
            NotifyStatus(Loc.T("Status.ClipCopiedSent", summary, sent));

        return true;
    }

    /// <summary>
    /// 粘贴触发：向源端拉取文件，返回「原文件名」暂存路径供剪贴板粘贴。
    /// </summary>
    public async Task<IReadOnlyList<string>?> PullRemoteFilesForPasteAsync(CancellationToken ct = default)
    {
        if (!_settings.TransferFile || !_settings.ShareClipboard)
            return null;

        RemotePendingOffer? remote;
        lock (_gate) remote = _remotePending;
        if (remote == null)
        {
            // 已拉完但剪贴板尚未挂上：返回上次准备好的路径
            lock (_gate)
            {
                if (_lastPasteReadyPaths is { Length: > 0 })
                    return _lastPasteReadyPaths;
            }

            return null;
        }

        if (!_connections.IsPeerReachable(remote.SourceMachine))
        {
            NotifyStatus($"无法拉取文件：{remote.SourceMachine} 未连接");
            return null;
        }

        if (Interlocked.CompareExchange(ref _pullInProgress, 1, 0) != 0)
        {
            TaskCompletionSource<IReadOnlyList<string>?>? existing;
            lock (_gate) existing = _pullCompleteTcs;
            if (existing != null)
                return await existing.Task.ConfigureAwait(false);
        }

        var tcs = new TaskCompletionSource<IReadOnlyList<string>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate) _pullCompleteTcs = tcs;

        var payload = MessageCodec.JsonBytes(new ClipboardFilesPullPayload
        {
            Sequence = remote.Sequence,
            RequesterMachine = LocalPeerIdentity.MachineName
        });

        NotifyStatus($"正在从 {remote.SourceMachine} 接收 {remote.Files.Count} 个文件…");
        try
        {
            if (!await _connections.SendToAsync(remote.SourceMachine, MessageType.ClipboardFilesPull, payload)
                    .ConfigureAwait(false))
            {
                CompletePullWaiter(null);
                NotifyStatus("拉取请求发送失败");
                return null;
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromMinutes(30));
            using (timeoutCts.Token.Register(() => tcs.TrySetResult(null)))
            {
                var files = await tcs.Task.ConfigureAwait(false);
                if (files == null || files.Count == 0)
                    NotifyStatus("文件拉取超时或失败");
                return files;
            }
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_pullCompleteTcs, tcs))
                    _pullCompleteTcs = null;
            }
            Interlocked.Exchange(ref _pullInProgress, 0);
        }
    }

    public void MarkDelayedClipboardOwned(bool owned)
        => Volatile.Write(ref _ownsDelayedClipboard, owned ? 1 : 0);

    /// <summary>
    /// 登记粘贴占位根路径。随后 <see cref="PullRemoteFilesForPasteAsync"/> 会把文件/文件夹内容
    /// 直接写入这些路径（避免先出空文件夹再合并失败）。
    /// </summary>
    public void SetPasteMergeRoots(IReadOnlyList<string>? roots)
    {
        lock (_gate)
            _pasteMergeRoots = roots is { Count: > 0 } ? roots.ToArray() : null;
    }

    public void NotifyLocalClipboardOverride()
    {
        if (Volatile.Read(ref _pullInProgress) != 0) return;
        if (Volatile.Read(ref _inlinePullInProgress) != 0) return;
        lock (_gate)
        {
            _remotePending = null;
            _remoteInlinePending = null;
            _lastPasteReadyPaths = null;
            _lastPasteEntries = null;
        }
        MarkDelayedClipboardOwned(false);
    }

    /// <summary>本机复制了文本/富文本/截图等：缓存打包数据并仅宣告元数据。</summary>
    public async Task AnnounceLocalInlineAsync(ClipboardInlineData data)
    {
        if (!_settings.ShareClipboard || data.IsEmpty) return;

        byte[] blob;
        try { blob = data.Pack(); }
        catch (Exception ex)
        {
            NotifyStatus("剪贴板打包失败: " + ex.Message);
            return;
        }

        if (blob.Length == 0) return;

        var summary = data.BuildSummary();
        var seq = NextSequence();
        lock (_gate)
        {
            _localPendingInlineBlob = blob;
            _localPendingInlineSeq = seq;
            _localPendingInlineSummary = summary;
            // 仅保留「同一次复制」的文件宣告（先 AnnounceLocalFiles 再本方法，序号紧邻）。
            // 纯截图/位图也带 Png，若按 HasImage 一律保留会把上次图片文件宣告残留给对端。
            var keepFiles = data.Png is { Length: > 0 }
                && _localPending != null
                && _localPending.Sequence == seq - 1;
            if (!keepFiles)
                _localPending = null;
        }

        var peers = _connections.ConfiguredPeers().Where(_connections.IsPeerReachable).ToList();
        if (peers.Count == 0)
        {
            NotifyStatus(Loc.T("Status.ClipCopiedWaitPaste", summary));
            return;
        }

        var announce = MessageCodec.JsonBytes(new ClipboardInlineAnnouncePayload
        {
            Sequence = seq,
            // 必须与握手机名一致，否则对端 Pull 时 IsPeerReachable 失败
            SourceMachine = LocalPeerIdentity.MachineName,
            TotalBytes = blob.Length,
            HasText = !string.IsNullOrEmpty(data.Text),
            HasHtml = !string.IsNullOrEmpty(data.Html),
            HasRtf = !string.IsNullOrEmpty(data.Rtf),
            HasCsv = !string.IsNullOrEmpty(data.Csv),
            HasImage = data.Png is { Length: > 0 },
            Summary = summary
        });

        foreach (var peer in peers)
            await _connections.SendToAsync(peer, MessageType.ClipboardInlineAnnounce, announce).ConfigureAwait(false);

        NotifyStatus(Loc.T("Status.ClipAnnouncedKb", summary, blob.Length / 1024.0));
    }

    /// <summary>粘贴目标机：向源端拉取内联剪贴板并解包。</summary>
    public async Task<ClipboardInlineData?> PullRemoteInlineForPasteAsync(CancellationToken ct = default)
    {
        if (!_settings.ShareClipboard) return null;

        RemoteInlinePending? remote;
        lock (_gate) remote = _remoteInlinePending;
        if (remote == null) return null;

        if (!_connections.IsPeerReachable(remote.SourceMachine))
        {
            NotifyStatus($"无法拉取剪贴板：{remote.SourceMachine} 未连接");
            return null;
        }

        if (Interlocked.CompareExchange(ref _inlinePullInProgress, 1, 0) != 0)
        {
            TaskCompletionSource<byte[]?>? existing;
            lock (_gate) existing = _inlinePullTcs;
            if (existing != null)
            {
                var existingBlob = await existing.Task.ConfigureAwait(false);
                return existingBlob is { Length: > 0 } ? SafeUnpackInline(existingBlob, remote.LegacyPngOnly) : null;
            }

            // 已有拉取但无 waiter：避免并发二次拉取把 TCS 冲掉
            return null;
        }

        var tcs = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            _inlinePullTcs = tcs;
            _inlineReceiving[remote.Sequence] = new InlineReceiveBuffer(remote.TotalBytes);
        }

        var pullType = remote.LegacyPngOnly
            ? MessageType.ClipboardImagePull
            : MessageType.ClipboardInlinePull;
        var payload = remote.LegacyPngOnly
            ? MessageCodec.JsonBytes(new ClipboardImagePullPayload
            {
                Sequence = remote.Sequence,
                RequesterMachine = LocalPeerIdentity.MachineName
            })
            : MessageCodec.JsonBytes(new ClipboardInlinePullPayload
            {
                Sequence = remote.Sequence,
                RequesterMachine = LocalPeerIdentity.MachineName
            });

        NotifyStatus($"正在从 {remote.SourceMachine} 拉取{remote.Summary}…");
        if (!await _connections.SendToAsync(remote.SourceMachine, pullType, payload).ConfigureAwait(false))
        {
            CompleteInlinePullWaiter(null);
            NotifyStatus("剪贴板拉取请求发送失败");
            return null;
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromMinutes(5));
            using (timeoutCts.Token.Register(() => tcs.TrySetResult(null)))
            {
                var blob = await tcs.Task.ConfigureAwait(false);
                if (blob == null || blob.Length == 0)
                {
                    NotifyStatus("剪贴板拉取超时或失败");
                    return null;
                }

                var data = SafeUnpackInline(blob, remote.LegacyPngOnly);
                if (data == null || data.IsEmpty)
                {
                    NotifyStatus("剪贴板数据解析失败");
                    return null;
                }

                NotifyStatus($"{data.BuildSummary()}已就绪 {blob.Length / 1024.0:0.#} KB，可粘贴");
                return data;
            }
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_inlinePullTcs, tcs))
                    _inlinePullTcs = null;
                _inlineReceiving.Remove(remote.Sequence);
            }
            Interlocked.Exchange(ref _inlinePullInProgress, 0);
        }
    }

    private static ClipboardInlineData? SafeUnpackInline(byte[] blob, bool legacyPngOnly)
    {
        try
        {
            return legacyPngOnly
                ? ClipboardInlineData.FromPngOnly(blob)
                : ClipboardInlineData.Unpack(blob);
        }
        catch
        {
            return null;
        }
    }

    private void CompleteInlinePullWaiter(byte[]? blob)
    {
        TaskCompletionSource<byte[]?>? waiter;
        lock (_gate)
        {
            waiter = _inlinePullTcs;
            _inlinePullTcs = null;
        }
        waiter?.TrySetResult(blob);
    }

    private void CompletePullWaiter(IReadOnlyList<string>? files)
    {
        TaskCompletionSource<IReadOnlyList<string>?>? waiter;
        lock (_gate)
        {
            waiter = _pullCompleteTcs;
            _pullCompleteTcs = null;
        }
        waiter?.TrySetResult(files);
    }

    private async Task SendPendingToPeerAsync(string peer, LocalPendingOffer pending)
    {
        var expanded = ExpandTransferEntries(pending.Files.Select(f => f.FullPath).ToList());
        if (expanded.Count == 0)
        {
            NotifyStatus($"向 {peer} 发送失败：没有可传的文件");
            return;
        }

        NotifyStatus($"向 {peer} 发送 {expanded.Count} 个文件（含文件夹展开）");
        await SendExpandedGroupsAsync(
            peer, pending.Sequence, expanded,
            targetDirectory: null, directToPath: false).ConfigureAwait(false);
    }

    /// <summary>按顶层文件/文件夹分组发送；文件夹在列表中只占一行。</summary>
    private async Task SendExpandedGroupsAsync(
        string peer,
        long seq,
        List<DirectEntry> expanded,
        string? targetDirectory,
        bool directToPath,
        CancellationToken ct = default)
    {
        var groups = GroupSendEntries(expanded);
        var globalIndex = 0;
        foreach (var g in groups)
        {
            ct.ThrowIfCancellationRequested();
            if (g.IsFolder)
            {
                var ui = new TransferItem
                {
                    Id = Guid.NewGuid(),
                    Direction = TransferDirection.Send,
                    FileName = g.Key,
                    FullPath = g.RootPath,
                    PeerName = peer,
                    Sequence = seq,
                    GroupKey = g.Key,
                    State = TransferState.Queued,
                    BatchCount = g.Files.Count,
                    BatchIndex = 0,
                    BatchTotalBytes = g.Files.Sum(f => f.TotalBytes),
                    TotalBytes = g.Files.Count > 0 ? g.Files[0].TotalBytes : 0
                };
                AddItem(ui);
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, GetItemAbortToken(ui));
                var itemCt = linked.Token;

                for (var i = 0; i < g.Files.Count; i++)
                {
                    itemCt.ThrowIfCancellationRequested();
                    var entry = g.Files[i];
                    if (!File.Exists(entry.FullPath)) continue;

                    ui.BatchIndex = i + 1;
                    ui.TotalBytes = entry.TotalBytes;
                    ui.BytesTransferred = 0;
                    ui.State = TransferState.Transferring;

                    var transferId = Guid.NewGuid();
                    RememberSendPlan(ui, peer, seq, targetDirectory, directToPath, g.Key, i, g.Files.Count, g.Files);
                    var ok = await SendFileWithRetryAsync(
                        ui, transferId, entry.FullPath, entry.TotalBytes,
                        peer, seq, globalIndex++, expanded.Count,
                        targetDirectory, entry.RelativePath, directToPath,
                        groupKey: g.Key, groupIndex: i, groupCount: g.Files.Count,
                        itemCt).ConfigureAwait(false);
                    if (!ok)
                    {
                        ClearItemAbort(ui.Id);
                        return;
                    }
                }

                if (itemCt.IsCancellationRequested)
                {
                    ClearItemAbort(ui.Id);
                    return;
                }

                ui.BytesTransferred = ui.TotalBytes = ui.BatchTotalBytes > 0 ? ui.BatchTotalBytes : ui.TotalBytes;
                ui.State = TransferState.Completed;
                ClearItemAbort(ui.Id);
                NotifyStatus($"已发送文件夹: {g.Key} → {peer}");
                QueueSaveHistory();
            }
            else
            {
                var entry = g.Files[0];
                if (!File.Exists(entry.FullPath)) continue;
                var item = new TransferItem
                {
                    Id = Guid.NewGuid(),
                    Direction = TransferDirection.Send,
                    FileName = entry.RelativePath.Replace('\\', '/'),
                    FullPath = entry.FullPath,
                    TotalBytes = entry.TotalBytes,
                    PeerName = peer,
                    Sequence = seq,
                    GroupKey = null,
                    State = TransferState.Queued
                };
                AddItem(item);
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, GetItemAbortToken(item));
                RememberSendPlan(item, peer, seq, targetDirectory, directToPath, null, 0, 1, g.Files);
                await SendFileWithRetryAsync(
                    item, item.Id, entry.FullPath, entry.TotalBytes,
                    peer, seq, globalIndex++, expanded.Count,
                    targetDirectory, entry.RelativePath, directToPath,
                    groupKey: null, groupIndex: 0, groupCount: 1,
                    linked.Token).ConfigureAwait(false);
                ClearItemAbort(item.Id);
            }
        }
    }

    private static List<SendGroup> GroupSendEntries(List<DirectEntry> expanded)
    {
        var result = new List<SendGroup>();
        var folderMap = new Dictionary<string, SendGroup>(StringComparer.OrdinalIgnoreCase);

        foreach (var e in expanded)
        {
            var rel = e.RelativePath.Replace('/', Path.DirectorySeparatorChar);
            var parts = rel.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                var key = parts[0];
                if (!folderMap.TryGetValue(key, out var g))
                {
                    var rootPath = e.FullPath;
                    try
                    {
                        // .../Folder/sub/file → Folder 目录
                        var idx = e.FullPath.LastIndexOf(Path.DirectorySeparatorChar + key + Path.DirectorySeparatorChar,
                            StringComparison.OrdinalIgnoreCase);
                        if (idx < 0)
                            idx = e.FullPath.LastIndexOf(Path.AltDirectorySeparatorChar + key + Path.AltDirectorySeparatorChar,
                                StringComparison.OrdinalIgnoreCase);
                        if (idx >= 0)
                            rootPath = e.FullPath[..(idx + 1 + key.Length)];
                        else
                            rootPath = Path.GetDirectoryName(e.FullPath) ?? e.FullPath;
                    }
                    catch { /* keep */ }

                    g = new SendGroup(key, isFolder: true, rootPath);
                    folderMap[key] = g;
                    result.Add(g);
                }

                g.Files.Add(e);
            }
            else
            {
                result.Add(new SendGroup(parts.Length > 0 ? parts[0] : e.RelativePath, isFolder: false, e.FullPath)
                {
                    Files = { e }
                });
            }
        }

        return result;
    }

    private async Task<bool> SendFileWithRetryAsync(
        TransferItem uiItem,
        Guid transferId,
        string fullPath,
        long totalBytes,
        string peer,
        long seq,
        int index,
        int count,
        string? targetDirectory,
        string? relativePath,
        bool directToPath,
        string? groupKey,
        int groupIndex,
        int groupCount,
        CancellationToken ct = default)
    {
        var delays = new[] { 1, 2, 4, 8, 30 };
        for (var attempt = 0; ; attempt++)
        {
            var ok = await SendFileCoreAsync(
                uiItem, transferId, fullPath, totalBytes, peer, seq, index, count,
                targetDirectory, relativePath, directToPath, groupKey, groupIndex, groupCount, ct)
                .ConfigureAwait(false);
            if (ok) return true;
            if (ct.IsCancellationRequested) return false;
            if (uiItem.State == TransferState.Cancelled) return false;
            if (!File.Exists(fullPath)) return false;
            if (attempt >= FileTransferLimits.AutoRetryLimit) return false;
            if (!_connections.IsFileChannelAlive(peer)
                && !await _connections.EnsurePeerReachableAsync(peer, 8000, ct).ConfigureAwait(false))
            {
                // 通道还没回来，仍按退避再试
            }

            uiItem.State = TransferState.Transferring;
            uiItem.Status = "等待重试";
            var wait = delays[Math.Min(attempt, delays.Length - 1)];
            try { await Task.Delay(TimeSpan.FromSeconds(wait), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return false; }
            transferId = Guid.NewGuid();
        }
    }

    /// <summary>用户点重试：沿用原任务，从对端已落盘位置继续。</summary>
    public async Task RetryTransferAsync(TransferItem item, CancellationToken ct = default)
    {
        if (item.Direction != TransferDirection.Send || item.State != TransferState.Failed)
            return;

        SendPlan? plan;
        lock (_gate) _sendPlans.TryGetValue(item.Id, out plan);
        if (plan == null
            && item.Direction == TransferDirection.Send
            && !item.IsFolderBatch
            && File.Exists(item.FullPath))
        {
            plan = new SendPlan(
                item.PeerName, item.Sequence, null, true, null, 0, 1,
                [new DirectEntry(item.FullPath, item.FileName, item.TotalBytes)]);
            lock (_gate) _sendPlans[item.Id] = plan;
        }

        if (plan == null)
        {
            NotifyStatus("没有可重试的发送任务");
            return;
        }

        item.State = TransferState.Transferring;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, GetItemAbortToken(item));
        var start = Math.Clamp(item.BatchIndex > 0 ? item.BatchIndex - 1 : 0, 0, Math.Max(0, plan.Files.Count - 1));
        for (var i = start; i < plan.Files.Count; i++)
        {
            linked.Token.ThrowIfCancellationRequested();
            var entry = plan.Files[i];
            if (!File.Exists(entry.FullPath))
            {
                item.State = TransferState.Failed;
                item.Status = "源文件已不存在";
                return;
            }

            if (item.IsFolderBatch)
            {
                item.BatchIndex = i + 1;
                item.TotalBytes = entry.TotalBytes;
                item.BytesTransferred = 0;
            }

            var ok = await SendFileWithRetryAsync(
                item, Guid.NewGuid(), entry.FullPath, entry.TotalBytes,
                plan.Peer, plan.Sequence, i, plan.Files.Count,
                plan.TargetDirectory, entry.RelativePath, plan.DirectToPath,
                plan.GroupKey, i, plan.GroupCount, linked.Token).ConfigureAwait(false);
            if (!ok) return;
        }

        if (item.IsFolderBatch)
        {
            item.BytesTransferred = item.TotalBytes = item.BatchTotalBytes > 0 ? item.BatchTotalBytes : item.TotalBytes;
            item.State = TransferState.Completed;
        }

        ClearItemAbort(item.Id);
    }

    private void RememberSendPlan(
        TransferItem item,
        string peer,
        long seq,
        string? targetDirectory,
        bool directToPath,
        string? groupKey,
        int groupIndex,
        int groupCount,
        List<DirectEntry> files)
    {
        lock (_gate)
        {
            _sendPlans[item.Id] = new SendPlan(
                peer, seq, targetDirectory, directToPath, groupKey, groupIndex, groupCount, files.ToList());
        }
    }

    private async Task<bool> SendFileCoreAsync(
        TransferItem uiItem,
        Guid transferId,
        string fullPath,
        long totalBytes,
        string peer,
        long seq,
        int index,
        int count,
        string? targetDirectory,
        string? relativePath,
        bool directToPath,
        string? groupKey,
        int groupIndex,
        int groupCount,
        CancellationToken ct = default)
    {
        lock (_gate) _activeSends[uiItem.Id] = (peer, transferId);
        var acceptWaiter = CreateAcceptWaiter(transferId);
        var completeWaiter = CreateCompleteAckWaiter(transferId);
        var interactive = totalBytes <= FileTransferLimits.SmallFileBytes;
        var sendClass = interactive ? BulkSendClass.Interactive : BulkSendClass.Large;
        SemaphoreSlim? largeGate = null;
        var largeGateHeld = false;
        if (interactive) Interlocked.Increment(ref _interactiveSends);
        else Interlocked.Increment(ref _largeSends);
        try
        {
            ct.ThrowIfCancellationRequested();
            if (!uiItem.IsFolderBatch)
                uiItem.State = TransferState.Transferring;

            if (!interactive)
            {
                largeGate = _largeSendGates.GetOrAdd(peer, _ => new SemaphoreSlim(1, 1));
                await largeGate.WaitAsync(ct).ConfigureAwait(false);
                largeGateHeld = true;
            }

            using var scope = BulkSendScope.Enter(sendClass);
            var info = new FileInfo(fullPath);
            var resume = _connections.PeerSupportsFileResume(peer);
            var sha256 = info.Exists ? ComputeFileSha256Hex(fullPath) : null;
            var offer = MessageCodec.JsonBytes(new FileOfferPayload
            {
                TransferId = transferId,
                FileName = Path.GetFileName(fullPath),
                TotalBytes = totalBytes,
                Sequence = seq,
                FileIndex = index,
                FileCount = count,
                TargetDirectory = targetDirectory,
                RelativePath = relativePath ?? Path.GetFileName(fullPath),
                DirectToPath = directToPath,
                GroupKey = groupKey,
                GroupIndex = groupIndex,
                GroupCount = groupCount,
                TransferKey = BuildTransferKey(fullPath, totalBytes, info.Exists ? info.LastWriteTimeUtc.Ticks : 0),
                Resume = resume,
                SourceSize = totalBytes,
                SourceWriteUtc = info.Exists ? info.LastWriteTimeUtc.Ticks : 0,
                Sha256 = sha256
            });
            if (!await _connections.SendToAsync(peer, MessageType.FileOffer, offer).ConfigureAwait(false))
                throw new IOException($"对端未连接: {peer}");

            // 必须等对端打开目标文件并 Accept，否则本机“已完成”、对端卡在 0%
            var resumeOffset = await WaitPeerAcceptAsync(acceptWaiter, ct).ConfigureAwait(false);
            if (resumeOffset < 0) resumeOffset = 0;
            if (resumeOffset > totalBytes) resumeOffset = 0;

            // 共享模式对齐资源管理器：允许源文件仍被另一进程写/删时读取，
            // 否则日志等正被持有的文件会报「正由另一进程使用」。
            await using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                ChunkSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (resumeOffset > 0)
                fs.Seek(resumeOffset, SeekOrigin.Begin);
            var buffer = new byte[ChunkSize];
            long offset = resumeOffset;
            uiItem.BytesTransferred = offset;
            var lastUi = DateTime.UtcNow;
            while (offset < totalBytes)
            {
                ct.ThrowIfCancellationRequested();
                var n = await fs.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
                if (n <= 0) break;

                var payload = new byte[24 + n];
                transferId.ToByteArray().CopyTo(payload, 0);
                BitConverter.TryWriteBytes(payload.AsSpan(16, 8), offset);
                Buffer.BlockCopy(buffer, 0, payload, 24, n);
                if (!await _connections.SendToAsync(peer, MessageType.FileChunk, payload).ConfigureAwait(false))
                    throw new IOException("传输中断：连接已断开");
                offset += n;
                if (!resume && ((DateTime.UtcNow - lastUi).TotalMilliseconds >= 80 || offset >= totalBytes))
                {
                    uiItem.BytesTransferred = offset;
                    lastUi = DateTime.UtcNow;
                }

                if (!interactive && (_connections.IsMediaAlive(peer) || Volatile.Read(ref _interactiveSends) > 0))
                    await Task.Delay(8, ct).ConfigureAwait(false);
            }

            ct.ThrowIfCancellationRequested();
            var done = MessageCodec.JsonBytes(new FileControlPayload { TransferId = transferId });
            if (!await _connections.SendToAsync(peer, MessageType.FileComplete, done).ConfigureAwait(false))
                throw new IOException("传输中断：连接已断开");

            if (resume)
                await WaitCompleteAckAsync(completeWaiter, ct).ConfigureAwait(false);

            uiItem.BytesTransferred = totalBytes;
            if (!uiItem.IsFolderBatch)
            {
                uiItem.State = TransferState.Completed;
                NotifyStatus($"已发送: {uiItem.FileName} → {peer}");
                QueueSaveHistory();
            }

            return true;
        }
        catch (OperationCanceledException)
        {
            if (uiItem.State is not (TransferState.Failed or TransferState.Cancelled or TransferState.Completed))
            {
                uiItem.State = TransferState.Cancelled;
                uiItem.Status = "已取消";
            }

            try
            {
                var abort = MessageCodec.JsonBytes(new FileControlPayload
                {
                    TransferId = transferId,
                    Reason = "用户取消"
                });
                await _connections.SendToAsync(peer, MessageType.FileAbort, abort).ConfigureAwait(false);
            }
            catch { /* ignore */ }
            return false;
        }
        catch (Exception ex)
        {
            uiItem.State = TransferState.Failed;
            uiItem.Status = ex.Message;
            NotifyStatus($"发送失败: {uiItem.FileName} — {ex.Message}");
            CompletePullWaiter(null);
            QueueSaveHistory();
            try
            {
                var abort = MessageCodec.JsonBytes(new FileControlPayload
                {
                    TransferId = transferId,
                    Reason = ex.Message
                });
                await _connections.SendToAsync(peer, MessageType.FileAbort, abort).ConfigureAwait(false);
            }
            catch { /* ignore */ }
            return false;
        }
        finally
        {
            if (largeGateHeld && largeGate != null)
            {
                try { largeGate.Release(); } catch { /* ignore */ }
            }

            if (interactive) Interlocked.Decrement(ref _interactiveSends);
            else Interlocked.Decrement(ref _largeSends);
            ClearAcceptWaiter(transferId);
            ClearCompleteAckWaiter(transferId);
            lock (_gate) _activeSends.Remove(uiItem.Id);
        }
    }

    private static string BuildTransferKey(string fullPath, long size, long writeUtc)
        => $"{fullPath}|{size}|{writeUtc}";

    internal static string ComputeFileSha256Hex(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 1024 * 128, FileOptions.SequentialScan);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    /// <summary>跳过已存在文件必须核对内容哈希。无哈希的旧发送端不能按“同尺寸”跳过。</summary>
    /// <summary>按声明 offset 写入；超前块先缓存，等前面补齐再落盘，避免 Length 先撑满留下空洞。</summary>
    private static bool TryWriteReceiveChunk(ReceiveState state, long offset, byte[] data)
    {
        if (data.Length == 0) return offset == state.ContiguousBytes;
        if (offset < 0) return false;
        if (state.TotalBytes >= 0 && offset + data.Length > state.TotalBytes)
            return false;

        if (offset + data.Length <= state.ContiguousBytes)
            return true;

        if (offset < state.ContiguousBytes)
            return false;

        if (offset > state.ContiguousBytes)
        {
            state.PendingChunks[offset] = data;
            return true;
        }

        WriteReceiveBytes(state, data);
        while (state.PendingChunks.Count > 0)
        {
            var next = state.PendingChunks.First();
            if (next.Key > state.ContiguousBytes)
                break;
            state.PendingChunks.Remove(next.Key);
            if (next.Key + next.Value.Length <= state.ContiguousBytes)
                continue;
            if (next.Key < state.ContiguousBytes)
                return false;
            WriteReceiveBytes(state, next.Value);
        }

        return true;
    }

    private static void WriteReceiveBytes(ReceiveState state, byte[] data)
    {
        state.Stream.Position = state.ContiguousBytes;
        state.Stream.Write(data, 0, data.Length);
        state.ContiguousBytes += data.Length;
    }

    private static bool DestMatchesOfferHash(string dest, string? expectedSha256)
    {
        if (string.IsNullOrWhiteSpace(expectedSha256) || !File.Exists(dest))
            return false;
        try
        {
            var actual = ComputeFileSha256Hex(dest);
            return string.Equals(actual, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private TaskCompletionSource<(string? Abort, long ResumeOffset)> CreateAcceptWaiter(Guid transferId)
    {
        var tcs = new TaskCompletionSource<(string? Abort, long ResumeOffset)>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_acceptWaiters.TryGetValue(transferId, out var old))
                old.TrySetCanceled();
            _acceptWaiters[transferId] = tcs;
        }

        return tcs;
    }

    private TaskCompletionSource<string?> CreateCompleteAckWaiter(Guid transferId)
    {
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_completeAckWaiters.TryGetValue(transferId, out var old))
                old.TrySetCanceled();
            _completeAckWaiters[transferId] = tcs;
        }

        return tcs;
    }

    private void ClearAcceptWaiter(Guid transferId)
    {
        lock (_gate) _acceptWaiters.Remove(transferId);
    }

    private void ClearCompleteAckWaiter(Guid transferId)
    {
        lock (_gate) _completeAckWaiters.Remove(transferId);
    }

    private void CompleteAcceptWaiter(Guid transferId, string? abortReason, long resumeOffset = 0)
    {
        TaskCompletionSource<(string? Abort, long ResumeOffset)>? tcs;
        lock (_gate)
        {
            if (!_acceptWaiters.Remove(transferId, out tcs))
                return;
        }

        tcs.TrySetResult((abortReason, resumeOffset));
    }

    private void CompleteAckWaiter(Guid transferId, string? abortReason)
    {
        TaskCompletionSource<string?>? tcs;
        lock (_gate)
        {
            if (!_completeAckWaiters.Remove(transferId, out tcs))
                return;
        }

        tcs.TrySetResult(abortReason);
    }

    private static async Task<long> WaitPeerAcceptAsync(
        TaskCompletionSource<(string? Abort, long ResumeOffset)> waiter, CancellationToken ct)
    {
        var completed = await Task.WhenAny(waiter.Task, Task.Delay(TimeSpan.FromSeconds(45), ct))
            .ConfigureAwait(false);
        if (completed != waiter.Task)
            throw new IOException("对端未接受传输（超时）。目标文件可能正被占用或无法写入。");

        var (abortReason, resumeOffset) = await waiter.Task.ConfigureAwait(false);
        if (!string.IsNullOrEmpty(abortReason))
            throw new IOException(abortReason);
        return resumeOffset;
    }

    private static async Task WaitCompleteAckAsync(TaskCompletionSource<string?> waiter, CancellationToken ct)
    {
        var completed = await Task.WhenAny(waiter.Task, Task.Delay(TimeSpan.FromSeconds(90), ct))
            .ConfigureAwait(false);
        if (completed != waiter.Task)
            throw new IOException("对端未确认落盘完成");

        var abortReason = await waiter.Task.ConfigureAwait(false);
        if (!string.IsNullOrEmpty(abortReason))
            throw new IOException(abortReason);
    }

    private void HandleFileAccept(byte[] payload)
    {
        var ctrl = MessageCodec.DecodeJson<FileControlPayload>(payload);
        if (ctrl == null) return;
        CompleteAcceptWaiter(ctrl.TransferId, abortReason: null, ctrl.ResumeOffset);
    }

    private void HandleFileProgressAck(byte[] payload)
    {
        var ctrl = MessageCodec.DecodeJson<FileControlPayload>(payload);
        if (ctrl == null) return;
        TransferItem? item = null;
        lock (_gate)
        {
            foreach (var kv in _activeSends)
            {
                if (kv.Value.TransferId != ctrl.TransferId) continue;
                item = Items.FirstOrDefault(i => i.Id == kv.Key);
                break;
            }
        }

        if (item != null && ctrl.BytesWritten >= 0)
            item.BytesTransferred = Math.Min(item.TotalBytes, ctrl.BytesWritten);
    }

    private void HandleFileCompleteAck(byte[] payload)
    {
        var ctrl = MessageCodec.DecodeJson<FileControlPayload>(payload);
        if (ctrl == null) return;
        CompleteAckWaiter(ctrl.TransferId, abortReason: null);
    }

    private CancellationToken GetItemAbortToken(TransferItem item)
    {
        lock (_gate)
        {
            if (_itemAbort.TryGetValue(item.Id, out var existing))
            {
                try { existing.Cancel(); } catch { /* ignore */ }
                try { existing.Dispose(); } catch { /* ignore */ }
            }

            var cts = new CancellationTokenSource();
            _itemAbort[item.Id] = cts;
            return cts.Token;
        }
    }

    private void ClearItemAbort(Guid itemId)
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            if (!_itemAbort.Remove(itemId, out cts)) return;
        }

        try { cts.Dispose(); } catch { /* ignore */ }
    }

    /// <summary>中止该项进行中的收发，并通知对端。</summary>
    private void AbortItemTransfers(TransferItem item)
    {
        CancellationTokenSource? cts;
        (string Peer, Guid TransferId)? activeSend = null;
        List<ReceiveState> receives;
        lock (_gate)
        {
            _itemAbort.Remove(item.Id, out cts);
            if (_activeSends.TryGetValue(item.Id, out var send))
                activeSend = send;

            receives = _receiving.Values.Where(r => ReferenceEquals(r.Item, item)).ToList();
            foreach (var r in receives)
                _receiving.Remove(r.TransferId);

            var folderKeys = _folderUiItems.Where(kv => ReferenceEquals(kv.Value, item)).Select(kv => kv.Key).ToList();
            foreach (var k in folderKeys)
            {
                _folderUiItems.Remove(k);
                _folderUiCompleted.Remove(k);
            }
        }

        try { cts?.Cancel(); } catch { /* ignore */ }
        try { cts?.Dispose(); } catch { /* ignore */ }

        if (activeSend is { } sendInfo)
        {
            try
            {
                var abort = MessageCodec.JsonBytes(new FileControlPayload
                {
                    TransferId = sendInfo.TransferId,
                    Reason = "用户取消"
                });
                _ = _connections.SendToAsync(sendInfo.Peer, MessageType.FileAbort, abort);
            }
            catch { /* ignore */ }
        }

        foreach (var state in receives)
        {
            try { state.Stream.Dispose(); } catch { /* ignore */ }
            try
            {
                if (File.Exists(state.PartPath))
                    File.Delete(state.PartPath);
                if (File.Exists(state.SidecarPath))
                    File.Delete(state.SidecarPath);
                if (File.Exists(state.DestPath))
                    File.Delete(state.DestPath);
            }
            catch { /* ignore */ }

            var peer = state.Item.PeerName;
            if (string.IsNullOrWhiteSpace(peer)) continue;
            try
            {
                var abort = MessageCodec.JsonBytes(new FileControlPayload
                {
                    TransferId = state.TransferId,
                    Reason = "用户取消"
                });
                _ = _connections.SendToAsync(peer, MessageType.FileAbort, abort);
            }
            catch { /* ignore */ }
        }

        CompletePullWaiter(null);
    }

    private void NotifyStatus(string message) => UiMarshal.Post(() => StatusMessage?.Invoke(message));

    private static string FormatClipboardItemSummary(int fileCount, int dirCount)
    {
        if (dirCount == 0) return Loc.T("Status.ClipFiles", fileCount);
        if (fileCount == 0) return Loc.T("Status.ClipFolders", dirCount);
        return Loc.T("Status.ClipFilesAndFolders", fileCount, dirCount);
    }

    private void OnMessage(string peer, NetMessage msg)
    {
        switch (msg.Type)
        {
            case MessageType.ClipboardFilesAnnounce:
                HandleAnnounce(peer, msg.Payload);
                break;
            case MessageType.ClipboardFilesPull:
                _ = HandlePullAsync(peer, msg.Payload);
                break;
            case MessageType.ClipboardInlineAnnounce:
                HandleInlineAnnounce(peer, msg.Payload, legacyPngOnly: false);
                break;
            case MessageType.ClipboardInlinePull:
                _ = HandleInlinePullAsync(peer, msg.Payload, legacyPngOnly: false);
                break;
            case MessageType.ClipboardInlineChunk:
                HandleInlineChunk(msg.Payload);
                break;
            case MessageType.ClipboardInlineComplete:
                HandleInlineComplete(msg.Payload, legacyPngOnly: false);
                break;
            case MessageType.ClipboardImageAnnounce:
                HandleLegacyImageAnnounce(peer, msg.Payload);
                break;
            case MessageType.ClipboardImagePull:
                _ = HandleInlinePullAsync(peer, msg.Payload, legacyPngOnly: true);
                break;
            case MessageType.ClipboardImageChunk:
                HandleInlineChunk(msg.Payload);
                break;
            case MessageType.ClipboardImageComplete:
                HandleInlineComplete(msg.Payload, legacyPngOnly: true);
                break;
            case MessageType.FileOffer:
                _ = HandleOfferAsync(peer, msg.Payload);
                break;
            case MessageType.FileAccept:
                HandleFileAccept(msg.Payload);
                break;
            case MessageType.FileProgressAck:
                HandleFileProgressAck(msg.Payload);
                break;
            case MessageType.FileCompleteAck:
                HandleFileCompleteAck(msg.Payload);
                break;
            case MessageType.FileChunk:
                EnqueueChunkWrite(msg.Payload);
                break;
            case MessageType.FileComplete:
                EnqueueFileComplete(msg.Payload);
                break;
            case MessageType.FileAbort:
                EnqueueFileAbort(msg.Payload);
                break;
            case MessageType.FileTransferRemove:
                HandleTransferRemove(peer, msg.Payload);
                break;
            case MessageType.ClipboardText:
                HandleClipboardText(msg.Payload);
                break;
            case MessageType.RemoteFoldersQuery:
                _ = HandleRemoteFoldersQueryAsync(peer);
                break;
            case MessageType.RemoteFoldersReply:
                HandleRemoteFoldersReply(peer, msg.Payload);
                break;
        }
    }

    /// <summary>查询对端常用保存位置。</summary>
    public async Task<RemoteFoldersPayload?> QueryRemoteFoldersAsync(string peer, CancellationToken ct = default)
    {
        // 设备管理中的远程/信令/中继对端可能尚未建连：先按路径拉起控制面
        if (!await _connections.EnsurePeerReachableAsync(peer, timeoutMs: 12000, ct).ConfigureAwait(false))
            return null;

        var tcs = new TaskCompletionSource<RemoteFoldersPayload?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            _foldersQueryTcs = tcs;
            _foldersQueryPeer = peer;
        }

        if (!await _connections.SendToAsync(peer, MessageType.RemoteFoldersQuery, []).ConfigureAwait(false))
        {
            lock (_gate)
            {
                if (ReferenceEquals(_foldersQueryTcs, tcs))
                {
                    _foldersQueryTcs = null;
                    _foldersQueryPeer = null;
                }
            }
            return null;
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));
            using (timeoutCts.Token.Register(() => tcs.TrySetResult(null)))
                return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_foldersQueryTcs, tcs))
                {
                    _foldersQueryTcs = null;
                    _foldersQueryPeer = null;
                }
            }
        }
    }

    /// <summary>
    /// 直接推送文件/文件夹到对端指定目录（保留相对目录结构）。
    /// </summary>
    public async Task StartDirectTransferAsync(
        string peer,
        string targetDirectory,
        IReadOnlyList<string> paths,
        CancellationToken ct = default)
    {
        if (!_settings.TransferFile)
        {
            NotifyStatus("未启用文件传输");
            RecordUnsent(peer, paths, "未启用文件传输");
            return;
        }

        if (string.IsNullOrWhiteSpace(peer))
        {
            NotifyStatus("目标电脑未连接");
            RecordUnsent(peer, paths, "目标电脑未连接");
            return;
        }

        targetDirectory = targetDirectory.Trim().TrimEnd('\\', '/');
        if (string.IsNullOrWhiteSpace(targetDirectory))
        {
            NotifyStatus("请指定对端保存位置");
            RecordUnsent(peer, paths, "未指定对端保存位置");
            return;
        }

        var entries = ExpandTransferEntries(paths);
        if (entries.Count == 0)
        {
            NotifyStatus("没有可传输的文件");
            RecordUnsent(peer, paths, "没有可传输的文件");
            return;
        }

        NotifyStatus($"正在连接 {peer}（局域网 / 中继节点 / 信令）…");
        if (!await _connections.EnsurePeerReachableAsync(peer, timeoutMs: 20000, ct).ConfigureAwait(false))
        {
            NotifyStatus($"目标电脑未连通：{peer}");
            RecordUnsent(peer, paths, $"目标电脑未连通：{peer}");
            return;
        }

        var seq = NextSequence();
        NotifyStatus($"直接传输 {entries.Count} 个文件 → {peer}:{targetDirectory}");
        await SendExpandedGroupsAsync(peer, seq, entries, targetDirectory, directToPath: true, ct)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// 发起即留痕：没发出去也落一行失败记录（含原因），
    /// 否则传输列表一片空白，用户无法判断"是没发送还是已发完"。
    /// </summary>
    private void RecordUnsent(string? peer, IReadOnlyList<string>? paths, string reason)
    {
        IReadOnlyList<string> list = paths ?? Array.Empty<string>();
        var label = list.Count switch
        {
            0 => "未选择文件",
            1 => Path.GetFileName(list[0].TrimEnd('\\', '/')),
            _ => $"{list.Count} 个文件"
        };
        var item = new TransferItem
        {
            Id = Guid.NewGuid(),
            Direction = TransferDirection.Send,
            FileName = label,
            FullPath = list.Count > 0 ? list[0] : "",
            PeerName = (peer ?? "").Trim(),
            State = TransferState.Failed
        };
        // State 会先把状态写成「失败」，这里再盖成具体原因
        item.Status = reason;
        AddItem(item);
    }

    private static List<DirectEntry> ExpandTransferEntries(IReadOnlyList<string> paths)
    {
        var result = new List<DirectEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in paths)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var path = raw.Trim();
            if (IsBareDriveRelative(path)) continue;

            if (File.Exists(path))
            {
                var fi = new FileInfo(path);
                if (!seen.Add(fi.FullName)) continue;
                result.Add(new DirectEntry(fi.FullName, fi.Name, fi.Length));
            }
            else if (Directory.Exists(path))
            {
                var root = new DirectoryInfo(path);
                var rootPrefix = root.FullName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                                 + Path.DirectorySeparatorChar;
                var added = 0;
                try
                {
                    foreach (var file in root.EnumerateFiles("*", SearchOption.AllDirectories))
                    {
                        if (!seen.Add(file.FullName)) continue;
                        var rel = file.FullName.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)
                            ? Path.Combine(root.Name, file.FullName[rootPrefix.Length..])
                            : Path.Combine(root.Name, file.Name);
                        result.Add(new DirectEntry(file.FullName, rel, file.Length));
                        added++;
                    }
                }
                catch
                {
                    // 部分子项不可枚举时仍尽量发送已枚举部分
                }

                // 空文件夹：用临时哨兵文件传结构，勿写入用户源目录
                if (added == 0)
                {
                    var markerRel = Path.Combine(root.Name, ".flyscreen_dir");
                    try
                    {
                        var markerFull = Path.Combine(Path.GetTempPath(),
                            "flyscreen_dir_" + Guid.NewGuid().ToString("N"));
                        File.WriteAllBytes(markerFull, []);
                        if (seen.Add(markerFull))
                            result.Add(new DirectEntry(markerFull, markerRel, 0));
                    }
                    catch
                    {
                        // ignore
                    }
                }
            }
        }

        return result;
    }

    /// <summary>裸盘符 / 盘根串（如 "D:"、"D:\"、"D:/"）不是完整可传输路径，不能作为传输源。</summary>
    private static bool IsBareDriveRelative(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var p = path.Trim();
        if (p.Length < 2 || p[1] != ':' || !char.IsAsciiLetter(p[0])) return false;
        if (p.Length == 2) return true;
        return p.Length == 3 && (p[2] == '\\' || p[2] == '/');
    }

    private async Task HandleRemoteFoldersQueryAsync(string peer)
    {
        var payload = MessageCodec.JsonBytes(BuildLocalFoldersPayload());
        await _connections.SendToAsync(peer, MessageType.RemoteFoldersReply, payload).ConfigureAwait(false);
    }

    private void HandleRemoteFoldersReply(string peer, byte[] payload)
    {
        var folders = MessageCodec.DecodeJson<RemoteFoldersPayload>(payload);
        TaskCompletionSource<RemoteFoldersPayload?>? tcs;
        string? expected;
        lock (_gate)
        {
            tcs = _foldersQueryTcs;
            expected = _foldersQueryPeer;
        }

        if (tcs == null) return;
        if (expected != null && !string.Equals(expected, peer, StringComparison.OrdinalIgnoreCase))
            return;

        if (folders != null && string.IsNullOrWhiteSpace(folders.MachineName))
            folders.MachineName = peer;
        tcs.TrySetResult(folders);
    }

    public RemoteFoldersPayload BuildLocalFoldersPayload()
    {
        // 本机是手机时：Scoped Storage 下桌面/文档/下载不可靠，上报时只填 Inbox。
        // 效果：其他端「向本机直传」只看到收件箱+自定义；本机向电脑直传仍用对端上报的 5 项。
        if (OperatingSystem.IsAndroid() || OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst())
        {
            return new RemoteFoldersPayload
            {
                MachineName = Environment.MachineName,
                Desktop = "",
                Documents = "",
                Downloads = "",
                Inbox = _inboxDir
            };
        }

        static string Special(Environment.SpecialFolder folder)
        {
            try { return Environment.GetFolderPath(folder); }
            catch { return ""; }
        }

        var downloads = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

        return new RemoteFoldersPayload
        {
            MachineName = Environment.MachineName,
            Desktop = Special(Environment.SpecialFolder.DesktopDirectory),
            Documents = Special(Environment.SpecialFolder.MyDocuments),
            Downloads = Directory.Exists(downloads) ? downloads : Special(Environment.SpecialFolder.UserProfile),
            Inbox = _inboxDir
        };
    }

    private void HandleAnnounce(string peer, byte[] payload)
    {
        var announce = MessageCodec.DecodeJson<ClipboardFilesAnnouncePayload>(payload);
        if (announce == null || !_settings.TransferFile || !_settings.ShareClipboard)
        {
            NotifyStatus(announce == null
                ? "收到文件宣告但无法解析"
                : "收到文件宣告但未启用剪贴板/文件传输");
            return;
        }

        var list = announce.Files;
        if (list == null || list.Count == 0) return;

        // 拉取必须走会话名 peer；SourceMachine 仅展示（旧端/改名覆盖可能不一致）
        var display = string.IsNullOrWhiteSpace(announce.SourceMachine) ? peer : announce.SourceMachine.Trim();
        var imageOnly = ClipboardImagePaths.AreAllImageFiles(
            list.Select(f => (
                string.IsNullOrWhiteSpace(f.FileName) ? "file.bin" : f.FileName,
                f.IsDirectory)));
        lock (_gate)
        {
            _remotePending = new RemotePendingOffer(announce.Sequence, peer, list.ToList());
            // 纯图片文件可与位图内联并存；其它文件宣告仍覆盖未粘贴内联
            if (!imageOnly)
                _remoteInlinePending = null;
        }

        var dirs = list.Count(f => f.IsDirectory);
        var filesOnly = list.Count - dirs;
        var summary = FormatClipboardItemSummary(filesOnly, dirs);
        NotifyStatus(Loc.T("Status.PeerCopied", display, summary));
        try { RemoteFilesAnnounced?.Invoke(); } catch { /* ignore */ }
    }

    private void HandleLegacyImageAnnounce(string peer, byte[] payload)
    {
        var announce = MessageCodec.DecodeJson<ClipboardImageAnnouncePayload>(payload);
        if (announce == null || !_settings.ShareClipboard) return;
        if (announce.TotalBytes <= 0) return;

        var display = string.IsNullOrWhiteSpace(announce.SourceMachine) ? peer : announce.SourceMachine.Trim();
        RegisterRemoteInline(new RemoteInlinePending(
            announce.Sequence, peer, announce.TotalBytes, Loc.T("Clip.Summary.Image"), legacyPngOnly: true));
        NotifyStatus(Loc.T("Status.PeerCopiedImageKb", display, announce.TotalBytes / 1024.0));
        try { RemoteInlineAnnounced?.Invoke(); } catch { /* ignore */ }
    }

    private void HandleInlineAnnounce(string peer, byte[] payload, bool legacyPngOnly)
    {
        var announce = MessageCodec.DecodeJson<ClipboardInlineAnnouncePayload>(payload);
        if (announce == null || !_settings.ShareClipboard) return;
        if (announce.TotalBytes <= 0) return;

        var display = string.IsNullOrWhiteSpace(announce.SourceMachine) ? peer : announce.SourceMachine.Trim();
        var summary = string.IsNullOrWhiteSpace(announce.Summary)
            ? Loc.T("Clip.Summary.Clipboard")
            : announce.Summary;
        // 拉取目标用会话 peer，避免 SourceMachine 与握手机名不一致导致「宣告了但粘贴空」
        // 带图内联可与「紧邻前序」文件宣告并存（预览「复制图片」→ jpg + 位图）；
        // 独立截图/位图虽 HasImage=true，但不得保留更早的旧文件宣告。
        var allowFileCompanion = announce.HasImage;
        RegisterRemoteInline(new RemoteInlinePending(
            announce.Sequence, peer, announce.TotalBytes, summary, legacyPngOnly), allowFileCompanion);
        NotifyStatus(Loc.T("Status.PeerCopiedInlineKb", display, summary, announce.TotalBytes / 1024.0));
        try { RemoteInlineAnnounced?.Invoke(); } catch { /* ignore */ }
    }

    private void RegisterRemoteInline(RemoteInlinePending pending, bool allowFileCompanion = false)
    {
        lock (_gate)
        {
            _remoteInlinePending = pending;
            var keepFiles = allowFileCompanion
                && _remotePending != null
                && _remotePending.Sequence == pending.Sequence - 1;
            if (!keepFiles)
            {
                _remotePending = null;
                _lastPasteReadyPaths = null;
                _lastPasteEntries = null;
            }
        }
    }

    private async Task HandleInlinePullAsync(string peer, byte[] payload, bool legacyPngOnly)
    {
        long seq;
        if (legacyPngOnly)
        {
            var pull = MessageCodec.DecodeJson<ClipboardImagePullPayload>(payload);
            if (pull == null || !_settings.ShareClipboard) return;
            seq = pull.Sequence;
        }
        else
        {
            var pull = MessageCodec.DecodeJson<ClipboardInlinePullPayload>(payload);
            if (pull == null || !_settings.ShareClipboard) return;
            seq = pull.Sequence;
        }

        byte[]? blob;
        long localSeq;
        string summary;
        lock (_gate)
        {
            blob = _localPendingInlineBlob;
            localSeq = _localPendingInlineSeq;
            summary = _localPendingInlineSummary;
        }

        if (blob == null || blob.Length == 0 || localSeq != seq)
        {
            NotifyStatus($"收到 {peer} 的剪贴板拉取，但本地没有对应内容");
            return;
        }

        // 旧版只懂纯 PNG：若当前是打包内联，尝试解出 PNG 再发
        byte[] sendBlob = blob;
        if (legacyPngOnly)
        {
            try
            {
                var unpacked = ClipboardInlineData.Unpack(blob);
                if (unpacked.Png is not { Length: > 0 })
                {
                    NotifyStatus($"对端 {peer} 为旧版，且当前剪贴板无图片可发");
                    return;
                }
                sendBlob = unpacked.Png;
                summary = "图片";
            }
            catch
            {
                // 可能本地本身就是旧 PNG 缓存
            }
        }

        var chunkType = legacyPngOnly ? MessageType.ClipboardImageChunk : MessageType.ClipboardInlineChunk;
        var completeType = legacyPngOnly ? MessageType.ClipboardImageComplete : MessageType.ClipboardInlineComplete;

        NotifyStatus($"向 {peer} 发送{summary} {sendBlob.Length / 1024.0:0.#} KB");

        using var inlineScope = BulkSendScope.Enter(BulkSendClass.Interactive);
        Interlocked.Increment(ref _interactiveSends);
        try
        {
            for (long offset = 0; offset < sendBlob.Length; offset += ChunkSize)
            {
                var n = (int)Math.Min(ChunkSize, sendBlob.Length - offset);
                var frame = new byte[16 + n];
                BitConverter.TryWriteBytes(frame.AsSpan(0, 8), seq);
                BitConverter.TryWriteBytes(frame.AsSpan(8, 8), offset);
                Buffer.BlockCopy(sendBlob, (int)offset, frame, 16, n);
                if (!await _connections.SendToAsync(peer, chunkType, frame).ConfigureAwait(false))
                    throw new IOException("剪贴板传输中断");
            }

            var done = legacyPngOnly
                ? MessageCodec.JsonBytes(new ClipboardImageCompletePayload
                {
                    Sequence = seq,
                    TotalBytes = sendBlob.Length
                })
                : MessageCodec.JsonBytes(new ClipboardInlineCompletePayload
                {
                    Sequence = seq,
                    TotalBytes = sendBlob.Length
                });
            await _connections.SendToAsync(peer, completeType, done).ConfigureAwait(false);
            NotifyStatus($"{summary}已发送 → {peer}");
        }
        catch (Exception ex)
        {
            NotifyStatus("剪贴板发送失败: " + ex.Message);
        }
        finally
        {
            Interlocked.Decrement(ref _interactiveSends);
        }
    }

    private void HandleInlineChunk(byte[] payload)
    {
        if (payload.Length < 16) return;
        var seq = BitConverter.ToInt64(payload, 0);
        var offset = BitConverter.ToInt64(payload, 8);
        var dataLen = payload.Length - 16;

        InlineReceiveBuffer? buf;
        lock (_gate) _inlineReceiving.TryGetValue(seq, out buf);
        if (buf == null) return;

        try
        {
            if (offset < 0 || offset + dataLen > buf.Data.Length) return;
            Buffer.BlockCopy(payload, 16, buf.Data, (int)offset, dataLen);
            buf.Received = Math.Max(buf.Received, offset + dataLen);
        }
        catch
        {
            CompleteInlinePullWaiter(null);
        }
    }

    private void HandleInlineComplete(byte[] payload, bool legacyPngOnly)
    {
        long sequence;
        long totalBytes;
        if (legacyPngOnly)
        {
            var done = MessageCodec.DecodeJson<ClipboardImageCompletePayload>(payload);
            if (done == null) return;
            sequence = done.Sequence;
            totalBytes = done.TotalBytes;
        }
        else
        {
            var done = MessageCodec.DecodeJson<ClipboardInlineCompletePayload>(payload);
            if (done == null) return;
            sequence = done.Sequence;
            totalBytes = done.TotalBytes;
        }

        InlineReceiveBuffer? buf;
        lock (_gate)
            _inlineReceiving.Remove(sequence, out buf);

        _ = totalBytes;
        if (buf == null || buf.Received < buf.Data.Length)
        {
            CompleteInlinePullWaiter(null);
            return;
        }

        if (sequence > _lastAppliedRemoteSequence)
            _lastAppliedRemoteSequence = sequence;

        // 不在此处清 _remoteInlinePending：写入系统剪贴板失败时仍可再 Arm 拉取
        CompleteInlinePullWaiter(buf.Data);
    }

    /// <summary>内联内容已成功写入本机剪贴板后调用，避免重复拉取。</summary>
    public void MarkRemoteInlineConsumed(long sequence)
    {
        lock (_gate)
        {
            if (_remoteInlinePending?.Sequence == sequence)
                _remoteInlinePending = null;
        }
    }

    public long GetRemotePendingInlineSequence()
    {
        lock (_gate) return _remoteInlinePending?.Sequence ?? 0;
    }

    private async Task HandlePullAsync(string peer, byte[] payload)
    {
        var pull = MessageCodec.DecodeJson<ClipboardFilesPullPayload>(payload);
        if (pull == null || !_settings.TransferFile) return;

        LocalPendingOffer? pending;
        lock (_gate) pending = _localPending;
        if (pending == null || pending.Sequence != pull.Sequence)
        {
            NotifyStatus($"收到 {peer} 的拉取请求，但本地没有对应文件");
            return;
        }

        var target = string.IsNullOrWhiteSpace(pull.RequesterMachine) ? peer : pull.RequesterMachine;
        if (!string.Equals(target, peer, StringComparison.OrdinalIgnoreCase))
            target = peer;

        await SendPendingToPeerAsync(target, pending).ConfigureAwait(false);
    }

    private async Task HandleOfferAsync(string peer, byte[] payload)
    {
        var offer = MessageCodec.DecodeJson<FileOfferPayload>(payload);
        if (offer == null || !_settings.TransferFile) return;

        ReceiveState? existing;
        lock (_gate) _receiving.TryGetValue(offer.TransferId, out existing);
        if (existing != null)
        {
            try
            {
                var acceptDup = MessageCodec.JsonBytes(new FileControlPayload
                {
                    TransferId = offer.TransferId,
                    ResumeOffset = existing.Stream.Length
                });
                await _connections.SendToAsync(peer, MessageType.FileAccept, acceptDup).ConfigureAwait(false);
            }
            catch { /* ignore */ }
            return;
        }

        string dest;
        var displayName = offer.FileName;
        try
        {
            if (offer.DirectToPath && !string.IsNullOrWhiteSpace(offer.TargetDirectory))
            {
                var rel = string.IsNullOrWhiteSpace(offer.RelativePath) ? offer.FileName : offer.RelativePath;
                dest = ResolveDirectDestination(offer.TargetDirectory, rel);
                displayName = rel.Replace('\\', '/');
                var parent = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(parent))
                    Directory.CreateDirectory(parent);
            }
            else
            {
                // 剪贴板拉取：按相对路径落盘，保留文件夹结构
                var rel = string.IsNullOrWhiteSpace(offer.RelativePath) ? offer.FileName : offer.RelativePath;
                displayName = rel.Replace('\\', '/');
                dest = ResolveDirectDestination(
                    Path.Combine(_inboxDir, $"seq_{offer.Sequence}"),
                    rel);
                var parent = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(parent))
                    Directory.CreateDirectory(parent);
            }
        }
        catch (Exception ex)
        {
            NotifyStatus($"拒绝接收 {offer.FileName}: {ex.Message}");
            try
            {
                var abort = MessageCodec.JsonBytes(new FileControlPayload
                {
                    TransferId = offer.TransferId,
                    Reason = ex.Message
                });
                await _connections.SendToAsync(peer, MessageType.FileAbort, abort).ConfigureAwait(false);
            }
            catch { /* ignore */ }
            return;
        }

        // 空目录哨兵不进传输列表
        var isDirMarker = string.Equals(Path.GetFileName(displayName), ".flyscreen_dir",
            StringComparison.OrdinalIgnoreCase);

        TransferItem item;
        var groupKey = offer.GroupKey;
        var groupCount = offer.GroupCount;
        // 兼容旧对端：无 Group 字段时，从相对路径推断文件夹
        if (string.IsNullOrWhiteSpace(groupKey) && groupCount <= 1)
        {
            var rel = (offer.RelativePath ?? displayName).Replace('\\', '/');
            var slash = rel.IndexOf('/');
            if (slash > 0)
            {
                groupKey = rel[..slash];
                groupCount = Math.Max(1, offer.FileCount);
            }
        }

        var isFolderBatch = !string.IsNullOrWhiteSpace(groupKey) && groupCount > 1;
        if (isFolderBatch)
        {
            item = GetOrCreateFolderUiItem(
                offer.Sequence, groupKey!, peer, dest, groupCount, offer.GroupIndex, offer.TotalBytes);
            if (isDirMarker)
            {
                // 仍接收落盘，但不刷新为“当前文件”
            }
            else
            {
                item.BatchIndex = offer.GroupIndex + 1;
                item.BatchCount = Math.Max(item.BatchCount, groupCount);
                item.TotalBytes = offer.TotalBytes;
                item.BytesTransferred = 0;
                item.State = TransferState.Transferring;
                item.BatchTotalBytes += offer.TotalBytes;
            }
        }
        else
        {
            item = new TransferItem
            {
                Id = offer.TransferId,
                Direction = TransferDirection.Receive,
                FileName = displayName,
                FullPath = dest,
                TotalBytes = offer.TotalBytes,
                PeerName = peer,
                Sequence = offer.Sequence,
                GroupKey = null,
                State = TransferState.Transferring,
                BytesTransferred = 0
            };
            if (!isDirMarker)
                AddItem(item);
        }

        var partPath = dest + ".flypart";
        var sidecarPath = partPath + ".json";
        long resumeOffset = 0;
        var resume = offer.Resume && !string.IsNullOrWhiteSpace(offer.TransferKey);
        if (resume)
        {
            try
            {
                if (File.Exists(dest) && offer.TotalBytes >= 0
                    && new FileInfo(dest).Length == offer.TotalBytes
                    && DestMatchesOfferHash(dest, offer.Sha256))
                {
                    var skip = MessageCodec.JsonBytes(new FileControlPayload
                    {
                        TransferId = offer.TransferId,
                        ResumeOffset = offer.TotalBytes
                    });
                    await _connections.SendToAsync(peer, MessageType.FileAccept, skip).ConfigureAwait(false);
                    var done = MessageCodec.JsonBytes(new FileControlPayload { TransferId = offer.TransferId });
                    await _connections.SendToAsync(peer, MessageType.FileCompleteAck, done).ConfigureAwait(false);
                    NotifyFileReceiveFinalized(dest);
                    if (!isFolderBatch && !isDirMarker)
                    {
                        item.BytesTransferred = offer.TotalBytes;
                        item.State = TransferState.Completed;
                    }

                    return;
                }

                resumeOffset = TryReadResumeOffset(partPath, sidecarPath, offer);
            }
            catch
            {
                resumeOffset = 0;
            }
        }

        FileStream fs;
        try
        {
            fs = OpenReceiveWriteStream(partPath, resumeOffset);
            WriteSidecar(sidecarPath, offer, peer, dest, resumeOffset);
        }
        catch (Exception ex)
        {
            var reason = FormatReceiveWriteError(dest, ex);
            if (!isDirMarker)
            {
                item.State = TransferState.Failed;
                item.Status = reason;
            }

            NotifyStatus($"拒绝接收 {displayName}: {reason}");
            QueueSaveHistory();
            try
            {
                var abort = MessageCodec.JsonBytes(new FileControlPayload
                {
                    TransferId = offer.TransferId,
                    Reason = reason
                });
                await _connections.SendToAsync(peer, MessageType.FileAbort, abort).ConfigureAwait(false);
            }
            catch { /* ignore */ }
            return;
        }

        lock (_gate)
        {
            _receiving[offer.TransferId] = new ReceiveState(
                offer.TransferId, item, fs, offer.Sequence, offer.DirectToPath, dest, isFolderBatch,
                partPath, sidecarPath, peer, offer.TotalBytes, offer.TransferKey ?? "", offer.SourceWriteUtc,
                offer.Sha256);
            if (resumeOffset > 0)
                item.BytesTransferred = resumeOffset;
            if (!_batches.TryGetValue(offer.Sequence, out var batch))
            {
                batch = new BatchReceive(offer.Sequence, Math.Max(1, offer.FileCount));
                _batches[offer.Sequence] = batch;
            }
            else if (offer.FileCount > batch.ExpectedCount)
            {
                batch.ExpectedCount = offer.FileCount;
            }
        }

        try
        {
            var accept = MessageCodec.JsonBytes(new FileControlPayload
            {
                TransferId = offer.TransferId,
                ResumeOffset = resumeOffset
            });
            await _connections.SendToAsync(peer, MessageType.FileAccept, accept).ConfigureAwait(false);
        }
        catch { /* ignore */ }

        NotifyStatus(offer.DirectToPath
            ? $"直接接收: {displayName} → {dest}"
            : isFolderBatch
                ? $"接收文件夹: {groupKey} ({offer.GroupIndex + 1}/{groupCount}) ← {peer}"
                : $"接收中: {offer.FileName} ← {peer}");
    }

    /// <summary>打开接收落盘流；同名占用时给出可读错误，避免列表卡在 0%。</summary>
    private static FileStream OpenReceiveWriteStream(string dest, long resumeOffset = 0)
    {
        try
        {
            if (resumeOffset > 0 && File.Exists(dest))
            {
                var fs = new FileStream(dest, FileMode.Open, FileAccess.Write, FileShare.Read,
                    ChunkSize, useAsync: true);
                if (fs.Length < resumeOffset)
                {
                    fs.Dispose();
                    resumeOffset = 0;
                }
                else
                {
                    fs.SetLength(resumeOffset);
                    fs.Position = resumeOffset;
                    return fs;
                }
            }

            return new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.Read,
                ChunkSize, useAsync: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException(FormatReceiveWriteError(dest, ex), ex);
        }
    }

    private static long TryReadResumeOffset(string partPath, string sidecarPath, FileOfferPayload offer)
    {
        if (!File.Exists(partPath) || !File.Exists(sidecarPath)) return 0;
        try
        {
            var meta = JsonSerializer.Deserialize<FlyPartMeta>(File.ReadAllText(sidecarPath));
            if (meta == null) return 0;
            if (!string.Equals(meta.TransferKey, offer.TransferKey, StringComparison.Ordinal)) return 0;
            if (meta.TotalBytes != offer.TotalBytes || meta.SourceWriteUtc != offer.SourceWriteUtc) return 0;
            var len = new FileInfo(partPath).Length;
            if (len < 0 || len > offer.TotalBytes) return 0;
            return len;
        }
        catch
        {
            return 0;
        }
    }

    private static void WriteSidecar(string sidecarPath, FileOfferPayload offer, string peer, string dest, long written)
    {
        try
        {
            var meta = new FlyPartMeta
            {
                TransferKey = offer.TransferKey ?? "",
                SourceMachine = peer,
                DestPath = dest,
                TotalBytes = offer.TotalBytes,
                SourceWriteUtc = offer.SourceWriteUtc,
                BytesWritten = written,
                UpdatedUtc = DateTime.UtcNow.Ticks
            };
            File.WriteAllText(sidecarPath, JsonSerializer.Serialize(meta));
        }
        catch { /* 旁路失败不阻断接收 */ }
    }

    private static string FormatReceiveWriteError(string dest, Exception ex)
    {
        var name = Path.GetFileName(dest);
        if (string.IsNullOrEmpty(name)) name = dest;
        if (IsSharingOrLockError(ex))
            return $"目标文件正被占用，无法覆盖「{name}」。请先关闭该文件后重试。";
        if (ex is UnauthorizedAccessException || IsAccessDenied(ex))
            return $"无权限写入「{name}」。";
        var detail = string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message.Trim();
        return $"无法写入「{name}」：{detail}";
    }

    private static bool IsSharingOrLockError(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException!)
        {
            if (e is IOException io)
            {
                var code = io.HResult & 0xFFFF;
                // ERROR_SHARING_VIOLATION=32, ERROR_LOCK_VIOLATION=33
                if (code is 32 or 33) return true;
                var msg = io.Message ?? "";
                if (msg.Contains("being used by another process", StringComparison.OrdinalIgnoreCase)
                    || msg.Contains("正由另一进程使用", StringComparison.Ordinal)
                    || msg.Contains("Sharing", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        return false;
    }

    private static bool IsAccessDenied(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException!)
        {
            if (e is UnauthorizedAccessException) return true;
            if (e is IOException io && (io.HResult & 0xFFFF) == 5) return true;
        }

        return false;
    }

    private TransferItem GetOrCreateFolderUiItem(
        long sequence,
        string groupKey,
        string peer,
        string sampleDest,
        int groupCount,
        int groupIndex,
        long fileBytes)
    {
        var key = (sequence, groupKey);
        lock (_gate)
        {
            if (_folderUiItems.TryGetValue(key, out var existing))
                return existing;
        }

        string folderPath;
        try
        {
            var parent = Path.GetDirectoryName(sampleDest);
            folderPath = parent != null && Path.GetFileName(parent)
                .Equals(groupKey, StringComparison.OrdinalIgnoreCase)
                ? parent
                : sampleDest;
        }
        catch
        {
            folderPath = sampleDest;
        }

        var item = new TransferItem
        {
            Id = Guid.NewGuid(),
            Direction = TransferDirection.Receive,
            FileName = groupKey,
            FullPath = folderPath,
            PeerName = peer,
            Sequence = sequence,
            GroupKey = groupKey,
            State = TransferState.Transferring,
            BatchCount = Math.Max(1, groupCount),
            BatchIndex = groupIndex + 1,
            BatchTotalBytes = 0,
            TotalBytes = fileBytes,
            BytesTransferred = 0
        };
        AddItem(item);
        lock (_gate)
        {
            _folderUiItems[key] = item;
            _folderUiCompleted[key] = 0;
        }

        return item;
    }

    /// <summary>将对端目标目录与相对路径安全合成为本地绝对路径。</summary>
    private static string ResolveDirectDestination(string targetDirectory, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(targetDirectory))
            throw new InvalidOperationException("目标目录为空");

        var root = Path.GetFullPath(targetDirectory.Trim());
        var rel = relativePath.Replace('/', Path.DirectorySeparatorChar).Trim();
        if (string.IsNullOrWhiteSpace(rel))
            throw new InvalidOperationException("相对路径为空");

        if (Path.IsPathRooted(rel))
            throw new InvalidOperationException("不允许绝对相对路径");

        var segments = rel.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(s => s is "." or ".."))
            throw new InvalidOperationException("相对路径非法");

        var combined = Path.GetFullPath(Path.Combine(root, Path.Combine(segments)));
        var rootWithSep = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                           + Path.DirectorySeparatorChar;
        if (!combined.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(combined, root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("目标路径越界");

        return combined;
    }

    private void EnqueueChunkWrite(byte[] payload)
    {
        if (payload.Length < 24) return;
        var id = new Guid(payload.AsSpan(0, 16));
        var offset = BitConverter.ToInt64(payload, 16);
        var dataLen = payload.Length - 24;
        var data = new byte[dataLen];
        Buffer.BlockCopy(payload, 24, data, 0, dataLen);
        EnqueueDisk(new ChunkDiskJob.Write(id, offset, data));
    }

    private void EnqueueFileComplete(byte[] payload)
        => EnqueueDisk(new ChunkDiskJob.Complete(payload));

    private void EnqueueFileAbort(byte[] payload)
        => EnqueueDisk(new ChunkDiskJob.Abort(payload));

    private void EnqueueDisk(ChunkDiskJob job)
    {
        while (!_chunkDiskChannel.Writer.TryWrite(job))
        {
            if (!_chunkDiskChannel.Writer.WaitToWriteAsync().AsTask().GetAwaiter().GetResult())
                return;
        }
    }

    private async Task ChunkDiskLoopAsync()
    {
        while (true)
        {
            try
            {
                await foreach (var job in _chunkDiskChannel.Reader.ReadAllAsync().ConfigureAwait(false))
                {
                    switch (job)
                    {
                        case ChunkDiskJob.Write w:
                            WriteChunkToDisk(w.Id, w.Offset, w.Data);
                            break;
                        case ChunkDiskJob.Complete c:
                            await HandleCompleteAsync(c.Payload).ConfigureAwait(false);
                            break;
                        case ChunkDiskJob.Abort a:
                            HandleAbort(a.Payload);
                            break;
                    }
                }

                return;
            }
            catch (Exception ex)
            {
                NotifyStatus("落盘循环异常，已重新拉起: " + ex.Message);
                FailAllReceives("落盘失败");
                try { await Task.Delay(200).ConfigureAwait(false); } catch { /* ignore */ }
            }
        }
    }

    private async Task ReceiveWatchdogAsync()
    {
        while (true)
        {
            try
            {
                await Task.Delay(5000).ConfigureAwait(false);
                List<ReceiveState> stale = [];
                lock (_gate)
                {
                    foreach (var state in _receiving.Values)
                    {
                        if ((DateTime.UtcNow - state.LastChunkUtc).TotalSeconds
                            >= FileTransferLimits.ReceiveIdleSeconds)
                            stale.Add(state);
                    }
                }

                foreach (var state in stale)
                    FailReceiveInProgress(state.TransferId, state, "接收超时");
            }
            catch
            {
                // 继续巡检
            }
        }
    }

    private void OnPeerLinkChanged(string peer, bool outbound, bool inbound)
    {
        if (_connections.IsFileChannelAlive(peer))
            return;
        FailPeerTransfers(peer, "文件通道已断开");
    }

    private void FailPeerTransfers(string peer, string reason)
    {
        List<ReceiveState> receives;
        List<Guid> sendIds;
        lock (_gate)
        {
            receives = _receiving.Values
                .Where(r => string.Equals(r.PeerName, peer, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(r.Item.PeerName, peer, StringComparison.OrdinalIgnoreCase))
                .ToList();
            sendIds = _activeSends
                .Where(kv => string.Equals(kv.Value.Peer, peer, StringComparison.OrdinalIgnoreCase))
                .Select(kv => kv.Key)
                .ToList();
        }

        foreach (var state in receives)
            FailReceiveInProgress(state.TransferId, state, reason);

        foreach (var id in sendIds)
        {
            TransferItem? item = null;
            UiMarshal.Send(() => item = Items.FirstOrDefault(i => i.Id == id));
            if (item != null && item.State is TransferState.Queued or TransferState.Transferring)
            {
                item.State = TransferState.Failed;
                item.Status = reason;
            }

            if (_itemAbort.TryGetValue(id, out var cts))
            {
                try { cts.Cancel(); } catch { /* ignore */ }
            }
        }
    }

    private void FailAllReceives(string reason)
    {
        List<ReceiveState> receives;
        lock (_gate) receives = _receiving.Values.ToList();
        foreach (var state in receives)
            FailReceiveInProgress(state.TransferId, state, reason);
    }

    private void WriteChunkToDisk(Guid id, long offset, byte[] data)
    {
        ReceiveState? state;
        lock (_gate) _receiving.TryGetValue(id, out state);
        if (state == null) return;

        try
        {
            if (!TryWriteReceiveChunk(state, offset, data))
                throw new IOException($"分块无法落盘（offset {offset} / 已连续 {state.ContiguousBytes}）");

            state.LastChunkUtc = DateTime.UtcNow;
            var transferred = state.ContiguousBytes;
            if ((DateTime.UtcNow - state.LastUiUtc).TotalMilliseconds >= 80
                || transferred >= state.TotalBytes)
            {
                state.Item.BytesTransferred = transferred;
                state.LastUiUtc = DateTime.UtcNow;
            }

            if ((DateTime.UtcNow - state.LastAckUtc).TotalSeconds >= 1
                || transferred - state.LastAckBytes >= 2L * 1024 * 1024
                || transferred >= state.TotalBytes)
            {
                state.LastAckUtc = DateTime.UtcNow;
                state.LastAckBytes = transferred;
                WriteSidecar(state.SidecarPath, new FileOfferPayload
                {
                    TransferKey = state.TransferKey,
                    TotalBytes = state.TotalBytes,
                    SourceWriteUtc = state.SourceWriteUtc
                }, state.PeerName, state.DestPath, transferred);
                var ack = MessageCodec.JsonBytes(new FileControlPayload
                {
                    TransferId = id,
                    BytesWritten = transferred
                });
                _ = _connections.SendToAsync(state.PeerName, MessageType.FileProgressAck, ack);
            }
        }
        catch (Exception ex)
        {
            var reason = FormatReceiveWriteError(state.DestPath, ex);
            FailReceiveInProgress(id, state, reason);
        }
    }

    private void NotifyFileReceiveFinalized(string destPath)
    {
        if (string.IsNullOrWhiteSpace(destPath)) return;
        try { FileReceiveFinalized?.Invoke(destPath); }
        catch { /* 平台发布失败不影响传输完成 */ }
    }

    private static void FlushReceiveStreamToDisk(Stream stream)
    {
        try { stream.Flush(); } catch { /* ignore */ }
        if (stream is FileStream fs)
        {
            try { fs.Flush(flushToDisk: true); } catch { /* ignore */ }
        }
    }

    /// <summary>Android 公共下载目录里默认可能是 600，其它应用/安装器读不到会报 packageInfo is null。</summary>
    private static void TryMakeReceivedFileReadable(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return;
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite
                | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        }
        catch
        {
            /* ignore */
        }
    }

    private void FailReceiveInProgress(Guid transferId, ReceiveState state, string reason)
    {
        ReceiveState? removed;
        lock (_gate) _receiving.Remove(transferId, out removed);
        try { removed?.Stream.Dispose(); } catch { /* ignore */ }

        if (Items.Contains(state.Item))
        {
            state.Item.State = TransferState.Failed;
            state.Item.Status = reason;
        }

        NotifyStatus($"接收失败: {state.Item.FileName} — {reason}");
        CompletePullWaiter(null);
        QueueSaveHistory();

        var peer = state.Item.PeerName;
        if (string.IsNullOrWhiteSpace(peer)) return;
        try
        {
            var abort = MessageCodec.JsonBytes(new FileControlPayload
            {
                TransferId = transferId,
                Reason = reason
            });
            _ = _connections.SendToAsync(peer, MessageType.FileAbort, abort);
        }
        catch { /* ignore */ }
    }

    private async Task HandleCompleteAsync(byte[] payload)
    {
        var ctrl = MessageCodec.DecodeJson<FileControlPayload>(payload);
        if (ctrl == null) return;

        ReceiveState? state;
        lock (_gate) _receiving.Remove(ctrl.TransferId, out state);
        if (state == null) return;

        try
        {
            await state.Stream.FlushAsync().ConfigureAwait(false);
            FlushReceiveStreamToDisk(state.Stream);
            var written = state.ContiguousBytes;
            if (state.TotalBytes >= 0 && written != state.TotalBytes)
            {
                // FileComplete 可能比末尾分块先到。先把状态放回，等迟到块写完再验收。
                if (state.CompleteDeferrals < 50)
                {
                    state.CompleteDeferrals++;
                    lock (_gate) _receiving[ctrl.TransferId] = state;
                    var delayed = payload;
                    _ = Task.Run(async () =>
                    {
                        try { await Task.Delay(200).ConfigureAwait(false); }
                        catch { /* ignore */ }
                        EnqueueFileComplete(delayed);
                    });
                    return;
                }

                await state.Stream.DisposeAsync().ConfigureAwait(false);
                throw new IOException($"文件不完整（已落盘 {written} / {state.TotalBytes}）");
            }

            await state.Stream.DisposeAsync().ConfigureAwait(false);

            if (!string.Equals(state.PartPath, state.DestPath, StringComparison.OrdinalIgnoreCase))
            {
                if (File.Exists(state.DestPath))
                    File.Delete(state.DestPath);
                File.Move(state.PartPath, state.DestPath);
                try { if (File.Exists(state.SidecarPath)) File.Delete(state.SidecarPath); } catch { /* ignore */ }
            }

            if (state.TotalBytes >= 0)
            {
                var destLen = File.Exists(state.DestPath) ? new FileInfo(state.DestPath).Length : -1;
                if (destLen != state.TotalBytes)
                    throw new IOException($"文件不完整（目标 {destLen} / {state.TotalBytes}）");
            }

            if (!string.IsNullOrWhiteSpace(state.ExpectedSha256)
                && !DestMatchesOfferHash(state.DestPath, state.ExpectedSha256))
            {
                try { if (File.Exists(state.DestPath)) File.Delete(state.DestPath); } catch { /* ignore */ }
                throw new IOException("文件校验失败（内容与源文件不一致）");
            }

            TryMakeReceivedFileReadable(state.DestPath);
            NotifyFileReceiveFinalized(state.DestPath);

            var completeAck = MessageCodec.JsonBytes(new FileControlPayload { TransferId = ctrl.TransferId });
            if (!string.IsNullOrWhiteSpace(state.PeerName))
                await _connections.SendToAsync(state.PeerName, MessageType.FileCompleteAck, completeAck)
                    .ConfigureAwait(false);

            state.Item.BytesTransferred = state.Item.TotalBytes;

            if (state.IsFolderBatch)
            {
                var gKey = state.Item.FileName;
                var fk = (state.Sequence, gKey);
                int done;
                lock (_gate)
                {
                    _folderUiCompleted.TryGetValue(fk, out done);
                    done++;
                    _folderUiCompleted[fk] = done;
                }

                if (done >= state.Item.BatchCount)
                {
                    state.Item.BytesTransferred = state.Item.BatchTotalBytes > 0
                        ? state.Item.BatchTotalBytes
                        : state.Item.TotalBytes;
                    state.Item.TotalBytes = state.Item.BytesTransferred;
                    state.Item.State = TransferState.Completed;
                    lock (_gate)
                    {
                        _folderUiItems.Remove(fk);
                        _folderUiCompleted.Remove(fk);
                    }
                }
                else
                {
                    // 保持 Transferring，Status 仍为 n/N
                    state.Item.BatchIndex = Math.Min(done + 1, state.Item.BatchCount);
                }
            }
            else
            {
                state.Item.State = TransferState.Completed;
            }

            bool ready;
            List<string> files;
            lock (_gate)
            {
                if (!_batches.TryGetValue(state.Sequence, out var batch))
                {
                    batch = new BatchReceive(state.Sequence, 1);
                    _batches[state.Sequence] = batch;
                }

                batch.CompletedPaths.Add(state.DestPath);
                ready = batch.CompletedPaths.Count >= batch.ExpectedCount
                        && !_receiving.Values.Any(r => r.Sequence == state.Sequence);
                files = ready ? batch.CompletedPaths.ToList() : [];
                if (ready)
                {
                    _batches.Remove(state.Sequence);
                    // 清理本序列残留的文件夹 UI 索引
                    var stale = _folderUiItems.Keys.Where(k => k.Seq == state.Sequence).ToList();
                    foreach (var k in stale)
                    {
                        _folderUiItems.Remove(k);
                        _folderUiCompleted.Remove(k);
                    }
                }
            }

            QueueSaveHistory();

            if (ready)
            {
                if (state.IsDirect)
                    NotifyStatus($"直接传输完成（{files.Count} 个文件）");
                else
                    FinishPulledBatch(state.Sequence, files);
            }

            NotifyStatus(state.IsFolderBatch
                ? $"已接收: {state.Item.FileName}（文件）"
                : $"已接收: {state.Item.FileName}");
        }
        catch (Exception ex)
        {
            var reason = FormatReceiveWriteError(state.DestPath, ex);
            try { await state.Stream.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
            if (Items.Contains(state.Item))
            {
                state.Item.State = TransferState.Failed;
                state.Item.Status = reason;
            }

            NotifyStatus($"接收失败: {state.Item.FileName} — {reason}");
            CompletePullWaiter(null);
            QueueSaveHistory();
            var peer = state.Item.PeerName;
            if (!string.IsNullOrWhiteSpace(peer))
            {
                try
                {
                    var abort = MessageCodec.JsonBytes(new FileControlPayload
                    {
                        TransferId = ctrl.TransferId,
                        Reason = reason
                    });
                    await _connections.SendToAsync(peer, MessageType.FileAbort, abort).ConfigureAwait(false);
                }
                catch { /* ignore */ }
            }
        }
    }

    private void HandleAbort(byte[] payload)
    {
        var ctrl = MessageCodec.DecodeJson<FileControlPayload>(payload);
        if (ctrl == null) return;

        var reason = string.IsNullOrWhiteSpace(ctrl.Reason) ? "对端中止" : ctrl.Reason.Trim();
        // 发送端若还在等 Accept，先唤醒并带上失败原因
        CompleteAcceptWaiter(ctrl.TransferId, reason);
        CompleteAckWaiter(ctrl.TransferId, reason);

        // 对端中止时，若本机正在发送同一 TransferId，取消发送循环并标失败
        List<(Guid ItemId, CancellationTokenSource Cts)> cancelSends = [];
        lock (_gate)
        {
            foreach (var kv in _activeSends)
            {
                if (kv.Value.TransferId != ctrl.TransferId) continue;
                if (_itemAbort.TryGetValue(kv.Key, out var cts))
                    cancelSends.Add((kv.Key, cts));
            }
        }

        foreach (var (itemId, cts) in cancelSends)
        {
            TransferItem? sendItem = null;
            UiMarshal.Send(() => sendItem = Items.FirstOrDefault(i => i.Id == itemId));
            if (sendItem != null
                && sendItem.State is TransferState.Queued or TransferState.Transferring)
            {
                sendItem.State = TransferState.Failed;
                sendItem.Status = reason;
                NotifyStatus($"发送失败: {sendItem.FileName} — {reason}");
            }

            try { cts.Cancel(); } catch { /* ignore */ }
        }

        ReceiveState? state;
        lock (_gate) _receiving.Remove(ctrl.TransferId, out state);
        if (state == null)
        {
            if (cancelSends.Count > 0)
                QueueSaveHistory();
            return;
        }

        try { state.Stream.Dispose(); } catch { /* ignore */ }
        try
        {
            if (File.Exists(state.PartPath)) File.Delete(state.PartPath);
            if (File.Exists(state.SidecarPath)) File.Delete(state.SidecarPath);
            if (File.Exists(state.DestPath)) File.Delete(state.DestPath);
        }
        catch { /* ignore */ }
        // 本地已点删除移出列表时不再改状态
        if (Items.Contains(state.Item))
        {
            state.Item.State = TransferState.Failed;
            state.Item.Status = reason;
            NotifyStatus($"接收失败: {state.Item.FileName} — {reason}");
        }

        CompletePullWaiter(null);
        QueueSaveHistory();
    }

    private void HandleClipboardText(byte[] payload)
    {
        var p = MessageCodec.DecodeJson<ClipboardTextPayload>(payload);
        if (p == null || !_settings.ShareClipboard) return;
        if (p.Sequence <= _lastAppliedRemoteSequence) return;
        _lastAppliedRemoteSequence = p.Sequence;

        UiMarshal.Post(() =>
        {
            try { _clipboard.ApplyText(p.Text); }
            catch { /* ignore */ }
        });
    }

    private void FinishPulledBatch(long sequence, List<string> inboxFiles)
    {
        inboxFiles = inboxFiles.Where(File.Exists).ToList();
        if (inboxFiles.Count == 0)
        {
            CompletePullWaiter(null);
            return;
        }

        if (sequence > _lastAppliedRemoteSequence)
            _lastAppliedRemoteSequence = sequence;

        lock (_gate)
        {
            if (_remotePending?.Sequence == sequence)
                _remotePending = null;
        }

        // 粘贴用原名路径，触发资源管理器覆盖/重命名对话框
        var pastePaths = PreparePastePaths(inboxFiles);
        lock (_gate)
        {
            _lastPasteReadyPaths = pastePaths.Count > 0 ? pastePaths.ToArray() : null;
            // _lastPasteEntries 由 PreparePastePaths 写入
        }
        NotifyStatus($"文件接收完成（{pastePaths.Count} 个）");
        // 先放行粘贴等待，再迁路径并删 Inbox/seq_*（避免 UI 阻塞时 Send 死锁）
        CompletePullWaiter(pastePaths.Count > 0 ? pastePaths : null);
        TryConsumeInboxSeqAfterPaste(sequence, pastePaths);
    }

    /// <summary>
    /// 将收件箱缓存映射为原相对路径结构，供 CF_HDROP 粘贴（含文件夹）。
    /// 若已 <see cref="SetPasteMergeRoots"/>，则直接写入占位路径（文件夹内容填满后再粘贴）。
    /// </summary>
    private List<string> PreparePastePaths(IReadOnlyList<string> inboxPaths)
    {
        try
        {
            Directory.CreateDirectory(_pasteDir);

            string[]? mergeRoots;
            lock (_gate) mergeRoots = _pasteMergeRoots;

            var rootByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string batchDir;
            if (mergeRoots is { Length: > 0 })
            {
                foreach (var r in mergeRoots)
                {
                    var name = Path.GetFileName(
                        r.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    if (!string.IsNullOrEmpty(name))
                        rootByName[name] = r;
                }

                batchDir = Path.GetDirectoryName(mergeRoots[0]) ?? _pasteDir;
            }
            else
            {
                batchDir = Path.Combine(_pasteDir, Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(batchDir);
            }

            var topLevels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pasteEntries = new List<ClipboardPasteEntry>();
            var dirEntries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void NoteDir(string relDir, string fullDir)
            {
                var key = relDir.Replace('/', '\\').TrimEnd('\\');
                if (string.IsNullOrEmpty(key) || !dirEntries.Add(key)) return;
                pasteEntries.Add(new ClipboardPasteEntry(key, fullDir, isDirectory: true, size: 0));
            }

            foreach (var inboxPath in inboxPaths)
            {
                if (!File.Exists(inboxPath)) continue;

                var relative = ResolveRelativePasteName(inboxPath);
                // 接收端不保留目录占位哨兵文件
                if (relative.EndsWith("/.flyscreen_dir", StringComparison.OrdinalIgnoreCase)
                    || relative.Equals(".flyscreen_dir", StringComparison.OrdinalIgnoreCase)
                    || relative.EndsWith("\\.flyscreen_dir", StringComparison.OrdinalIgnoreCase))
                {
                    var dirRel = relative.Replace('\\', '/');
                    var slash = dirRel.LastIndexOf('/');
                    var folderName = slash > 0 ? dirRel[..slash] : "";
                    if (!string.IsNullOrEmpty(folderName)
                        && rootByName.TryGetValue(folderName.Split('/')[0], out var folderRoot))
                    {
                        var segs = folderName.Split('/');
                        var dirPath = segs.Length == 1
                            ? folderRoot
                            : Path.Combine(folderRoot, Path.Combine(segs.Skip(1).ToArray()));
                        Directory.CreateDirectory(dirPath);
                        topLevels.Add(folderRoot);
                        NoteAncestorDirs(segs, folderRoot, isMergeRoot: true);
                    }
                    else if (!string.IsNullOrEmpty(folderName))
                    {
                        var segs = folderName.Split('/');
                        var dirPath = Path.Combine(batchDir, Path.Combine(segs));
                        Directory.CreateDirectory(dirPath);
                        topLevels.Add(Path.Combine(batchDir, segs[0]));
                        NoteAncestorDirs(segs, batchDir, isMergeRoot: false);
                    }

                    continue;
                }

                var segments = relative.Replace('/', Path.DirectorySeparatorChar)
                    .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                        StringSplitOptions.RemoveEmptyEntries);
                if (segments.Length == 0 || segments.Any(s => s is "." or ".."))
                    continue;

                string dest;
                string top;
                if (rootByName.TryGetValue(segments[0], out var root))
                {
                    top = root;
                    dest = segments.Length == 1
                        ? root
                        : Path.Combine(root, Path.Combine(segments.Skip(1).ToArray()));
                    // 虚拟剪贴板需要中间目录条目，否则 Explorer 会丢层级
                    if (segments.Length > 1)
                        NoteAncestorDirs(segments[..^1], root, isMergeRoot: true);
                }
                else
                {
                    top = Path.Combine(batchDir, segments[0]);
                    dest = Path.Combine(batchDir, Path.Combine(segments));
                    // 仅登记祖先目录；单文件本身不是目录
                    if (segments.Length > 1)
                        NoteAncestorDirs(segments[..^1], batchDir, isMergeRoot: false);
                }

                var parent = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(parent))
                    Directory.CreateDirectory(parent);
                if (!TryLinkOrCopy(inboxPath, dest, out var writeError))
                {
                    var reason = writeError ?? $"写入粘贴文件失败: {relative}";
                    NotifyStatus(reason);
                    MarkReceiveItemFailedByPath(inboxPath, reason);
                    continue;
                }

                RelocateTransferItemPath(inboxPath, dest);
                topLevels.Add(top);

                var relWin = string.Join("\\", segments);
                long size = 0;
                try { size = new FileInfo(dest).Length; } catch { /* ignore */ }
                pasteEntries.Add(new ClipboardPasteEntry(relWin, dest, isDirectory: false, size));
            }

            // 局部：为 FileGroupDescriptor 登记目录祖先（保留文件夹层级）
            void NoteAncestorDirs(string[] dirSegments, string basePath, bool isMergeRoot)
            {
                if (dirSegments.Length == 0) return;
                for (var i = 1; i <= dirSegments.Length; i++)
                {
                    var segs = dirSegments.Take(i).ToArray();
                    var rel = string.Join("\\", segs);
                    string full;
                    if (isMergeRoot)
                    {
                        full = segs.Length == 1
                            ? basePath
                            : Path.Combine(basePath, Path.Combine(segs.Skip(1).ToArray()));
                    }
                    else
                    {
                        full = Path.Combine(basePath, Path.Combine(segs));
                    }

                    try { Directory.CreateDirectory(full); } catch { /* ignore */ }
                    NoteDir(rel, full);
                }
            }

            List<string> result;
            if (mergeRoots is { Length: > 0 })
                result = mergeRoots.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
            else
                result = topLevels.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();

            lock (_gate)
                _lastPasteEntries = pasteEntries.Count > 0 ? pasteEntries.ToArray() : null;

            if (result.Count == 0)
                NotifyStatus("准备粘贴路径为空（内容可能未写入）");

            return result;
        }
        catch (Exception ex)
        {
            NotifyStatus("准备粘贴文件失败: " + ex.Message);
            return inboxPaths.Where(File.Exists).ToList();
        }
        finally
        {
            lock (_gate) _pasteMergeRoots = null;
        }
    }

    /// <summary>粘贴就绪后把列表项路径改到实际可打开的文件（PasteStaging）。</summary>
    private void RelocateTransferItemPath(string fromPath, string toPath)
    {
        if (string.IsNullOrWhiteSpace(fromPath) || string.IsNullOrWhiteSpace(toPath)) return;
        if (string.Equals(fromPath, toPath, StringComparison.OrdinalIgnoreCase)) return;

        UiMarshal.Post(() =>
        {
            var item = Items.FirstOrDefault(i =>
                string.Equals(i.FullPath, fromPath, StringComparison.OrdinalIgnoreCase));
            if (item == null) return;
            item.FullPath = toPath;
            QueueSaveHistory();
        });
    }

    /// <summary>
    /// 从收件箱绝对路径还原相对路径（含文件夹层级）。
    /// 文件夹批量时列表项 FileName 只有根名，不可用来还原子路径。
    /// </summary>
    private string ResolveRelativePasteName(string inboxPath)
    {
        try
        {
            var full = Path.GetFullPath(inboxPath);
            var inboxRoot = Path.GetFullPath(_inboxDir)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (full.StartsWith(inboxRoot, StringComparison.OrdinalIgnoreCase))
            {
                var rest = full[inboxRoot.Length..]
                    .Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
                var parts = rest.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
                // Inbox/seq_{n}/Folder/sub/file.txt → Folder/sub/file.txt
                if (parts.Length >= 2
                    && parts[0].StartsWith("seq_", StringComparison.OrdinalIgnoreCase))
                    return string.Join('/', parts.Skip(1));
                if (parts.Length >= 1)
                    return string.Join('/', parts);
            }
        }
        catch { /* ignore */ }

        // 单文件：列表项 FileName 可能带相对路径
        try
        {
            var snapshot = Items.ToArray();
            var item = snapshot.FirstOrDefault(i =>
                string.Equals(i.FullPath, inboxPath, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(item?.FileName)
                && (item.FileName.Contains('/') || item.FileName.Contains('\\')))
                return item.FileName.Replace('\\', '/');
            // 仅当不是文件夹批量行时，才用 FileName 作为单文件名
            if (!string.IsNullOrWhiteSpace(item?.FileName) && !item.IsFolderBatch)
                return item.FileName.Replace('\\', '/');
        }
        catch { /* ignore */ }

        var name = Path.GetFileName(inboxPath);
        var m = InboxNameRegex.Match(name);
        return m.Success ? m.Groups["name"].Value : name;
    }

    private static string MakeUniqueFileName(string fileName, HashSet<string> used)
    {
        if (used.Add(fileName)) return fileName;
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (var i = 2; i < 1000; i++)
        {
            var candidate = $"{stem} ({i}){ext}";
            if (used.Add(candidate)) return candidate;
        }
        return $"{stem}_{Guid.NewGuid():N}{ext}";
    }

    private static bool TryLinkOrCopy(string source, string dest, out string? error)
    {
        Exception? last = null;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (Directory.Exists(dest))
                {
                    error = $"目标路径是文件夹，无法写入文件「{Path.GetFileName(dest)}」。";
                    return false;
                }

                if (File.Exists(dest))
                    File.Delete(dest);

                File.Copy(source, dest, overwrite: true);
                if (!File.Exists(dest))
                {
                    error = $"无法写入「{Path.GetFileName(dest)}」。";
                    return false;
                }

                var srcLen = new FileInfo(source).Length;
                var dstLen = new FileInfo(dest).Length;
                if (srcLen == dstLen)
                {
                    error = null;
                    return true;
                }

                last = new IOException("复制后大小不一致");
            }
            catch (Exception ex)
            {
                last = ex;
                // 剪贴板占用占位文件时短暂重试；真占用则多试几次仍失败
                Thread.Sleep(40 + attempt * 30);
            }
        }

        error = last == null
            ? $"无法写入「{Path.GetFileName(dest)}」。"
            : FormatReceiveWriteError(dest, last);
        return false;
    }

    private void MarkReceiveItemFailedByPath(string inboxOrDestPath, string reason)
    {
        TransferItem? hit = null;
        UiMarshal.Send(() =>
        {
            hit = Items.FirstOrDefault(i =>
                i.Direction == TransferDirection.Receive
                && i.State is TransferState.Completed or TransferState.Transferring
                && string.Equals(i.FullPath, inboxOrDestPath, StringComparison.OrdinalIgnoreCase));
            if (hit == null)
            {
                var name = Path.GetFileName(inboxOrDestPath);
                hit = Items.FirstOrDefault(i =>
                    i.Direction == TransferDirection.Receive
                    && i.State is TransferState.Completed or TransferState.Transferring
                    && (string.Equals(i.FileName, name, StringComparison.OrdinalIgnoreCase)
                        || i.FileName.EndsWith("/" + name, StringComparison.OrdinalIgnoreCase)
                        || i.FileName.EndsWith("\\" + name, StringComparison.OrdinalIgnoreCase)));
            }

            if (hit == null) return;
            hit.State = TransferState.Failed;
            hit.Status = reason;
        });
        if (hit != null)
            QueueSaveHistory();
    }

    public async Task BroadcastTextAsync(string text)
    {
        if (!_settings.ShareClipboard || string.IsNullOrEmpty(text)) return;
        var seq = NextSequence();
        var payload = MessageCodec.JsonBytes(new ClipboardTextPayload { Text = text, Sequence = seq });
        await _connections.BroadcastAsync(MessageType.ClipboardText, payload).ConfigureAwait(false);
    }

    /// <summary>
    /// 清除已完成/失败/取消记录（仅本机，不同步对端）。
    /// <paramref name="deleteReceiveFiles"/> 为 true 时删除本机接收文件；发送项永不删源文件。
    /// </summary>
    public void ClearCompleted(bool deleteReceiveFiles = true)
    {
        List<TransferItem> done = [];
        UiMarshal.Send(() =>
        {
            done = Items
                .Where(i => i.State is TransferState.Completed or TransferState.Cancelled or TransferState.Failed)
                .ToList();
        });

        var removedReceiveCache = 0;
        foreach (var item in done)
        {
            var delFiles = deleteReceiveFiles && item.Direction == TransferDirection.Receive;
            if (delFiles && TryDeleteReceiveCache(item))
                removedReceiveCache++;
            UiMarshal.Send(() => Items.Remove(item));
        }

        if (deleteReceiveFiles)
        {
            CleanupPasteDir();
            CleanupInboxSeqDirs(onlyUnreferenced: false);
        }
        else
        {
            // 保留成品文件时仍回收已无引用的拉取缓存
            CleanupInboxSeqDirs(onlyUnreferenced: true);
        }

        SaveHistoryNow();
        NotifyStatus(removedReceiveCache > 0
            ? $"已清除记录，并删除 {removedReceiveCache} 个接收文件"
            : "已清除记录（未删除本地接收文件 / 发送项未改动源文件）");
    }

    /// <summary>
    /// 删除单条记录。传输中会中断并同步对端删除；已完成仅删本机记录（可选删接收文件），不同步对端。
    /// </summary>
    public void RemoveItem(TransferItem item, bool deleteCache = true)
    {
        var active = item.State is TransferState.Queued or TransferState.Transferring;
        // 仅传输中同步对端；已完成各自删自己的记录
        RemoveItemCore(item, deleteCache, notifyPeer: active, statusPrefix: null);
    }

    private void RemoveItemCore(
        TransferItem item,
        bool deleteCache,
        bool notifyPeer,
        string? statusPrefix)
    {
        var wasActive = item.State is TransferState.Queued or TransferState.Transferring;
        if (notifyPeer && wasActive)
            NotifyPeerRemove(item);

        if (wasActive)
            AbortItemTransfers(item);

        var deletedCache = false;
        UiMarshal.Send(() =>
        {
            if (deleteCache)
                deletedCache = TryDeleteReceiveCache(item);
            Items.Remove(item);
        });
        SaveHistoryNow();

        var name = item.FileName;
        var prefix = string.IsNullOrEmpty(statusPrefix) ? "" : statusPrefix;
        if (wasActive)
            NotifyStatus(deletedCache
                ? $"{prefix}已中断传输并删除接收文件: {name}"
                : $"{prefix}已中断传输并删除记录: {name}");
        else
            NotifyStatus(deletedCache
                ? $"{prefix}已删除记录及接收文件: {name}"
                : $"{prefix}已删除记录: {name}");
    }

    private void NotifyPeerRemove(TransferItem item)
    {
        if (string.IsNullOrWhiteSpace(item.PeerName)) return;
        try
        {
            var groupKey = item.GroupKey;
            if (string.IsNullOrWhiteSpace(groupKey) && item.IsFolderBatch)
                groupKey = item.FileName;

            var payload = MessageCodec.JsonBytes(new FileTransferRemovePayload
            {
                Sequence = item.Sequence,
                GroupKey = groupKey,
                TransferId = item.IsFolderBatch || !string.IsNullOrWhiteSpace(groupKey)
                    ? Guid.Empty
                    : item.Id,
                FileName = item.FileName
            });
            _ = _connections.SendToAsync(item.PeerName, MessageType.FileTransferRemove, payload);
        }
        catch { /* ignore */ }
    }

    /// <summary>
    /// 对端在「传输中」删除：本机同步中断并删记录/未完成文件。
    /// 已完成项忽略（完成态不同步删除）。
    /// </summary>
    private void HandleTransferRemove(string peer, byte[] payload)
    {
        var p = MessageCodec.DecodeJson<FileTransferRemovePayload>(payload);
        if (p == null) return;

        TransferItem? item = null;
        UiMarshal.Send(() => item = FindLinkedTransferItem(peer, p));
        if (item != null)
        {
            // 仅同步删除仍在传输中的项
            if (item.State is not (TransferState.Queued or TransferState.Transferring))
                return;

            RemoveItemCore(item, deleteCache: true, notifyPeer: false, statusPrefix: "对端同步：");
            return;
        }

        // 列表项已不在，仍清理进行中的接收落盘
        CleanupOrphanReceivesForRemove(peer, p);
    }

    private TransferItem? FindLinkedTransferItem(string peer, FileTransferRemovePayload p)
    {
        bool PeerMatch(TransferItem i) =>
            string.Equals(i.PeerName, peer, StringComparison.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(p.GroupKey))
        {
            var hit = Items.FirstOrDefault(i =>
                PeerMatch(i)
                && (p.Sequence == 0 || i.Sequence == p.Sequence)
                && (string.Equals(i.GroupKey, p.GroupKey, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(i.FileName, p.GroupKey, StringComparison.OrdinalIgnoreCase)));
            if (hit != null) return hit;
        }

        if (p.TransferId != Guid.Empty)
        {
            var byId = Items.FirstOrDefault(i => PeerMatch(i) && i.Id == p.TransferId);
            if (byId != null) return byId;
        }

        if (p.Sequence != 0 && !string.IsNullOrWhiteSpace(p.FileName))
        {
            return Items.FirstOrDefault(i =>
                PeerMatch(i)
                && i.Sequence == p.Sequence
                && string.Equals(i.FileName, p.FileName, StringComparison.OrdinalIgnoreCase));
        }

        return null;
    }

    private void CleanupOrphanReceivesForRemove(string peer, FileTransferRemovePayload p)
    {
        List<ReceiveState> receives;
        lock (_gate)
        {
            receives = _receiving.Values
                .Where(r => string.Equals(r.Item.PeerName, peer, StringComparison.OrdinalIgnoreCase)
                    && (p.Sequence == 0 || r.Sequence == p.Sequence)
                    && (string.IsNullOrWhiteSpace(p.GroupKey)
                        || string.Equals(r.Item.GroupKey ?? r.Item.FileName, p.GroupKey,
                            StringComparison.OrdinalIgnoreCase)
                        || r.TransferId == p.TransferId))
                .ToList();
            foreach (var r in receives)
                _receiving.Remove(r.TransferId);
        }

        foreach (var state in receives)
        {
            try { state.Stream.Dispose(); } catch { /* ignore */ }
            try
            {
                if (File.Exists(state.PartPath))
                    File.Delete(state.PartPath);
                if (File.Exists(state.SidecarPath))
                    File.Delete(state.SidecarPath);
                if (File.Exists(state.DestPath))
                    File.Delete(state.DestPath);
            }
            catch { /* ignore */ }
        }

        if (receives.Count > 0)
            CompletePullWaiter(null);
    }

    /// <summary>仅删除接收方向的已收文件/文件夹；发送路径一律不动。</summary>
    private bool TryDeleteReceiveCache(TransferItem item)
    {
        // 传出历史：FullPath 是用户本机源文件，禁止删除
        if (item.Direction != TransferDirection.Receive)
            return false;
        if (string.IsNullOrWhiteSpace(item.FullPath))
            return false;

        string full;
        try
        {
            full = Path.GetFullPath(item.FullPath);
        }
        catch
        {
            return false;
        }

        // 拒绝盘符根等危险路径
        try
        {
            var root = Path.GetPathRoot(full);
            if (!string.IsNullOrEmpty(root)
                && string.Equals(
                    full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase))
                return false;
        }
        catch
        {
            return false;
        }

        try
        {
            if (Directory.Exists(full))
            {
                Directory.Delete(full, recursive: true);
                return true;
            }

            if (File.Exists(full))
            {
                File.Delete(full);
                return true;
            }
        }
        catch
        {
            return false;
        }

        return false;
    }

    private void CleanupPasteDir()
    {
        try
        {
            if (Directory.Exists(_pasteDir))
                Directory.Delete(_pasteDir, recursive: true);
        }
        catch { /* ignore */ }
    }

    /// <summary>
    /// 粘贴路径已就绪后：把仍指向 Inbox/seq_N 的列表项迁到 PasteStaging，再删除该批拉取缓存。
    /// </summary>
    private void TryConsumeInboxSeqAfterPaste(long sequence, IReadOnlyList<string> pastePaths)
    {
        if (sequence <= 0 || pastePaths.Count == 0) return;

        string seqDir;
        try { seqDir = Path.GetFullPath(Path.Combine(_inboxDir, $"seq_{sequence}")); }
        catch { return; }

        if (!Directory.Exists(seqDir)) return;

        // 粘贴仍落在 seq 内（Prepare 失败回退）→ 不能删
        if (pastePaths.Any(p => IsUnderDirectory(p, seqDir))) return;
        if (pastePaths.All(p => IsUnderDirectory(p, _inboxDir))) return;

        RelocateItemsUnderDirectory(seqDir, pastePaths);
        TryDeleteDirectory(seqDir);
    }

    /// <summary>把 FullPath 仍在 <paramref name="seqDir"/> 下的列表项改到粘贴成品路径。</summary>
    private void RelocateItemsUnderDirectory(string seqDir, IReadOnlyList<string> pasteTops)
    {
        string seqRoot;
        try
        {
            seqRoot = Path.GetFullPath(seqDir)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
        }
        catch
        {
            return;
        }

        UiMarshal.Send(() =>
        {
            var changed = false;
            foreach (var item in Items)
            {
                if (item.Direction != TransferDirection.Receive) continue;
                if (string.IsNullOrWhiteSpace(item.FullPath)) continue;
                string full;
                try { full = Path.GetFullPath(item.FullPath); }
                catch { continue; }
                if (!full.StartsWith(seqRoot, StringComparison.OrdinalIgnoreCase)) continue;

                var rel = full[seqRoot.Length..]
                    .Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
                var dest = MapSeqRelativeToPaste(rel, pasteTops);
                if (string.IsNullOrWhiteSpace(dest)) continue;
                if (string.Equals(item.FullPath, dest, StringComparison.OrdinalIgnoreCase)) continue;
                item.FullPath = dest;
                changed = true;
            }

            if (changed)
                QueueSaveHistory();
        });
    }

    /// <summary>seq 内相对路径 → PasteStaging 顶层或合并根下的对应路径。</summary>
    private static string? MapSeqRelativeToPaste(string relativeUnderSeq, IReadOnlyList<string> pasteTops)
    {
        if (string.IsNullOrWhiteSpace(relativeUnderSeq) || pasteTops.Count == 0)
            return null;

        var segments = relativeUnderSeq.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0) return null;

        var topName = segments[0];
        foreach (var top in pasteTops)
        {
            if (string.IsNullOrWhiteSpace(top)) continue;
            string topFull;
            try { topFull = Path.GetFullPath(top); }
            catch { continue; }

            var name = Path.GetFileName(
                topFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (!string.Equals(name, topName, StringComparison.OrdinalIgnoreCase))
                continue;

            if (segments.Length == 1)
                return topFull;

            try
            {
                return Path.GetFullPath(Path.Combine(topFull, Path.Combine(segments.Skip(1).ToArray())));
            }
            catch
            {
                return null;
            }
        }

        // 单文件顶层：pasteTops 可能是 PasteStaging/guid/file.txt，相对路径也是 file.txt
        if (segments.Length == 1)
        {
            foreach (var top in pasteTops)
            {
                try
                {
                    var topFull = Path.GetFullPath(top);
                    if (string.Equals(Path.GetFileName(topFull), topName, StringComparison.OrdinalIgnoreCase))
                        return topFull;
                }
                catch { /* ignore */ }
            }
        }

        return null;
    }

    /// <summary>
    /// 清理 Inbox/seq_*。
    /// <paramref name="onlyUnreferenced"/> 为 true 时只删当前列表未引用的目录（保留接收文件时的扫尾）。
    /// </summary>
    private void CleanupInboxSeqDirs(bool onlyUnreferenced)
    {
        try
        {
            if (!Directory.Exists(_inboxDir)) return;
            HashSet<string>? referenced = null;
            if (onlyUnreferenced)
            {
                referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                UiMarshal.Send(() =>
                {
                    foreach (var item in Items)
                    {
                        if (string.IsNullOrWhiteSpace(item.FullPath)) continue;
                        var seq = TryGetSeqDirOfPath(item.FullPath);
                        if (seq != null)
                            referenced.Add(seq);
                    }
                });
            }

            foreach (var dir in Directory.EnumerateDirectories(_inboxDir, "seq_*"))
            {
                string full;
                try { full = Path.GetFullPath(dir); }
                catch { continue; }

                if (onlyUnreferenced && referenced != null && referenced.Contains(full))
                    continue;

                // 传输中仍写入该目录时不要删
                if (IsSeqDirActivelyReceiving(full))
                    continue;

                TryDeleteDirectory(full);
            }
        }
        catch
        {
            // 扫尾失败不影响主流程
        }
    }

    private bool IsSeqDirActivelyReceiving(string seqDir)
    {
        lock (_gate)
        {
            return _receiving.Values.Any(r =>
                !r.IsDirect
                && IsUnderDirectory(r.DestPath, seqDir));
        }
    }

    private string? TryGetSeqDirOfPath(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var inboxRoot = Path.GetFullPath(_inboxDir)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (!full.StartsWith(inboxRoot, StringComparison.OrdinalIgnoreCase))
                return null;
            var rest = full[inboxRoot.Length..];
            var first = rest.Split(
                [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (first == null || !first.StartsWith("seq_", StringComparison.OrdinalIgnoreCase))
                return null;
            return Path.GetFullPath(Path.Combine(_inboxDir, first));
        }
        catch
        {
            return null;
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // 文件占用时留给下次扫尾
        }
    }

    private void AddItem(TransferItem item)
    {
        // 必须 Post：若用 Send，在 UI 线程阻塞等待拉取时会死锁，拖死 Explorer
        UiMarshal.Post(() =>
        {
            var existing = Items.FirstOrDefault(x => x.Id == item.Id);
            if (existing != null)
            {
                existing.Direction = item.Direction;
                existing.FileName = item.FileName;
                existing.FullPath = item.FullPath;
                existing.TotalBytes = item.TotalBytes;
                existing.PeerName = item.PeerName;
                existing.State = item.State;
                existing.BytesTransferred = item.BytesTransferred;
                return;
            }
            Items.Insert(0, item);
        });
        QueueSaveHistory();
    }

    private void LoadHistory()
    {
        try
        {
            if (!File.Exists(_historyPath)) return;
            var json = File.ReadAllText(_historyPath);
            var entries = JsonSerializer.Deserialize<List<TransferHistoryDto>>(json, HistoryJson);
            if (entries == null || entries.Count == 0) return;

            foreach (var e in entries
                         .OrderByDescending(x => x.CreatedAt)
                         .Take(200))
            {
                var item = new TransferItem
                {
                    Id = e.Id == Guid.Empty ? Guid.NewGuid() : e.Id,
                    Direction = e.Direction,
                    FileName = e.FileName ?? "",
                    FullPath = e.FullPath ?? "",
                    TotalBytes = e.TotalBytes,
                    PeerName = e.PeerName ?? "",
                    Sequence = e.Sequence,
                    GroupKey = e.GroupKey,
                    CreatedAt = e.CreatedAt == default ? DateTime.Now : e.CreatedAt,
                    State = e.State,
                    BatchCount = e.BatchCount,
                    BytesTransferred = e.State == TransferState.Completed ? e.TotalBytes : 0
                };

                if (item.Direction == TransferDirection.Receive
                    && item.State == TransferState.Completed
                    && !string.IsNullOrEmpty(item.FullPath)
                    && !File.Exists(item.FullPath))
                {
                    item.Status = "缓存已清除";
                }

                Items.Add(item);
            }

            AppLog.Info($"传输历史：已恢复 {Items.Count} 条 ← {_historyPath}");
        }
        catch (Exception ex)
        {
            AppLog.Warn($"传输历史读取失败（{_historyPath}）：{ex.Message}");
        }
    }

    private void QueueSaveHistory()
    {
        if (Interlocked.Exchange(ref _historySaveQueued, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(400).ConfigureAwait(false);
                SaveHistoryNow();
            }
            finally
            {
                Interlocked.Exchange(ref _historySaveQueued, 0);
            }
        });
    }

    private void SaveHistoryNow()
    {
        try
        {
            List<TransferHistoryDto> snapshot = [];
            UiMarshal.Send(() =>
            {
                snapshot = Items
                    .Where(i => i.State is TransferState.Completed or TransferState.Failed or TransferState.Cancelled
                        or TransferState.Transferring or TransferState.Queued)
                    .Take(200)
                    .Select(i => new TransferHistoryDto
                    {
                        Id = i.Id,
                        Direction = i.Direction,
                        FileName = i.FileName,
                        FullPath = i.FullPath,
                        TotalBytes = i.TotalBytes,
                        PeerName = i.PeerName,
                        Sequence = i.Sequence,
                        GroupKey = i.GroupKey,
                        BatchCount = i.BatchCount,
                        CreatedAt = i.CreatedAt,
                        State = i.State is TransferState.Transferring or TransferState.Queued
                            ? TransferState.Failed
                            : i.State
                    })
                    .ToList();
            });

            var dir = Path.GetDirectoryName(_historyPath)!;
            Directory.CreateDirectory(dir);
            File.WriteAllText(_historyPath, JsonSerializer.Serialize(snapshot, HistoryJson));
        }
        catch { /* ignore */ }
    }

    private static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "file.bin" : name;
    }

    private abstract record ChunkDiskJob
    {
        public sealed record Write(Guid Id, long Offset, byte[] Data) : ChunkDiskJob;
        public sealed record Complete(byte[] Payload) : ChunkDiskJob;
        public sealed record Abort(byte[] Payload) : ChunkDiskJob;
    }

    private sealed class TransferHistoryDto
    {
        public Guid Id { get; set; }
        public TransferDirection Direction { get; set; }
        public string? FileName { get; set; }
        public string? FullPath { get; set; }
        public long TotalBytes { get; set; }
        public string? PeerName { get; set; }
        public long Sequence { get; set; }
        public string? GroupKey { get; set; }
        public int BatchCount { get; set; }
        public DateTime CreatedAt { get; set; }
        public TransferState State { get; set; }
    }

    private sealed class LocalPendingFile(string fullPath, string fileName, long totalBytes, bool isDirectory)
    {
        public string FullPath { get; } = fullPath;
        public string FileName { get; } = fileName;
        public long TotalBytes { get; } = totalBytes;
        public bool IsDirectory { get; } = isDirectory;
    }

    private sealed class LocalPendingOffer(long sequence, List<LocalPendingFile> files)
    {
        public long Sequence { get; } = sequence;
        public List<LocalPendingFile> Files { get; } = files;
    }

    private sealed class RemotePendingOffer(long sequence, string sourceMachine, List<ClipboardFileAnnounceItem> files)
    {
        public long Sequence { get; } = sequence;
        public string SourceMachine { get; } = sourceMachine;
        public List<ClipboardFileAnnounceItem> Files { get; } = files;
    }

    private sealed class RemoteInlinePending(
        long sequence,
        string sourceMachine,
        long totalBytes,
        string summary,
        bool legacyPngOnly)
    {
        public long Sequence { get; } = sequence;
        public string SourceMachine { get; } = sourceMachine;
        public long TotalBytes { get; } = totalBytes;
        public string Summary { get; } = summary;
        public bool LegacyPngOnly { get; } = legacyPngOnly;
    }

    private sealed class InlineReceiveBuffer(long totalBytes)
    {
        public byte[] Data { get; } = new byte[totalBytes];
        public long Received { get; set; }
    }

    private sealed class ReceiveState(
        Guid transferId,
        TransferItem item,
        FileStream stream,
        long sequence,
        bool isDirect,
        string destPath,
        bool isFolderBatch,
        string partPath,
        string sidecarPath,
        string peerName,
        long totalBytes,
        string transferKey,
        long sourceWriteUtc,
        string? expectedSha256)
    {
        public Guid TransferId { get; } = transferId;
        public TransferItem Item { get; } = item;
        public FileStream Stream { get; } = stream;
        public long Sequence { get; } = sequence;
        public bool IsDirect { get; } = isDirect;
        public string DestPath { get; } = destPath;
        public bool IsFolderBatch { get; } = isFolderBatch;
        public string PartPath { get; } = partPath;
        public string SidecarPath { get; } = sidecarPath;
        public string PeerName { get; } = peerName;
        public long TotalBytes { get; } = totalBytes;
        public string TransferKey { get; } = transferKey;
        public long SourceWriteUtc { get; } = sourceWriteUtc;
        public string? ExpectedSha256 { get; } = expectedSha256;
        public int CompleteDeferrals { get; set; }
        public long ContiguousBytes { get; set; } = stream.Length;
        public SortedDictionary<long, byte[]> PendingChunks { get; } = new();
        public DateTime LastUiUtc { get; set; } = DateTime.UtcNow;
        public DateTime LastChunkUtc { get; set; } = DateTime.UtcNow;
        public DateTime LastAckUtc { get; set; } = DateTime.MinValue;
        public long LastAckBytes { get; set; }
    }

    private sealed class FlyPartMeta
    {
        public string TransferKey { get; set; } = "";
        public string SourceMachine { get; set; } = "";
        public string DestPath { get; set; } = "";
        public long TotalBytes { get; set; }
        public long SourceWriteUtc { get; set; }
        public long BytesWritten { get; set; }
        public long UpdatedUtc { get; set; }
    }

    private sealed class SendPlan(
        string peer,
        long sequence,
        string? targetDirectory,
        bool directToPath,
        string? groupKey,
        int groupIndex,
        int groupCount,
        List<DirectEntry> files)
    {
        public string Peer { get; } = peer;
        public long Sequence { get; } = sequence;
        public string? TargetDirectory { get; } = targetDirectory;
        public bool DirectToPath { get; } = directToPath;
        public string? GroupKey { get; } = groupKey;
        public int GroupIndex { get; } = groupIndex;
        public int GroupCount { get; } = groupCount;
        public List<DirectEntry> Files { get; } = files;
    }

    private sealed class DirectEntry(string fullPath, string relativePath, long totalBytes)
    {
        public string FullPath { get; } = fullPath;
        public string RelativePath { get; } = relativePath;
        public long TotalBytes { get; } = totalBytes;
    }

    private sealed class SendGroup(string key, bool isFolder, string rootPath)
    {
        public string Key { get; } = key;
        public bool IsFolder { get; } = isFolder;
        public string RootPath { get; } = rootPath;
        public List<DirectEntry> Files { get; } = [];
    }

    private sealed class BatchReceive(long sequence, int expectedCount)
    {
        public long Sequence { get; } = sequence;
        public int ExpectedCount { get; set; } = expectedCount;
        public List<string> CompletedPaths { get; } = [];
    }
}
