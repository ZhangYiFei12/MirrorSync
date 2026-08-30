using System.IO;
using MirrorSync.Models;

namespace MirrorSync.Services;

/// <summary>根据配置决定哪些路径/文件应被排除在同步之外。</summary>
public static class Filter
{
    /// <summary>预计算的大小写不敏感排除集合，避免每次调用都做 Contains 分配。</summary>
    public readonly record struct RuleSets(
        HashSet<string> FolderNames,
        HashSet<string> Extensions);

    public static RuleSets BuildRuleSets(AppConfig cfg)
        => new(
            new HashSet<string>(cfg.ExcludedFolderNames, StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(cfg.ExcludedExtensions, StringComparer.OrdinalIgnoreCase));

    public static bool IsExcluded(string fullPath, bool isDir, AppConfig cfg)
    {
        var rules = BuildRuleSets(cfg);
        return IsExcludedCore(fullPath, isDir, cfg, rules);
    }

    public static bool IsExcluded(string fullPath, bool isDir, AppConfig cfg, RuleSets rules)
        => IsExcludedCore(fullPath, isDir, cfg, rules);

    private static bool IsExcludedCore(string fullPath, bool isDir, AppConfig cfg, RuleSets rules)
    {
        var name = Path.GetFileName(fullPath);

        // 文件夹名排除（任意层级）：判断路径中每一段
        if (rules.FolderNames.Count > 0)
        {
            var parts = fullPath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (var part in parts)
            {
                if (rules.FolderNames.Contains(part))
                    return true;
            }
        }

        if (isDir)
            return false;

        // 扩展名排除
        if (rules.Extensions.Count > 0)
        {
            var ext = Path.GetExtension(fullPath);
            if (rules.Extensions.Contains(ext))
                return true;
        }

        // 隐藏/系统属性
        if (cfg.ExcludeHiddenFiles || cfg.ExcludeSystemFiles)
        {
            try
            {
                var attrs = File.GetAttributes(fullPath);
                if (cfg.ExcludeHiddenFiles && (attrs & FileAttributes.Hidden) != 0) return true;
                if (cfg.ExcludeSystemFiles && (attrs & FileAttributes.System) != 0) return true;
            }
            catch { /* 属性读取失败则忽略 */ }
        }

        // 常见临时文件
        if (cfg.ExcludeTempFiles)
        {
            if (string.Equals(name, "Thumbs.db", StringComparison.OrdinalIgnoreCase)) return true;
            if (name.StartsWith("~$", StringComparison.Ordinal)) return true;
            if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) return true;
            if (name.EndsWith(".temp", StringComparison.OrdinalIgnoreCase)) return true;
            if (name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }
}
