using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using MirrorSync.Models;
using MirrorSync.Services;

namespace MirrorSync;

public sealed partial class MainWindow : Window
{
    private AppConfig _config;
    private readonly LogService _log;
    private readonly SyncEngine _engine;
    private readonly FileWatcherService _watcher;
    private readonly TrayIconService _tray;
    private readonly UiDecisionHandler _decisions;
    private readonly ObservableCollection<LogEntry> _logEntries = new();
    private readonly Queue<LogEntry> _logPending = new();
    private readonly DispatcherTimer _logFlushTimer;
    private bool _isSyncing;
    private bool _watchPaused;
    private bool _isShuttingDown;
    private CancellationTokenSource? _syncCts;

    public MainWindow(AppConfig config)
    {
        InitializeComponent();
        _config = config;

        // 日志服务
        _log = new LogService();
        _log.EntryAdded += OnLogEntryAdded;

        // UI 决策回调
        _decisions = new UiDecisionHandler(this);

        // 同步引擎
        _engine = new SyncEngine(_config, _decisions, (level, msg) => _log.Log(level, msg));
        _engine.LoadState();

        // 文件监控
        _watcher = new FileWatcherService();
        _watcher.EventRaised += (side, type, full, old) => _engine.EnqueueEvent(side, type, full, old);

        // 托盘（全部用 BeginInvoke 非阻塞调度，避免与 UI 线程互相等待）
        _tray = new TrayIconService();
        _tray.ShowRequested += () => Dispatcher.BeginInvoke(ShowWindow);
        _tray.SyncNowRequested += () => Dispatcher.BeginInvoke(() => BtnSync_Click(null!, null!));
        _tray.ToggleWatchRequested += () => Dispatcher.BeginInvoke(() => BtnPause_Click(null!, null!));
        _tray.ExitRequested += () => Dispatcher.BeginInvoke(ExitApp);

        // 日志列表绑定
        var view = CollectionViewSource.GetDefaultView(_logEntries);
        view.Filter = _ => true;
        LogList.ItemsSource = _logEntries;

        // 日志批量刷新：避免同步大量文件时每条日志一次 UI 调度把界面刷死
        _logFlushTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(250),
        };
        _logFlushTimer.Tick += (_, _) => FlushLogQueue();
        _logFlushTimer.Start();

