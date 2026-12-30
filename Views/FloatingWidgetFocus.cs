using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

public partial class FloatingWidgetWindow
{
    private static readonly SolidColorBrush FocusRunningBrush = CreateFrozenBrush(42, 157, 143);
    private static readonly SolidColorBrush FocusPausedBrush = CreateFrozenBrush(186, 134, 42);

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void Runtime_FocusChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(RefreshFocusBar);
            return;
        }
        RefreshFocusBar();
    }

    private void RefreshFocusBar()
    {
        if (FocusBar is null) return;
        if (!_runtime.IsFocusActive || _runtime.FocusedTask is not { } task)
        {
            FocusBar.Visibility = Visibility.Collapsed;
            FocusCompleteButton.ContextMenu = null;
            return;
        }

        FocusBar.Visibility = Visibility.Visible;
        var running = _runtime.IsFocusRunning;
        FocusIndicator.Fill = running ? FocusRunningBrush : FocusPausedBrush;
        var next = task.NextStep;
        FocusTitleButton.Content = next?.Title ?? task.Title;
        FocusTitleButton.ToolTip = next is null ? $"正在专注：{task.Title}（点击打开详情）" : $"{task.Title} · 下一步：{next.Title}";
        var label = next is null ? "保存耗时并完成当前待办" : $"完成下一步：{next.Title}（右键完成整个待办）";
        FocusCompleteButton.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(FocusCompleteButton, label);
        if (next is null) FocusCompleteButton.ContextMenu = null;
        else if (FocusCompleteButton.ContextMenu?.Tag != task)
        {
            var menu = new ContextMenu { Tag = task };
            var item = new MenuItem { Header = "完成整个待办" };
            item.Click += (_, _) =>
            {
                if (_runtime.FocusedTask == task) _runtime.ToggleTaskCompleted(task, true);
            };
            menu.Items.Add(item);
            FocusCompleteButton.ContextMenu = menu;
        }
        var clock = FocusDuration.FormatClock(_runtime.FocusDisplaySeconds);
        FocusClockButton.Content = _runtime.FocusIsCountdown ? clock : "+" + clock;
        var liveTotal = _runtime.GetLiveTrackedSeconds(task);
        FocusMetaText.Text = liveTotal > 0
            ? $"{(running ? "专注中" : "已暂停")} · 累计 {FocusDuration.FormatCompact(liveTotal)}"
            : running ? "专注中 · 点击时长可切换预设" : "已暂停 · 进度已保存";
        FocusPauseButton.Content = running ? "暂停" : "继续";
        FocusPauseButton.ToolTip = running ? "暂停专注并立即保存已计时长" : "继续当前专注计时";
    }

    private void FocusTitle_Click(object sender, RoutedEventArgs e)
    {
        if (_runtime.FocusedTask is { } task) _runtime.ShowTaskDetails(task);
        e.Handled = true;
    }

    private void FocusClock_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        foreach (var (minutes, label) in AppRuntime.FocusPresets)
        {
            var presetMinutes = minutes;
            var selected = presetMinutes.HasValue
                ? _runtime.FocusIsCountdown && _runtime.FocusTargetSeconds == presetMinutes.Value * 60
                : !_runtime.FocusIsCountdown;
            var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = selected };
            item.Click += (_, _) => _runtime.SetFocusDuration(presetMinutes);
            menu.Items.Add(item);
        }
        menu.PlacementTarget = FocusClockButton;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void FocusPause_Click(object sender, RoutedEventArgs e)
    {
        _runtime.ToggleFocusPause();
        e.Handled = true;
    }

    private void FocusComplete_Click(object sender, RoutedEventArgs e)
    {
        _runtime.CompleteFocusedTask();
        e.Handled = true;
    }

    private void FocusStop_Click(object sender, RoutedEventArgs e)
    {
        _runtime.StopFocus();
        e.Handled = true;
    }
}
