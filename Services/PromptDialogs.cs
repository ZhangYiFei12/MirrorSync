using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MirrorSync.Models;

namespace MirrorSync.Services;

/// <summary>
/// 同步决策回调的 UI 实现：把引擎线程的请求调度到 UI 线程弹窗询问。
/// </summary>
public sealed class UiDecisionHandler : ISyncDecisionHandler
{
    private readonly Window _owner;

    public UiDecisionHandler(Window owner) => _owner = owner;

    public Task<ConflictDecision> ResolveConflictAsync(ConflictInfo info, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return Task.FromResult(ConflictDecision.Skip);
        // 已位于 UI 线程则直接执行，避免 InvokeAsync 等待自身造成死锁
        if (_owner.Dispatcher.CheckAccess())
            return Task.FromResult(PromptDialogs.Conflict(_owner, info));
        return _owner.Dispatcher.InvokeAsync(() => PromptDialogs.Conflict(_owner, info)).Task;
    }

    public Task<DeleteDecision> ResolveDeleteAsync(DeleteInfo info, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return Task.FromResult(DeleteDecision.Keep);
        if (_owner.Dispatcher.CheckAccess())
            return Task.FromResult(PromptDialogs.Delete(_owner, info));
        return _owner.Dispatcher.InvokeAsync(() => PromptDialogs.Delete(_owner, info)).Task;
    }
}

/// <summary>轻量弹窗：冲突四选一、删除四选一。</summary>
public static class PromptDialogs
{
    public static ConflictDecision Conflict(Window owner, ConflictInfo info)
    {
        var title = "文件冲突";
        var message =
            $"两侧文件都被修改且内容不同：\n\n{info.RelPath}\n\n" +
            $"A 侧: 修改于 {info.MetaA?.MtimeUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}, {info.MetaA?.Size} 字节\n" +
            $"B 侧: 修改于 {info.MetaB?.MtimeUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}, {info.MetaB?.Size} 字节\n\n" +
            "请选择处理方式：";

        return (ConflictDecision)ShowChoice(owner, title, message, new[]
        {
            ("以 A 覆盖 B", ConflictDecision.OverwriteWithA),
            ("以 B 覆盖 A", ConflictDecision.OverwriteWithB),
            ("保留双方副本", ConflictDecision.KeepBoth),
            ("跳过", ConflictDecision.Skip),
        });
    }

    public static DeleteDecision Delete(Window owner, DeleteInfo info)
    {
        var sideName = info.DeletedOn == Side.A ? "A" : "B";
        var title = "检测到删除";
        var message =
            $"检测到文件在 {sideName} 侧被删除：\n\n{info.RelPath}\n\n" +
            $"是否同步删除另一侧的对应文件？";

        return (DeleteDecision)ShowChoice(owner, title, message, new[]
        {
            ("同步删除", DeleteDecision.Delete),
            ("保留（不删除）", DeleteDecision.Keep),
            ("本次会话全部同步删除", DeleteDecision.DeleteAll),
            ("本次会话全部保留", DeleteDecision.KeepAll),
        });
    }

    private static T ShowChoice<T>(Window owner, string title, string message, (string Label, T Value)[] options)
    {
        // Owner 若隐藏（如最小化到托盘），对话框定位会失效甚至出现在屏幕外，
        // 导致用户看不到也点不到、引擎无限等待。此时不用 Owner，改居中屏幕。
        bool ownerVisible = owner != null && owner.IsVisible;
        var win = new Window
        {
            Title = title,
            Width = 520,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = ownerVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Owner = ownerVisible ? owner : null,
            Topmost = true,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Background = new SolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF5)),
        };

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 16),
            FontSize = 13,
        });

        var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var (label, value) in options)
        {
            var btn = new Button
            {
                Content = label,
                MinWidth = 100,
                Margin = new Thickness(6, 0, 0, 0),
                Padding = new Thickness(10, 5, 10, 5),
            };
            var captured = value;
            btn.Click += (_, _) => { win.Tag = captured; win.DialogResult = true; };
            btnPanel.Children.Add(btn);
        }
        panel.Children.Add(btnPanel);
        win.Content = panel;

        win.ShowDialog();
        return win.Tag is T t ? t : default!;
    }
}