        // 应用配置
        ApplyConfig();
    }

    private void OnLogEntryAdded(LogEntry entry)
    {
        lock (_logPending)
        {
            _logPending.Enqueue(entry);
            if (_logPending.Count > 2000)
                _logPending.Dequeue();
        }
    }

    private void FlushLogQueue()
    {
        if (_isShuttingDown) return;
        List<LogEntry> batch;
        lock (_logPending)
        {
            if (_logPending.Count == 0) return;
            batch = new List<LogEntry>(_logPending);
            _logPending.Clear();
        }
        foreach (var entry in batch)
        {
            _logEntries.Add(entry);
        }
        // 批量加入后只滚动一次，减少布局开销
        if (_logEntries.Count > 2000)
        {
            for (int i = 0; i < _logEntries.Count - 2000; i++)
                _logEntries.RemoveAt(0);
        }
        if (_logEntries.Count > 0)
            LogList.ScrollIntoView(_logEntries[_logEntries.Count - 1]);
    }

    private void ApplyConfig()
    {
        var okA = !string.IsNullOrWhiteSpace(_config.PathA);
        var okB = !string.IsNullOrWhiteSpace(_config.PathB);

        TxtPathA.Text = okA ? _config.PathA : "(未设置)";
        TxtPathB.Text = okB ? _config.PathB : "(未设置)";
        TxtPathA.ToolTip = okA ? _config.PathA : null;
        TxtPathB.ToolTip = okB ? _config.PathB : null;

        if (okA && okB && _config.WatchEnabled)
            StartWatching();
        else
            StopWatching();
    }

    private void SetStatus(string text, Brush badgeBrush, Brush dotBrush, bool watching)
    {
        TxtStatus.Text = text;
        StatusBadge.Background = badgeBrush;
        StatusDot.Fill = dotBrush;
        _tray.SetWatchRunning(watching);
    }

    private void StartWatching()
    {
        _watchPaused = false;
        _watcher.Start(_config.PathA, _config.PathB);
        if (!string.IsNullOrEmpty(_watcher.LastError))
        {
            _log.Error($"监控启动失败: {_watcher.LastError}");
            SetStatus("监控失败", new SolidColorBrush(Color.FromRgb(0xE7, 0x4C, 0x3C)), new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF)), false);
            BtnPause.Content = "恢复监控";
            _watchPaused = true;
            return;
        }
        _engine.StartRealtime();
        BtnPause.Content = "暂停监控";
        SetStatus("监控中", new SolidColorBrush(Color.FromRgb(0x27, 0xAE, 0x60)), new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF)), true);
        _log.Info("实时监控已启动");
    }

    private void StopWatching()
    {
        _watchPaused = true;
        _watcher.Stop();
        _engine.StopRealtime();
        BtnPause.Content = "恢复监控";
        SetStatus("已暂停", new SolidColorBrush(Color.FromRgb(0xE6, 0x7E, 0x22)), new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF)), false);
        _log.Info("实时监控已暂停");
    }

    // ==================== 事件处理 ====================

    private async void BtnSync_Click(object? sender, RoutedEventArgs? e)
    {
        if (_isSyncing) return;
        if (string.IsNullOrWhiteSpace(_config.PathA) || string.IsNullOrWhiteSpace(_config.PathB))
        {
            MessageBox.Show(this, "请先在「设置」中配置同步路径。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _isSyncing = true;
        BtnSync.IsEnabled = false;
        TxtStatus.Text = "同步中...";
        SyncProgress.IsIndeterminate = true;
        TxtProgress.Text = "正在同步...";
        ProgressPanel.Visibility = Visibility.Visible;
        _log.Info("===== 手动同步开始 =====");
        _syncCts = new CancellationTokenSource();

        try
        {
            var token = _syncCts.Token;
            await Task.Run(() => _engine.FullSyncAsync(token), token);
            TxtLastSync.Text = $"上次同步: {DateTime.Now:HH:mm:ss}";
            UpdateStats();
            _log.Info("===== 手动同步完成 =====");
        }
        catch (OperationCanceledException)
        {
            _log.Warn("手动同步已取消（程序退出）。");
        }
        catch (Exception ex)
        {
            _log.Error($"同步异常: {ex.Message}");
        }
        finally
        {
            _syncCts?.Dispose();
            _syncCts = null;
            _isSyncing = false;
            BtnSync.IsEnabled = true;
            SyncProgress.IsIndeterminate = false;
            SyncProgress.Value = 0;
            ProgressPanel.Visibility = Visibility.Collapsed;
            TxtStatus.Text = _watchPaused ? "已暂停" : "监控中";
        }
    }

    private void BtnPause_Click(object? sender, RoutedEventArgs? e)
    {
        if (_watchPaused)
        {
            if (string.IsNullOrWhiteSpace(_config.PathA) || string.IsNullOrWhiteSpace(_config.PathB))
            {
                MessageBox.Show(this, "请先配置同步路径。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            StartWatching();
        }
        else
        {
            StopWatching();
        }
    }

    private void BtnSettings_Click(object? sender, RoutedEventArgs? e)
    {
        try
        {
            var dialog = new SettingsWindow(_config);
            dialog.Owner = this;
            if (dialog.ShowDialog() == true)
            {
                // 保存新配置
                _config = dialog.Result;
                _config.EnsureValid();
                ConfigService.Save(_config);
                AutoStartService.SetEnabled(_config.AutoStart);

                // 重新加载引擎
                StopWatching();
                _engine.LoadState();
                ApplyConfig();
            }
        }
        catch (Exception ex)
        {
            _log.Error($"打开设置窗口失败: {ex}");
            MessageBox.Show(this, $"打开设置窗口失败：\n{ex.Message}", "错误",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnLogs_Click(object? sender, RoutedEventArgs? e)
    {
        try
        {
            Process.Start("explorer.exe", ConfigService.AppDataDir);
        }
        catch (Exception ex)
        {
            _log.Error($"打开日志目录失败: {ex.Message}");
        }
    }

    private void BtnHelp_Click(object? sender, RoutedEventArgs? e)
    {
        try
        {
            new InfoWindow(this).ShowDialog();
        }
        catch (Exception ex)
        {
            _log.Error($"打开使用说明失败: {ex}");
        }
    }

    private void BtnAbout_Click(object? sender, RoutedEventArgs? e)
    {
        try
        {
            new InfoWindow(this, isAbout: true).ShowDialog();
        }
        catch (Exception ex)
        {
            _log.Error($"打开关于窗口失败: {ex}");
        }
    }

    private void BtnExit_Click(object? sender, RoutedEventArgs? e)
    {
        ExitApp();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_config.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            _tray.ShowBalloon("MirrorSync", "程序已最小化到托盘，双击图标可恢复显示。");
            _log.Info("窗口已隐藏到系统托盘");
        }
        else
        {
            ExitApp();
        }
    }

    private void ShowWindow()
    {
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    private void ExitApp()
    {
        if (_isShuttingDown) return;
        _isShuttingDown = true;

        _logFlushTimer.Stop();
        _syncCts?.Cancel(); // 中断正在进行的同步
        _watcher.Stop();
        _engine.StopRealtime();
        _engine.SaveState();
        _tray.Dispose();
        _log.Dispose();
        System.Windows.Application.Current.Shutdown();
    }

    private void UpdateStats()
    {
        TxtStats.Text = $"新增 {_engine.FilesAdded} | 更新 {_engine.FilesUpdated} | 删除 {_engine.FilesDeleted} | 冲突 {_engine.ConflictsResolved} | 错误 {_engine.Errors}";
    }
}
