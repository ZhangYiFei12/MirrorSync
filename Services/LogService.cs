using System.IO;
using MirrorSync.Models;

namespace MirrorSync.Services;

/// <summary>
/// 线程安全的日志服务：界面实时显示（事件） + 按天写入文件，保留最近 7 天。
/// </summary>
public sealed class LogService : IDisposable
{
    private readonly object _lock = new();
    private readonly string _logDir;
    private StreamWriter? _writer;
    private string? _currentDate;
    private bool _disposed;

    public event Action<LogEntry>? EntryAdded;

    public LogService()
    {
        _logDir = Path.Combine(ConfigService.AppDataDir, "logs");
        Directory.CreateDirectory(_logDir);
        CleanupOldLogs();
    }

    public void Log(LogLevel level, string message)
    {
        var entry = new LogEntry { Time = DateTime.Now, Level = level.ToString().ToUpper(), Message = message };
        lock (_lock)
        {
            if (_disposed) return; // 已释放后丢弃，避免后台线程写入已关闭的 writer 抛异常
            WriteToFile(entry);
        }
        EntryAdded?.Invoke(entry);
    }

    public void Info(string message) => Log(LogLevel.Info, message);
    public void Warn(string message) => Log(LogLevel.Warn, message);
    public void Error(string message) => Log(LogLevel.Error, message);

    private void WriteToFile(LogEntry entry)
    {
        var date = entry.Time.ToString("yyyyMMdd");
        if (_currentDate != date)
        {
            _writer?.Flush();
            _writer?.Dispose();
            _writer = new StreamWriter(
                new FileStream(Path.Combine(_logDir, $"{date}.log"), FileMode.Append, FileAccess.Write, FileShare.Read),
                System.Text.Encoding.UTF8)
            { AutoFlush = true };
            _currentDate = date;
        }
        _writer?.WriteLine($"[{entry.Time:yyyy-MM-dd HH:mm:ss}] [{entry.Level}] {entry.Message}");
    }

    private void CleanupOldLogs()
    {
        try
        {
            var cutoff = DateTime.Now.AddDays(-7);
            foreach (var f in Directory.GetFiles(_logDir, "*.log"))
            {
                var fi = new FileInfo(f);
                if (fi.LastWriteTime < cutoff) fi.Delete();
            }
        }
        catch { /* 清理失败不影响主流程 */ }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _writer?.Flush();
            _writer?.Dispose();
            _writer = null;
        }
    }
}
