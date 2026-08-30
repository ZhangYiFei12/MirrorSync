using System.IO;
using System.Text.Json;
using MirrorSync.Models;

namespace MirrorSync.Services;

/// <summary>配置读写服务。配置文件位于 %AppData%\MirrorSync\config.json。</summary>
public static class ConfigService
{
    public static string AppDataDir
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "MirrorSync");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string ConfigPath => Path.Combine(AppDataDir, "config.json");

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                var json = File.ReadAllText(ConfigPath);
                var cfg = JsonSerializer.Deserialize<AppConfig>(json);
                if (cfg != null)
                {
                    cfg.EnsureValid();
                    return cfg;
                }
            }
        }
        catch (Exception ex)
        {
            // 配置损坏时退回默认配置
            System.Diagnostics.Debug.WriteLine($"加载配置失败: {ex.Message}");
        }
        var fallback = new AppConfig();
        fallback.EnsureValid();
        return fallback;
    }

    public static void Save(AppConfig config)
    {
        var json = JsonSerializer.Serialize(config, JsonOpts);
        var tmp = ConfigPath + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, ConfigPath, overwrite: true);
    }
}
