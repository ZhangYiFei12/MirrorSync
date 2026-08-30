using System.IO;
using MirrorSync.Models;

namespace MirrorSync.Services;

/// <summary>
/// 对 A、B 两个根目录分别挂 FileSystemWatcher，把事件转发给引擎。
/// </summary>
public sealed class FileWatcherService : IDisposable
{
    private FileSystemWatcher? _wa;
    private FileSystemWatcher? _wb;

    /// <summary>参数：侧别、事件类型、完整路径、旧完整路径（仅 Renamed）。</summary>
    public event Action<Side, WatcherChangeTypes, string, string?>? EventRaised;

    /// <summary>上次启动失败的信息（路径无效时），供界面提示。</summary>
    public string? LastError { get; private set; }

    public void Start(string pathA, string pathB)
    {
        Stop();
        LastError = null;
        try
        {
            if (!Directory.Exists(pathA)) throw new DirectoryNotFoundException($"A 侧路径不存在: {pathA}");
            if (!Directory.Exists(pathB)) throw new DirectoryNotFoundException($"B 侧路径不存在: {pathB}");
            _wa = CreateWatcher(pathA, Side.A);
            _wb = CreateWatcher(pathB, Side.B);
        }
        catch (Exception ex)
        {
            Stop();
            LastError = ex.Message;
        }
    }

    public void Stop()
    {
        _wa?.Dispose();
        _wb?.Dispose();
        _wa = null;
        _wb = null;
    }

    public bool IsRunning => _wa != null;

    private FileSystemWatcher CreateWatcher(string path, Side side)
    {
        var w = new FileSystemWatcher(path)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName |
                           NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
            InternalBufferSize = 64 * 1024,
        };
        w.Created += (_, e) => EventRaised?.Invoke(side, WatcherChangeTypes.Created, e.FullPath, null);
        w.Changed += (_, e) => EventRaised?.Invoke(side, WatcherChangeTypes.Changed, e.FullPath, null);
        w.Deleted += (_, e) => EventRaised?.Invoke(side, WatcherChangeTypes.Deleted, e.FullPath, null);
        w.Renamed += (_, e) => EventRaised?.Invoke(side, WatcherChangeTypes.Renamed, e.FullPath, e.OldFullPath);
        w.EnableRaisingEvents = true;
        return w;
    }

    public void Dispose() => Stop();
}
