using System.IO;
using System.Windows;
using MirrorSync.Models;

namespace MirrorSync;

public sealed partial class SettingsWindow : Window
{
    private readonly AppConfig _source;
    public AppConfig Result { get; private set; }

    public SettingsWindow(AppConfig config)
    {
        InitializeComponent();

        // 深拷贝
        _source = config;
        Result = new AppConfig
        {
            PathA = config.PathA,
            PathB = config.PathB,
            WatchEnabled = config.WatchEnabled,
            DeletePolicy = config.DeletePolicy,
            ConflictPolicy = config.ConflictPolicy,
            VerifyMode = config.VerifyMode,
            ExcludedExtensions = new List<string>(config.ExcludedExtensions),
            ExcludedFolderNames = new List<string>(config.ExcludedFolderNames),
            ExcludeHiddenFiles = config.ExcludeHiddenFiles,
            ExcludeSystemFiles = config.ExcludeSystemFiles,
            ExcludeTempFiles = config.ExcludeTempFiles,
            AutoStart = config.AutoStart,
            MinimizeToTrayOnClose = config.MinimizeToTrayOnClose,
        };

        // 填充 UI
        TxtPathA.Text = Result.PathA;
        TxtPathB.Text = Result.PathB;

        CboDeletePolicy.ItemsSource = new[] { "弹窗确认", "自动同步删除", "永不删除" };
        CboDeletePolicy.SelectedIndex = (int)Result.DeletePolicy;

        CboConflictPolicy.ItemsSource = new[] { "弹窗询问", "最新时间优先", "保留双方副本", "跳过" };
        CboConflictPolicy.SelectedIndex = (int)Result.ConflictPolicy;

        CboVerifyMode.ItemsSource = new[] { "快速（大小+时间）", "完整（含哈希校验）" };
        CboVerifyMode.SelectedIndex = (int)Result.VerifyMode;

        TxtExcludeExt.Text = string.Join(", ", Result.ExcludedExtensions);
        TxtExcludeFolders.Text = string.Join(", ", Result.ExcludedFolderNames);
        ChkExcludeHidden.IsChecked = Result.ExcludeHiddenFiles;
        ChkExcludeSystem.IsChecked = Result.ExcludeSystemFiles;
        ChkExcludeTemp.IsChecked = Result.ExcludeTempFiles;
        ChkWatchEnabled.IsChecked = Result.WatchEnabled;
        ChkAutoStart.IsChecked = Result.AutoStart;
        ChkMinimizeToTray.IsChecked = Result.MinimizeToTrayOnClose;
    }

    private void BrowseA_Click(object? sender, RoutedEventArgs e)
    {
        var result = TxtPathA.Text;
        if (BrowseFolder(ref result))
            TxtPathA.Text = result;
    }

    private void BrowseB_Click(object? sender, RoutedEventArgs e)
    {
        var result = TxtPathB.Text;
        if (BrowseFolder(ref result))
            TxtPathB.Text = result;
    }

    private static bool BrowseFolder(ref string selected)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            SelectedPath = string.IsNullOrEmpty(selected) ? Environment.GetFolderPath(Environment.SpecialFolder.Desktop) : selected,
            Description = "请选择文件夹",
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            selected = dlg.SelectedPath;
            return true;
        }
        return false;
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        Result.PathA = TxtPathA.Text.Trim();
        Result.PathB = TxtPathB.Text.Trim();

        // 验证路径是否填写
        if (string.IsNullOrWhiteSpace(Result.PathA) || string.IsNullOrWhiteSpace(Result.PathB))
        {
            MessageBox.Show(this, "请填写 A 盘和 B 盘路径。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        // 验证目录是否存在（允许用户先配置后创建目录，仅警告不阻止）
        if (!Directory.Exists(Result.PathA))
            MessageBox.Show(this, $"A 盘路径不存在：\n{Result.PathA}\n\n保存后请先创建该目录再启动监控。", "路径不存在", MessageBoxButton.OK, MessageBoxImage.Warning);
        if (!Directory.Exists(Result.PathB))
            MessageBox.Show(this, $"B 盘路径不存在：\n{Result.PathB}\n\n保存后请先创建该目录再启动监控。", "路径不存在", MessageBoxButton.OK, MessageBoxImage.Warning);

        Result.DeletePolicy = (DeletePolicy)CboDeletePolicy.SelectedIndex;
        Result.ConflictPolicy = (ConflictPolicy)CboConflictPolicy.SelectedIndex;
        Result.VerifyMode = (VerifyMode)CboVerifyMode.SelectedIndex;

        Result.ExcludedExtensions = TxtExcludeExt.Text.Split(new[] { ',', ';', '，' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.StartsWith('.') ? e : "." + e).ToList();
        Result.ExcludedFolderNames = TxtExcludeFolders.Text.Split(new[] { ',', ';', '，' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        Result.ExcludeHiddenFiles = ChkExcludeHidden.IsChecked == true;
        Result.ExcludeSystemFiles = ChkExcludeSystem.IsChecked == true;
        Result.ExcludeTempFiles = ChkExcludeTemp.IsChecked == true;
        Result.WatchEnabled = ChkWatchEnabled.IsChecked == true;
        Result.AutoStart = ChkAutoStart.IsChecked == true;
        Result.MinimizeToTrayOnClose = ChkMinimizeToTray.IsChecked == true;

        DialogResult = true;
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}