namespace MirrorSync.Models;

public enum DeletePolicy
{
    /// <summary>检测到删除时弹窗询问是否同步删除（默认）。</summary>
    Prompt,
    /// <summary>自动同步删除，两边保持一致。</summary>
    AutoDelete,
    /// <summary>永不删除，只增不删（纯备份）。</summary>
    NeverDelete,
}

public enum ConflictPolicy
{
    /// <summary>两侧都被修改且内容不同时弹窗询问。</summary>
    Prompt,
    /// <summary>以修改时间最新的为准，自动覆盖另一侧。</summary>
    NewestWins,
    /// <summary>两侧都保留，旧版本重命名为“名称_冲突_时间戳.扩展名”。</summary>
    KeepBoth,
    /// <summary>跳过，不处理，记入日志。</summary>
    Skip,
}

public enum VerifyMode
{
    /// <summary>快速：大小 + 修改时间。</summary>
    Fast,
    /// <summary>完整：大小不同或时间不同时再用 SHA-256 哈希比较。</summary>
    Full,
}

/// <summary>应用程序配置，JSON 序列化保存到 %AppData%\MirrorSync\config.json。</summary>
public sealed class AppConfig
{
    public string PathA { get; set; } = "";
    public string PathB { get; set; } = "";

    /// <summary>是否启用实时监控。</summary>
    public bool WatchEnabled { get; set; } = true;

    public DeletePolicy DeletePolicy { get; set; } = DeletePolicy.Prompt;
    public ConflictPolicy ConflictPolicy { get; set; } = ConflictPolicy.Prompt;
    public VerifyMode VerifyMode { get; set; } = VerifyMode.Fast;

    /// <summary>排除的扩展名，例如 ".tmp"。</summary>
    public List<string> ExcludedExtensions { get; set; } = new()
    {
        ".tmp", ".temp", ".bak", ".swp", ".~lock",
    };

    /// <summary>排除的文件夹名（任意层级匹配），例如 "node_modules"。</summary>
    public List<string> ExcludedFolderNames { get; set; } = new()
    {
        "$RECYCLE.BIN", "System Volume Information",
    };

    public bool ExcludeHiddenFiles { get; set; } = true;
    public bool ExcludeSystemFiles { get; set; } = true;

    /// <summary>排除常见临时文件：Thumbs.db、~$ 开头的 Office 锁文件等。</summary>
    public bool ExcludeTempFiles { get; set; } = true;

    /// <summary>是否开机自启（写入 HKCU Run）。</summary>
    public bool AutoStart { get; set; }

    /// <summary>点击窗口关闭按钮时最小化到托盘而不是退出。</summary>
    public bool MinimizeToTrayOnClose { get; set; } = true;

    /// <summary>
    /// 修正从 JSON 反序列化后可能为 null 的字段（旧版本配置或手改配置缺字段时）。
    /// 调用后再使用，避免 SettingsWindow 等处以 null 崩溃。
    /// </summary>
    public void EnsureValid()
    {
        ExcludedExtensions ??= new List<string>();
        ExcludedFolderNames ??= new List<string>();
        if (DeletePolicy is < DeletePolicy.Prompt or > DeletePolicy.NeverDelete) DeletePolicy = DeletePolicy.Prompt;
        if (ConflictPolicy is < ConflictPolicy.Prompt or > ConflictPolicy.Skip) ConflictPolicy = ConflictPolicy.Prompt;
        if (VerifyMode is < VerifyMode.Fast or > VerifyMode.Full) VerifyMode = VerifyMode.Fast;
    }
}
