namespace MirrorSync.Models;

public enum Side { A, B }

public enum DeleteDecision
{
    Delete,        // 删除另一侧的对应文件
    Keep,          // 保留，不删除
    DeleteAll,     // 本次会话所有删除都同步删除
    KeepAll,       // 本次会话所有删除都保留
}

public enum ConflictDecision
{
    OverwriteWithA, // 以 A 侧为准，覆盖 B
    OverwriteWithB, // 以 B 侧为准，覆盖 A
    KeepBoth,       // 两侧都保留，旧版本重命名
    Skip,           // 跳过，本次不处理
}

public enum LogLevel { Info, Warn, Error }

/// <summary>单侧文件（或目录）快照信息。</summary>
public sealed class FileMeta
{
    public string RelPath { get; set; } = "";
    public Side Side { get; set; }
    public long Size { get; set; }
    public DateTime MtimeUtc { get; set; }
    public bool IsDir { get; set; }
}

public sealed class ConflictInfo
{
    public string RelPath { get; set; } = "";
    public FileMeta? MetaA { get; set; }
    public FileMeta? MetaB { get; set; }
}

public sealed class DeleteInfo
{
    public string RelPath { get; set; } = "";
    /// <summary>该文件在哪个盘上被删除了。</summary>
    public Side DeletedOn { get; set; }
}

/// <summary>同步决策回调接口：UI 实现为弹窗，命令行模式实现为自动策略。</summary>
public interface ISyncDecisionHandler
{
    Task<ConflictDecision> ResolveConflictAsync(ConflictInfo info, CancellationToken ct);
    Task<DeleteDecision> ResolveDeleteAsync(DeleteInfo info, CancellationToken ct);
}

/// <summary>同步清单条目（上次同步成功的状态）。</summary>
public sealed class ManifestEntry
{
    public long Size { get; set; }
    public DateTime MtimeUtc { get; set; }
    public bool IsDir { get; set; }
}

/// <summary>日志行（供界面绑定显示）。</summary>
public sealed class LogEntry
{
    public DateTime Time { get; set; }
    public string Level { get; set; } = "";
    public string Message { get; set; } = "";
}
