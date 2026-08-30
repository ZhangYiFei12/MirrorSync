using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using MirrorSync.Models;

namespace MirrorSync.Services;

/// <summary>
/// 双向同步引擎：全量扫描对比 + 实时事件处理，支持冲突/删除决策回调、
/// 清单（manifest）追踪历史状态、回声抑制（防止自己复制引发的事件循环）。
/// </summary>
public sealed class SyncEngine
{
    private readonly AppConfig _config;
    private readonly ISyncDecisionHandler _decisions;
    private readonly Action<LogLevel, string> _log;

    private readonly Dictionary<string, ManifestEntry> _manifest = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Side> _keptOnly = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SkippedConflict> _skippedConflicts = new(StringComparer.OrdinalIgnoreCase);

    // 我们刚写入的目标路径 -> 时间戳（用于回声抑制）
    private readonly ConcurrentDictionary<string, long> _justWritten = new(StringComparer.OrdinalIgnoreCase);
    private const int JustWrittenWindowMs = 5000;

    // 实时事件队列与去重
    private readonly ConcurrentQueue<PendingEvent> _eventQueue = new();
    private readonly Dictionary<string, PendingEvent> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _lastSeen = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _rtCts;
    private Task? _rtLoop;
    private readonly object _rtLock = new();

    // 会话级“全部”选择
    private bool _deleteAllPending;
    private bool _keepAllPending;

    // 并发闸门：全量同步与实时事件互斥，避免同时修改清单
    private readonly SemaphoreSlim _syncGate = new(1, 1);

    // 已确认存在的目录缓存（避免对每个文件重复 Directory.CreateDirectory 系统调用）
    private readonly HashSet<string> _knownDirs = new(StringComparer.OrdinalIgnoreCase);

    public string? RootA => string.IsNullOrWhiteSpace(_config.PathA) ? null : Path.GetFullPath(_config.PathA);
    public string? RootB => string.IsNullOrWhiteSpace(_config.PathB) ? null : Path.GetFullPath(_config.PathB);

    public long FilesAdded { get; private set; }
    public long FilesUpdated { get; private set; }
    public long FilesDeleted { get; private set; }
    public long ConflictsResolved { get; private set; }
    public long Errors { get; private set; }
    public long BytesCopied { get; private set; }

    public bool IsRealtimeRunning => _rtLoop != null && !_rtLoop.IsCompleted;

    public string ManifestPath => Path.Combine(ConfigService.AppDataDir, "manifest.json");

    public SyncEngine(AppConfig config, ISyncDecisionHandler decisions, Action<LogLevel, string> log)
    {
        _config = config;
        _decisions = decisions;
        _log = log;
    }

    // ==================== 状态（清单）持久化 ====================

    public void LoadState()
    {
        try
        {
            if (!File.Exists(ManifestPath)) return;
            var json = File.ReadAllText(ManifestPath);
            var state = JsonSerializer.Deserialize<ManifestState>(json);
            if (state == null) return;
            _manifest.Clear();
            _keptOnly.Clear();
            _skippedConflicts.Clear();
            foreach (var kv in state.Entries) _manifest[kv.Key] = kv.Value;
            foreach (var kv in state.KeptOnly) _keptOnly[kv.Key] = kv.Value;
            foreach (var kv in state.SkippedConflicts) _skippedConflicts[kv.Key] = kv.Value;
        }
        catch (Exception ex)
        {
            _log(LogLevel.Warn, $"加载同步清单失败（将重新构建）: {ex.Message}");
        }
    }

