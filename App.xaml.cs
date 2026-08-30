using System.IO;
using System.Windows;
using MirrorSync.Models;
using MirrorSync.Services;

namespace MirrorSync;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnMainWindowClose;

        // 全局异常处理：任何未捕获异常都记录并提示，避免程序静默崩溃/卡死
        DispatcherUnhandledException += (_, args) =>
        {
            try
            {
                var msg = $"发生未处理的异常：\n{args.Exception.Message}\n\n{args.Exception.StackTrace}";
                System.Windows.MessageBox.Show(msg, "MirrorSync 错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch { }
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            try
            {
                var ex = args.ExceptionObject as Exception;
                File.AppendAllText(
                    Path.Combine(ConfigService.AppDataDir, "crash.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
            }
            catch { }
        };

        if (e.Args.Any(a => a.Equals("--sync-once", StringComparison.OrdinalIgnoreCase)))
        {
            RunHeadless(e.Args);
            return;
        }

        var config = ConfigService.Load();
        config.EnsureValid();
        // 以配置为准同步注册表（防止手动改配置后不一致）
        AutoStartService.SetEnabled(config.AutoStart);

        var window = new MainWindow(config);
        MainWindow = window;
        window.Show();
    }

    /// <summary>命令行模式：--sync-once [--path-a X] [--path-b Y] [--delete auto|prompt|never] [--conflict newest|prompt|keepboth|skip] [--result file.json]</summary>
    private static void RunHeadless(string[] args)
    {
        string Get(string name)
        {
            var i = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : "";
        }

        var config = ConfigService.Load();
        var pathA = Get("--path-a");
        var pathB = Get("--path-b");
        if (!string.IsNullOrEmpty(pathA)) config.PathA = pathA;
        if (!string.IsNullOrEmpty(pathB)) config.PathB = pathB;

        var del = Get("--delete").ToLowerInvariant();
        var conf = Get("--conflict").ToLowerInvariant();
        if (del == "auto") config.DeletePolicy = DeletePolicy.AutoDelete;
        else if (del == "never") config.DeletePolicy = DeletePolicy.NeverDelete;
        else if (del == "prompt") config.DeletePolicy = DeletePolicy.Prompt;
        if (conf == "newest") config.ConflictPolicy = ConflictPolicy.NewestWins;
        else if (conf == "keepboth") config.ConflictPolicy = ConflictPolicy.KeepBoth;
        else if (conf == "skip") config.ConflictPolicy = ConflictPolicy.Skip;
        else if (conf == "prompt") config.ConflictPolicy = ConflictPolicy.Prompt;

        using var log = new LogService();
        var handler = new AutoDecisionHandler(config);
        var engine = new SyncEngine(config, handler, (level, msg) => log.Log(level, msg));
        engine.LoadState();

        int exitCode = 0;
        try
        {
            // 必须在线程池执行：避免在 UI 线程上阻塞等待 async 任务造成死锁
            var count = Task.Run(() => engine.FullSyncAsync(CancellationToken.None)).GetAwaiter().GetResult();
            Console.WriteLine($"SYNC_DONE added={engine.FilesAdded} updated={engine.FilesUpdated} " +
                              $"deleted={engine.FilesDeleted} conflicts={engine.ConflictsResolved} errors={engine.Errors} " +
                              $"bytes={engine.BytesCopied} actions={count}");
            if (engine.Errors > 0) exitCode = 2;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"SYNC_FAILED {ex.Message}");
            log.Error($"同步异常: {ex}");
            exitCode = 1;
        }

        var resultFile = Get("--result");
        if (!string.IsNullOrEmpty(resultFile))
        {
            try
            {
                File.WriteAllText(resultFile, $"{{\"exitCode\":{exitCode},\"added\":{engine.FilesAdded}," +
                    $"\"updated\":{engine.FilesUpdated},\"deleted\":{engine.FilesDeleted}," +
                    $"\"conflicts\":{engine.ConflictsResolved},\"errors\":{engine.Errors},\"bytes\":{engine.BytesCopied}}}");
            }
            catch { }
        }

        Current.Shutdown(exitCode);
    }
}

/// <summary>命令行/自动化模式使用的自动决策：冲突最新优先，删除自动执行。</summary>
internal sealed class AutoDecisionHandler : ISyncDecisionHandler
{
    private readonly AppConfig _config;
    public AutoDecisionHandler(AppConfig config) => _config = config;

    public Task<ConflictDecision> ResolveConflictAsync(ConflictInfo info, CancellationToken ct)
    {
        switch (_config.ConflictPolicy)
        {
            case ConflictPolicy.NewestWins:
                var newer = info.MetaA!.MtimeUtc >= info.MetaB!.MtimeUtc ? info.MetaA : info.MetaB;
                var decision = newer.Side == Side.A ? ConflictDecision.OverwriteWithA : ConflictDecision.OverwriteWithB;
                Console.WriteLine($"CONFLICT auto(newest) {info.RelPath} -> {decision}");
                return Task.FromResult(decision);
            case ConflictPolicy.KeepBoth:
                // 引擎会在 HandleConflictAsync 中把旧版本重命名为“名称_冲突_时间戳”再复制新版本
                Console.WriteLine($"CONFLICT auto(keepboth) {info.RelPath}");
                return Task.FromResult(ConflictDecision.KeepBoth);
            case ConflictPolicy.Prompt:
                // 无界面时提示策略退化为跳过（与 GUI 弹窗行为不同的合理降级）
                Console.WriteLine($"CONFLICT auto(prompt->skip) {info.RelPath}");
                return Task.FromResult(ConflictDecision.Skip);
            default:
                Console.WriteLine($"CONFLICT auto(skip) {info.RelPath}");
                return Task.FromResult(ConflictDecision.Skip);
        }
    }

    public Task<DeleteDecision> ResolveDeleteAsync(DeleteInfo info, CancellationToken ct)
    {
        var decision = _config.DeletePolicy == DeletePolicy.NeverDelete
            ? DeleteDecision.Keep
            : DeleteDecision.Delete;
        Console.WriteLine($"DELETE auto {info.RelPath} deletedOn={info.DeletedOn} -> {decision}");
        return Task.FromResult(decision);
    }
}
