using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;

namespace MirrorSync;

public sealed partial class InfoWindow : Window
{
    /// <summary>"使用说明"模式</summary>
    public InfoWindow(Window owner)
    {
        InitializeComponent();
        Owner = owner;
        TxtHeader.Text = "使用说明";
        TxtSubtitle.Text = "MirrorSync 双向同步工具 — 操作指南";
        BuildHelpContent();
    }

    /// <summary>"关于"模式</summary>
    public InfoWindow(Window owner, bool isAbout)
    {
        InitializeComponent();
        Owner = owner;
        TxtHeader.Text = "关于 MirrorSync";
        TxtSubtitle.Text = "MirrorSync 双向同步工具 — 版本信息";
        BuildAboutContent();
    }

    private void AddSection(string title)
    {
        ContentPanel.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("SectionTitle") });
    }

    private void AddBody(string text)
    {
        ContentPanel.Children.Add(new TextBlock { Text = text, Style = (Style)FindResource("BodyText") });
    }

    private void AddBullet(string text)
    {
        var tb = new TextBlock { Text = "•  " + text, Style = (Style)FindResource("BodyText"), Margin = new Thickness(10, 1, 0, 1) };
        ContentPanel.Children.Add(tb);
    }

    private void AddCode(string text)
    {
        var tb = new TextBlock { Text = text, Style = (Style)FindResource("CodeText") };
        ContentPanel.Children.Add(tb);
    }

    private void BuildHelpContent()
    {
        AddSection("快速开始");
        AddBody("运行 MirrorSync.exe 后，按以下步骤操作：");
        AddBody("1. 点工具栏「⚙ 设置」填写 A 盘和 B 盘的路径，按需调整策略，点「保存」。");
        AddBody("2. 程序自动开始实时监控（顶部状态徽章显示「监控中」）。");
        AddBody("3. 任意一侧新建/修改/重命名/删除文件，会实时同步到另一侧。");
        AddBody("4. 也可点「⟳ 立即同步」手动执行全量同步（同步时显示进度条）。");
        AddBody("5. 关闭窗口默认最小化到系统托盘，双击托盘图标恢复。");

        AddSection("命令行模式");
        AddBody("适用于自动化脚本或批量同步：");
        AddCode("MirrorSync.exe --sync-once --path-a \"D:\\A\" --path-b \"D:\\B\" --delete auto --conflict newest --result r.json");
        AddBody("参数说明：");
        AddBullet("--sync-once：执行一次全量同步后退出（无界面）");
        AddBullet("--path-a / --path-b：覆盖配置中的同步路径");
        AddBullet("--delete auto|prompt|never：删除策略（自动/弹窗/永不）");
        AddBullet("--conflict newest|prompt|keepboth|skip：冲突策略");
        AddBullet("--result file.json：结果写入 JSON（exitCode/added/updated/deleted/conflicts/errors/bytes）");
        AddBody("退出码：0 成功，1 异常，2 有同步错误。");

        AddSection("删除策略");
        AddBullet("弹窗确认（默认）：检测到删除时弹窗，可逐个确认或「全部删除/全部保留」");
        AddBullet("自动同步删除：两侧保持一致，删了即删");
        AddBullet("永不删除：只增不删，纯备份");

        AddSection("冲突策略");
        AddBullet("弹窗询问（默认）：弹窗选择 A 覆盖 B / B 覆盖 A / 保留双方副本 / 跳过");
        AddBullet("最新时间优先：自动用修改时间更新的覆盖另一侧");
        AddBullet("保留双方副本：旧版本重命名为「名称_冲突_时间戳.扩展名」");
        AddBullet("跳过：不动，记入日志，两侧状态不变时不再重复询问");

        AddSection("过滤规则");
        AddBody("支持排除指定扩展名（如 .tmp/.bak）、文件夹名（如 $RECYCLE.BIN）、隐藏文件、系统文件、常见临时文件。");

        AddSection("数据位置");
        AddBody("配置文件：%AppData%\\MirrorSync\\config.json");
        AddBody("同步清单：%AppData%\\MirrorSync\\manifest.json");
        AddBody("日志文件：%AppData%\\MirrorSync\\logs\\yyyyMMdd.log（保留 7 天）");
        AddBody("崩溃日志：%AppData%\\MirrorSync\\crash.log");
    }

    private void BuildAboutContent()
    {
        // 标题区
        var header = new TextBlock
        {
            Text = "MirrorSync 双向同步工具",
            FontSize = 20,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x2D, 0x6C, 0xDF)),
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 8, 0, 4),
        };
        ContentPanel.Children.Add(header);

        var sub = new TextBlock
        {
            Text = "基于 .NET 6 (WPF) 的 Windows 双向文件同步软件",
            FontSize = 12.5,
            Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 16),
        };
        ContentPanel.Children.Add(sub);

        // 关于图片：自适应界面大小（最大 200px，等比缩放居中）
        try
        {
            var imgPath = Path.Combine(AppContext.BaseDirectory, "Assets", "about.png");
            if (File.Exists(imgPath))
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.UriSource = new Uri(imgPath, UriKind.Absolute);
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.EndInit();
                bi.Freeze();
                var img = new Image
                {
                    Source = bi,
                    MaxWidth = 200,
                    MaxHeight = 200,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 16),
                };
                ContentPanel.Children.Add(img);
            }
        }
        catch (Exception)
        {
            // 图片资源缺失时不影响关于窗口其他内容
        }

        AddSection("版本信息");
        AddBody($"版本：{System.Reflection.Assembly.GetExecutingAssembly().GetName().Version}");
        AddBody("作者：ZYF");
        AddBody("技术：DSH + DSv4f");
        AddBody("运行时：.NET 6.0 (WindowsDesktop)");
        AddBody("目标平台：Windows 11 / 10 (AMD64)");
        AddBody("编译配置：Release");

        AddSection("技术栈");
        AddBullet("语言：C# 10");
        AddBullet("框架：WPF + WinForms (NotifyIcon, FolderBrowserDialog)");
        AddBullet("同步引擎：FileSystemWatcher + 全量扫描对比");
        AddBullet("清单持久化：JSON (manifest.json)");
        AddBullet("日志：界面实时显示 + 文件回滚（保留 7 天）");

        AddSection("功能特性");
        AddBullet("双向实时同步 + 手动全量同步");
        AddBullet("冲突检测（修改时间 + 大小 + 可选 SHA-256 哈希）");
        AddBullet("删除检测（通过清单追踪历史状态）");
        AddBullet("弹窗确认 / 自动 / 永不 策略可选");
        AddBullet("自定义过滤规则（扩展名/文件夹名/隐藏/系统/临时）");
        AddBullet("系统托盘常驻 + 开机自启");
        AddBullet("命令行模式（自动化脚本）");

        AddSection("项目结构");
        AddCode("MirrorSync/\n├── App.xaml(.cs)          # 入口 + headless 模式\n├── MainWindow.xaml(.cs)   # 主界面\n├── SettingsWindow.xaml(.cs)# 设置\n├── InfoWindow.xaml(.cs)    # 使用说明/关于\n├── Models/\n│   ├── AppConfig.cs\n│   └── SyncModels.cs\n└── Services/\n    ├── SyncEngine.cs\n    ├── FileWatcherService.cs\n    ├── ConfigService.cs\n    ├── LogService.cs\n    ├── Filter.cs\n    ├── AutoStartService.cs\n    ├── TrayIconService.cs\n    └── PromptDialogs.cs");
    }

    private void Close_Click(object? sender, RoutedEventArgs e)
    {
        Close();
    }
}