    public void SaveState()
    {
        try
        {
            var state = new ManifestState
            {
                Entries = _manifest,
                KeptOnly = _keptOnly,
                SkippedConflicts = _skippedConflicts,
            };
            // 紧凑 JSON：清单可能很大（数万条目），缩进会显著拖慢保存
            var json = JsonSerializer.Serialize(state);
            var tmp = ManifestPath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, ManifestPath, overwrite: true);
        }
        catch (Exception ex)
        {
            _log(LogLevel.Error, $"保存同步清单失败: {ex.Message}");
        }
    }

    // ==================== 全量同步 ====================

    public async Task<int> FullSyncAsync(CancellationToken ct)
    {
        var rootA = RootA;
        var rootB = RootB;
        if (rootA == null || rootB == null)
        {
            _log(LogLevel.Error, "同步路径未配置，无法同步。");
            return 0;
        }
        if (!ValidateRoots(rootA, rootB)) return 0;

        await _syncGate.WaitAsync(ct);
        try
        {
            return await FullSyncCoreAsync(rootA, rootB, ct);
        }
        finally
        {
            _syncGate.Release();
        }
    }

    private async Task<int> FullSyncCoreAsync(string rootA, string rootB, CancellationToken ct)
    {
        ResetStats();
        _log(LogLevel.Info, $"开始全量同步: {rootA}  ⇄  {rootB}");
        var sw = System.Diagnostics.Stopwatch.StartNew();

        var metaA = await ScanAsync(rootA, Side.A, ct);
        var metaB = await ScanAsync(rootB, Side.B, ct);
        _log(LogLevel.Info, $"扫描完成: A 侧 {metaA.Count} 项, B 侧 {metaB.Count} 项");

        var allKeys = metaA.Keys.Union(metaB.Keys, StringComparer.OrdinalIgnoreCase)
                              .OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();

        foreach (var rel in allKeys)
        {
            ct.ThrowIfCancellationRequested();
            metaA.TryGetValue(rel, out var mA);
            metaB.TryGetValue(rel, out var mB);

            if (mA != null && mB != null)
            {
                if (mA.IsDir && mB.IsDir)
                {
                    EnsureDir(rootA, rel);
                    EnsureDir(rootB, rel);
                    _manifest[rel] = new ManifestEntry { IsDir = true };
                    continue;
                }
                if (mA.IsDir != mB.IsDir)
                {
                    _log(LogLevel.Warn, $"类型冲突（一边是文件夹一边是文件），已跳过: {rel}");
                    continue;
                }
                if (SameFile(mA, mB))
                {
                    _manifest[rel] = new ManifestEntry { Size = mA.Size, MtimeUtc = mA.MtimeUtc };
                    continue;
                }
                await HandleConflictAsync(rel, mA, mB, ct);
            }
            else if (mA != null)
            {
                await HandleSingleSidedAsync(rel, mA, Side.B, ct);
            }
            else if (mB != null)
            {
                await HandleSingleSidedAsync(rel, mB, Side.A, ct);
            }
        }

        await PruneEmptyDirsAsync(rootA, rootB, ct);
        SaveState();
        sw.Stop();

        _log(LogLevel.Info,
            $"全量同步完成: 新增 {FilesAdded}, 更新 {FilesUpdated}, 删除 {FilesDeleted}, " +
            $"冲突 {ConflictsResolved}, 错误 {Errors}, 共 {BytesCopied / 1024} KB, 耗时 {sw.Elapsed.TotalSeconds:F1}s");
        return (int)(FilesAdded + FilesUpdated + FilesDeleted);
    }

    private bool ValidateRoots(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
        {
            _log(LogLevel.Error, "A、B 路径相同，拒绝同步。");
            return false;
        }
        if (a.StartsWith(b + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            b.StartsWith(a + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            _log(LogLevel.Error, "一个路径是另一个路径的子目录，可能造成循环同步，拒绝执行。");
            return false;
        }
        return true;
    }

    private void ResetStats()
    {
        FilesAdded = FilesUpdated = FilesDeleted = ConflictsResolved = Errors = BytesCopied = 0;
        _deleteAllPending = false;
        _keepAllPending = false;
        _knownDirs.Clear();
    }

    // ==================== 扫描 ====================

    private async Task<Dictionary<string, FileMeta>> ScanAsync(string root, Side side, CancellationToken ct)
    {
        var result = new Dictionary<string, FileMeta>(StringComparer.OrdinalIgnoreCase);
        var rules = Filter.BuildRuleSets(_config);
        await Task.Run(() => ScanRecursive(root, root, side, result, ct, rules), ct);
        return result;
    }

    private void ScanRecursive(string root, string dir, Side side, Dictionary<string, FileMeta> result, CancellationToken ct, Filter.RuleSets rules)
    {
        ct.ThrowIfCancellationRequested();
        IEnumerable<string> entries;
        try { entries = Directory.EnumerateFileSystemEntries(dir); }
        catch (Exception ex)
        {
            _log(LogLevel.Warn, $"无法读取目录 {dir}: {ex.Message}");
            return;
        }
        foreach (var full in entries)
        {
            ct.ThrowIfCancellationRequested();
            bool isDir;
            FileAttributes attrs;
            try { attrs = File.GetAttributes(full); }
            catch { continue; }
            isDir = (attrs & FileAttributes.Directory) != 0;

            if (Filter.IsExcluded(full, isDir, _config, rules)) continue;

            var rel = Path.GetRelativePath(root, full);
            if (string.IsNullOrEmpty(rel)) continue;
            rel = NormalizeRel(rel);

            if (isDir)
            {
                result[rel] = new FileMeta { RelPath = rel, Side = side, IsDir = true };
                ScanRecursive(root, full, side, result, ct, rules);
            }
            else
            {
                try
                {
                    var fi = new FileInfo(full);
                    result[rel] = new FileMeta { RelPath = rel, Side = side, Size = fi.Length, MtimeUtc = fi.LastWriteTimeUtc };
                }
                catch (Exception ex)
                {
                    _log(LogLevel.Warn, $"无法读取文件 {full}: {ex.Message}");
                }
            }
        }
    }

    private static string NormalizeRel(string rel) => rel.Replace('/', Path.DirectorySeparatorChar);

    // ==================== 对比与复制 ====================

    private bool SameFile(FileMeta a, FileMeta b)
    {
        if (a.IsDir || b.IsDir) return a.IsDir && b.IsDir;
        if (a.Size != b.Size) return false;
        var diff = Math.Abs((a.MtimeUtc - b.MtimeUtc).TotalSeconds);
        if (diff <= 2) return true;
        if (_config.VerifyMode == VerifyMode.Fast) return false;
        return ComputeSha256(PathFor(a)) == ComputeSha256(PathFor(b));
    }

    private static string ComputeSha256(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sha = SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(fs));
        }
        catch { return ""; }
    }

    private string PathFor(FileMeta m) => Path.Combine(m.Side == Side.A ? RootA! : RootB!, m.RelPath);

    /// <summary>把 meta（源侧）复制到 destRoot 侧。返回是否实际复制。</summary>
    private bool CopyFile(FileMeta meta, string destRoot, string rel, out bool wasUpdated)
    {
        wasUpdated = false;
        var src = PathFor(meta);
        var dst = Path.Combine(destRoot, rel);
        try
        {
            if (!File.Exists(src)) return false;
            var dstDir = Path.GetDirectoryName(dst)!;
            if (_knownDirs.Add(dstDir))
                Directory.CreateDirectory(dstDir);

            var dstInfo = new FileInfo(dst);
            if (dstInfo.Exists)
            {
                var dstMeta = new FileMeta { RelPath = rel, Side = meta.Side == Side.A ? Side.B : Side.A, Size = dstInfo.Length, MtimeUtc = dstInfo.LastWriteTimeUtc };
                if (SameFile(meta, dstMeta))
                {
                    _manifest[rel] = new ManifestEntry { Size = meta.Size, MtimeUtc = meta.MtimeUtc };
                    return false;
                }
                wasUpdated = true;
            }
            else
            {
                wasUpdated = false;
            }

            File.Copy(src, dst, overwrite: true);
            File.SetLastWriteTimeUtc(dst, meta.MtimeUtc);
            _manifest[rel] = new ManifestEntry { Size = meta.Size, MtimeUtc = meta.MtimeUtc };
            _justWritten[Path.GetFullPath(dst)] = Environment.TickCount64;
            BytesCopied += meta.Size;
            if (wasUpdated) FilesUpdated++; else FilesAdded++;
            _log(LogLevel.Info, $"复制 {meta.Side}→{(meta.Side == Side.A ? "B" : "A")}: {rel}");
            return true;
        }
        catch (Exception ex)
        {
            Errors++;
            _log(LogLevel.Error, $"复制失败 {rel}: {ex.Message}");
            return false;
        }
    }

    private void EnsureDir(string root, string rel)
    {
        try { Directory.CreateDirectory(Path.Combine(root, rel)); }
        catch (Exception ex) { Errors++; _log(LogLevel.Warn, $"创建目录失败 {rel}: {ex.Message}"); }
    }

    private void DeleteEntry(string root, string rel)
    {
        var full = Path.Combine(root, rel);
        try
        {
            if (Directory.Exists(full)) Directory.Delete(full, recursive: true);
            else if (File.Exists(full)) File.Delete(full);
            FilesDeleted++;
            _log(LogLevel.Info, $"删除 {Path.GetFileName(root)}\\{rel}");
        }
        catch (Exception ex)
        {
            Errors++;
            _log(LogLevel.Warn, $"删除失败 {rel}: {ex.Message}");
        }
    }

    // ==================== 单侧出现/删除处理 ====================

    /// <summary>文件只在 presentSide 存在：可能是新文件（复制），也可能是另一侧被删（按删除策略处理）。</summary>
    private async Task HandleSingleSidedAsync(string rel, FileMeta meta, Side missingSide, CancellationToken ct)
    {
        var presentSide = meta.Side;
        if (_keptOnly.TryGetValue(rel, out var kept) && kept == presentSide)
            return; // 用户已决定只保留在这侧

        if (_manifest.ContainsKey(rel))
        {
            // 之前两边都有，现在只在 presentSide → 另一侧被删除
            var decision = await ResolveDeleteAsync(new DeleteInfo { RelPath = rel, DeletedOn = missingSide }, ct);
            if (decision == DeleteDecision.Delete || decision == DeleteDecision.DeleteAll)
            {
                // 在 presentSide（文件仍存在的那一侧）执行删除，镜像另一侧的删除
                DeleteEntry(presentSide == Side.A ? RootA! : RootB!, rel);
                _manifest.Remove(rel);
            }
            else
            {
                _keptOnly[rel] = presentSide;
                _log(LogLevel.Info, $"保留（不同步删除）: {rel}");
            }
        }
        else
        {
            // 新文件/新目录 → 复制到另一侧
            if (meta.IsDir)
            {
                EnsureDir(presentSide == Side.A ? RootB! : RootA!, rel);
                _manifest[rel] = new ManifestEntry { IsDir = true };
            }
            else
            {
                CopyFile(meta, presentSide == Side.A ? RootB! : RootA!, rel, out _);
            }
        }
    }

    /// <summary>处理真正冲突（两侧文件都存在且内容不同）。</summary>
    private async Task HandleConflictAsync(string rel, FileMeta mA, FileMeta mB, CancellationToken ct)
    {
        // 跳过过的冲突且两侧状态未变 → 不再询问
        if (_skippedConflicts.TryGetValue(rel, out var sc) && sc.Matches(mA, mB))
            return;

        var decision = await _decisions.ResolveConflictAsync(new ConflictInfo { RelPath = rel, MetaA = mA, MetaB = mB }, ct);
        ConflictsResolved++;
        _skippedConflicts.Remove(rel);

        switch (decision)
        {
            case ConflictDecision.OverwriteWithA:
                CopyFile(mA, RootB!, rel, out _);
                break;
            case ConflictDecision.OverwriteWithB:
                CopyFile(mB, RootA!, rel, out _);
                break;
            case ConflictDecision.KeepBoth:
                var renamed = RenameToConflictCopy(rel, mB);
                CopyFile(mA, RootB!, rel, out _);
                _log(LogLevel.Info, $"冲突保留双方: {rel}（B 侧旧版 → {renamed}）");
                break;
            case ConflictDecision.Skip:
                _skippedConflicts[rel] = new SkippedConflict(mA, mB);
                _log(LogLevel.Warn, $"冲突已跳过: {rel}");
                break;
        }
    }

    private string RenameToConflictCopy(string rel, FileMeta metaB)
    {
        var full = PathFor(metaB);
        if (!File.Exists(full)) return rel;
        var dir = Path.GetDirectoryName(full)!;
        var name = Path.GetFileNameWithoutExtension(rel);
        var ext = Path.GetExtension(rel);
        var newName = $"{name}_冲突_{DateTime.Now:yyyyMMddHHmmss}{ext}";
        var newFull = Path.Combine(dir, newName);
        try
        {
            File.Move(full, newFull);
            var newRel = Path.Combine(Path.GetDirectoryName(rel) ?? "", newName);
            // 冲突副本只保留在产生侧：不写入 manifest（避免下次同步误判为已同步文件而删除），
            // 用 _keptOnly 标记为“仅存在于此侧”，下次扫描时跳过复制/删除。
            _manifest.Remove(newRel);
            _keptOnly[newRel] = metaB.Side;
            _justWritten[newFull] = Environment.TickCount64;
            return newRel;
        }
        catch (Exception ex)
        {
            Errors++;
            _log(LogLevel.Warn, $"重命名冲突副本失败 {rel}: {ex.Message}");
            return rel;
        }
    }

    private async Task<DeleteDecision> ResolveDeleteAsync(DeleteInfo info, CancellationToken ct)
    {
        if (_deleteAllPending) return DeleteDecision.Delete;
        if (_keepAllPending) return DeleteDecision.Keep;

        var d = await _decisions.ResolveDeleteAsync(info, ct);
        if (d == DeleteDecision.DeleteAll) _deleteAllPending = true;
        if (d == DeleteDecision.KeepAll) _keepAllPending = true;
        return d;
    }

    private async Task PruneEmptyDirsAsync(string rootA, string rootB, CancellationToken ct)
    {
        foreach (var root in new[] { rootA, rootB })
        {
            ct.ThrowIfCancellationRequested();
            await Task.Run(() =>
            {
                var dirs = Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)
                                    .OrderByDescending(d => d.Length);
                foreach (var d in dirs)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        if (Filter.IsExcluded(d, true, _config)) continue;
                        if (!Directory.EnumerateFileSystemEntries(d).Any())
                        {
                            Directory.Delete(d);
                            _log(LogLevel.Info, $"清理空目录: {Path.GetRelativePath(root, d)}");
                        }
                    }
                    catch { /* 目录可能刚被占用，忽略 */ }
                }
            }, ct);
        }
    }

    // ==================== 实时事件 ====================

    public void EnqueueEvent(Side side, WatcherChangeTypes type, string fullPath, string? oldFullPath = null)
    {
        var root = side == Side.A ? RootA : RootB;
        if (root == null) return;
        string? rel = null;
        string? oldRel = null;
        try
        {
            var r = Path.GetRelativePath(root, fullPath);
            rel = string.IsNullOrEmpty(r) ? null : NormalizeRel(r);
            if (oldFullPath != null)
            {
                var o = Path.GetRelativePath(root, oldFullPath);
                oldRel = string.IsNullOrEmpty(o) ? null : NormalizeRel(o);
            }
        }
        catch { return; }
        if (rel == null) return;
        _eventQueue.Enqueue(new PendingEvent { Side = side, Type = type, RelPath = rel, OldRelPath = oldRel });
    }

    public void StartRealtime()
    {
        lock (_rtLock)
        {
            if (_rtLoop != null && !_rtLoop.IsCompleted) return;
            _rtCts = new CancellationTokenSource();
            _rtLoop = Task.Run(() => RealtimeLoopAsync(_rtCts.Token));
            _log(LogLevel.Info, "实时监控已启动。");
        }
    }

    public void StopRealtime()
    {
        lock (_rtLock)
        {
            _rtCts?.Cancel();
            _rtCts?.Dispose();
            _rtCts = null;
            _rtLoop = null;
            _eventQueue.Clear();
            _pending.Clear();
            _lastSeen.Clear();
            _log(LogLevel.Info, "实时监控已暂停。");
        }
    }

    private async Task RealtimeLoopAsync(CancellationToken ct)
    {
        var lastCleanup = Environment.TickCount64;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                while (_eventQueue.TryDequeue(out var ev))
                {
                    var key = KeyOf(ev.Side, ev.RelPath, ev.OldRelPath);
                    lock (_rtLock)
                    {
                        _pending[key] = ev;
                        _lastSeen[key] = DateTime.UtcNow;
                    }
                }

                List<KeyValuePair<string, PendingEvent>> due;
                lock (_rtLock)
                {
                    due = _pending.Where(kv => (DateTime.UtcNow - _lastSeen[kv.Key]).TotalMilliseconds > 400).ToList();
                    foreach (var kv in due)
                    {
                        _pending.Remove(kv.Key);
                        _lastSeen.Remove(kv.Key);
                    }
                }
                foreach (var kv in due)
                {
                    await ProcessEventAsync(kv.Value, ct);
                }

                // 定期清理过期的“刚刚写入”记录，防止内存缓慢增长
                if (Environment.TickCount64 - lastCleanup > 30000)
                {
                    lastCleanup = Environment.TickCount64;
                    foreach (var kv in _justWritten)
                    {
                        if (Environment.TickCount64 - kv.Value > JustWrittenWindowMs * 2)
                            _justWritten.TryRemove(kv.Key, out _);
                    }
                }

                await Task.Delay(200, ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _log(LogLevel.Error, $"实时事件循环异常: {ex.Message}");
                await Task.Delay(1000, ct);
            }
        }
    }

    private static string KeyOf(Side side, string rel, string? oldRel)
        => $"{side}|{rel}|{oldRel ?? ""}";

    private async Task ProcessEventAsync(PendingEvent ev, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;

        // 回声抑制：刚由我们写入的路径
        if (ev.Type != WatcherChangeTypes.Deleted && ev.Type != WatcherChangeTypes.Renamed)
        {
            var root = ev.Side == Side.A ? RootA : RootB;
            if (root != null)
            {
                var full = Path.GetFullPath(Path.Combine(root, ev.RelPath));
                if (_justWritten.TryGetValue(full, out var ts) &&
                    Environment.TickCount64 - ts < JustWrittenWindowMs)
                {
                    _justWritten.TryRemove(full, out _);
                    return;
                }
            }
        }

        await _syncGate.WaitAsync(ct);
        try
        {
            switch (ev.Type)
            {
                case WatcherChangeTypes.Deleted:
                    await HandleDeletedAsync(ev.Side, ev.RelPath, ct);
                    break;
                case WatcherChangeTypes.Renamed when ev.OldRelPath != null:
                    await HandleRenamedAsync(ev.Side, ev.OldRelPath, ev.RelPath, ct);
                    break;
                default:
                    await HandleCreatedOrChangedAsync(ev.Side, ev.RelPath, ct);
                    break;
            }
        }
        finally
        {
            _syncGate.Release();
        }
    }

    private async Task HandleDeletedAsync(Side side, string rel, CancellationToken ct)
    {
        var otherSide = side == Side.A ? Side.B : Side.A;
        var otherRoot = otherSide == Side.A ? RootA : RootB;
        if (otherRoot == null) return;
        var otherFull = Path.Combine(otherRoot, rel);

        if (Directory.Exists(otherFull))
        {
            // 目录被删除：另一侧对应目录若为空则删除，否则等文件级事件处理
            try
            {
                if (!Directory.EnumerateFileSystemEntries(otherFull).Any())
                {
                    Directory.Delete(otherFull);
                    _log(LogLevel.Info, $"删除空目录: {rel}");
                }
            }
            catch { }
            RemoveManifestPrefix(rel);
            return;
        }

        if (!File.Exists(otherFull))
        {
            _manifest.Remove(rel);
            return;
        }

        if (_keptOnly.TryGetValue(rel, out var kept) && kept == otherSide)
            return;

        if (!_manifest.ContainsKey(rel))
        {
            // 从未同步过的文件，不提示
            return;
        }

        var decision = await ResolveDeleteAsync(new DeleteInfo { RelPath = rel, DeletedOn = side }, ct);
        if (decision == DeleteDecision.Delete || decision == DeleteDecision.DeleteAll)
        {
            DeleteEntry(otherRoot, rel);
            _manifest.Remove(rel);
        }
        else
        {
            _keptOnly[rel] = otherSide;
            _log(LogLevel.Info, $"保留（不同步删除）: {rel}");
        }
    }

    private void RemoveManifestPrefix(string prefix)
    {
        var keys = _manifest.Keys.Where(k => k.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                                             k.StartsWith(prefix + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var k in keys) _manifest.Remove(k);
        var kept = _keptOnly.Keys.Where(k => k.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                                             k.StartsWith(prefix + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var k in kept) _keptOnly.Remove(k);
    }

    private async Task HandleRenamedAsync(Side side, string oldRel, string newRel, CancellationToken ct)
    {
        var otherSide = side == Side.A ? Side.B : Side.A;
        var otherRoot = otherSide == Side.A ? RootA : RootB;
        if (otherRoot == null) return;
        var otherOld = Path.Combine(otherRoot, oldRel);
        var otherNew = Path.Combine(otherRoot, newRel);

        if (Directory.Exists(otherOld))
        {
            try { Directory.Move(otherOld, otherNew); _log(LogLevel.Info, $"重命名目录: {oldRel} → {newRel}"); }
            catch (Exception ex) { _log(LogLevel.Warn, $"重命名目录失败 {oldRel}: {ex.Message}"); }
            RenameManifestPrefix(oldRel, newRel);
            return;
        }

        if (File.Exists(otherOld))
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(otherNew)!);
                if (File.Exists(otherNew)) File.Delete(otherNew);
                File.Move(otherOld, otherNew);
                File.SetLastWriteTimeUtc(otherNew, DateTime.UtcNow);
                _justWritten[otherNew] = Environment.TickCount64;
                RenameManifestKey(oldRel, newRel);
                _log(LogLevel.Info, $"重命名: {oldRel} → {newRel}");
            }
            catch (Exception ex)
            {
                _log(LogLevel.Warn, $"重命名失败 {oldRel}: {ex.Message}");
                // 失败则退回：当作目标侧新建文件处理
                await HandleCreatedOrChangedAsync(side, newRel, ct);
            }
            return;
        }

        // 另一侧没有旧文件：当作新建处理
        await HandleCreatedOrChangedAsync(side, newRel, ct);
    }

    private void RenameManifestKey(string oldRel, string newRel)
    {
        if (_manifest.TryGetValue(oldRel, out var e))
        {
            _manifest[newRel] = e;
            _manifest.Remove(oldRel);
        }
        if (_keptOnly.TryGetValue(oldRel, out var k))
        {
            _keptOnly[newRel] = k;
            _keptOnly.Remove(oldRel);
        }
        _skippedConflicts.Remove(oldRel);
    }

    private void RenameManifestPrefix(string oldPrefix, string newPrefix)
    {
        var keys = _manifest.Keys.Where(k => k.StartsWith(oldPrefix + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var k in keys)
        {
            _manifest[newPrefix + k.Substring(oldPrefix.Length)] = _manifest[k];
            _manifest.Remove(k);
        }
        var kept = _keptOnly.Keys.Where(k => k.StartsWith(oldPrefix + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var k in kept)
        {
            _keptOnly[newPrefix + k.Substring(oldPrefix.Length)] = _keptOnly[k];
            _keptOnly.Remove(k);
        }
        if (_manifest.TryGetValue(oldPrefix, out var de))
        {
            _manifest[newPrefix] = de;
            _manifest.Remove(oldPrefix);
        }
    }

    private async Task HandleCreatedOrChangedAsync(Side side, string rel, CancellationToken ct)
    {
        var root = side == Side.A ? RootA : RootB;
        var otherSide = side == Side.A ? Side.B : Side.A;
        var otherRoot = otherSide == Side.A ? RootA : RootB;
        if (root == null || otherRoot == null) return;

        var full = Path.Combine(root, rel);

        if (Directory.Exists(full))
        {
            // 目录创建/变更：只需在另一侧确保存在
            try { Directory.CreateDirectory(Path.Combine(otherRoot, rel)); } catch { }
            _manifest[rel] = new ManifestEntry { IsDir = true };
            return;
        }

        if (!File.Exists(full)) return;

        if (Filter.IsExcluded(full, false, _config))
        {
            _manifest.Remove(rel);
            return;
        }

        FileMeta meta;
        try
        {
            var fi = new FileInfo(full);
            meta = new FileMeta { RelPath = rel, Side = side, Size = fi.Length, MtimeUtc = fi.LastWriteTimeUtc };
        }
        catch (Exception ex)
        {
            _log(LogLevel.Warn, $"无法读取 {rel}: {ex.Message}");
            return;
        }

        var otherFull = Path.Combine(otherRoot, rel);
        if (File.Exists(otherFull))
        {
            var otherInfo = new FileInfo(otherFull);
            var otherMeta = new FileMeta { RelPath = rel, Side = otherSide, Size = otherInfo.Length, MtimeUtc = otherInfo.LastWriteTimeUtc };
            if (SameFile(meta, otherMeta))
            {
                _manifest[rel] = new ManifestEntry { Size = meta.Size, MtimeUtc = meta.MtimeUtc };
                _justWritten.TryRemove(Path.GetFullPath(otherFull), out _);
                return;
            }
            await HandleConflictAsync(rel, meta, otherMeta, ct);
        }
        else
        {
            CopyFile(meta, otherRoot, rel, out _);
        }
    }
}

internal sealed class PendingEvent
{
    public Side Side { get; init; }
    public WatcherChangeTypes Type { get; init; }
    public string RelPath { get; init; } = "";
    public string? OldRelPath { get; init; }
}

internal sealed class SkippedConflict
{
    public long SizeA { get; set; }
    public DateTime MtimeA { get; set; }
    public long SizeB { get; set; }
    public DateTime MtimeB { get; set; }

    public SkippedConflict() { }
    public SkippedConflict(FileMeta a, FileMeta b)
    {
        SizeA = a.Size; MtimeA = a.MtimeUtc;
        SizeB = b.Size; MtimeB = b.MtimeUtc;
    }

    public bool Matches(FileMeta a, FileMeta b)
        => SizeA == a.Size && MtimeA == a.MtimeUtc && SizeB == b.Size && MtimeB == b.MtimeUtc;
}

internal sealed class ManifestState
{
    public Dictionary<string, ManifestEntry> Entries { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, Side> KeptOnly { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, SkippedConflict> SkippedConflicts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
