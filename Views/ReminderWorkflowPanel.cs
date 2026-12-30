using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using DeskTodoWidget.Models;

namespace DeskTodoWidget.Views;

internal sealed class ReminderWorkflowPanel : StackPanel
{
    private readonly CheckBox _graded, _focus, _urgent, _work, _rest, _morning, _wrap;
    private readonly TextBox _start, _end, _breakStart, _breakEnd, _morningAt, _wrapAt;
    private readonly ComboBox _low, _normal, _high, _urgentLevel;

    internal ReminderWorkflowPanel(ReminderPreferences options)
    {
        Margin = new Thickness(0, 12, 0, 4);
        var modes = Group("分级提醒");
        _graded = Toggle(modes, "按事项优先级选择提醒方式", options.UsePriority);
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        modes.Children.Add(grid);
        _low = Level(grid, "低", options.LowAlert);
        _normal = Level(grid, "普通", options.NormalAlert);
        _high = Level(grid, "高", options.HighAlert);
        _urgentLevel = Level(grid, "紧急", options.UrgentAlert);
        grid.IsEnabled = _graded.IsChecked == true;
        _graded.Click += (_, _) => grid.IsEnabled = _graded.IsChecked == true;
        Hint(modes, "全部提醒都会保留在待处理列表。关闭分级时沿用原有通知、弹窗和媒体设置。声音、动画及高亮还需打开下方对应开关。");

        var quiet = Group("免打扰");
        _focus = Toggle(quiet, "专注计时运行时自动免打扰", options.QuietDuringFocus);
        _urgent = Toggle(quiet, "紧急事项可以打断免打扰", options.UrgentBypass);
        (_work, _start, _end) = Interval(quiet, "仅工作时段提醒", options.QuietOutsideWork, options.WorkStart, options.WorkEnd);
        (_rest, _breakStart, _breakEnd) = Interval(quiet, "休息时段免打扰", options.QuietDuringBreak, options.BreakStart, options.BreakEnd);
        Hint(quiet, "使用 24 小时制，时段可跨午夜。免打扰结束后合并显示待处理提醒，不补播声音和动画。");

        var daily = Group("每日早报与收尾");
        (_morning, _morningAt) = DailyTime(daily, "自动显示早报", options.MorningEnabled, options.MorningMinute);
        (_wrap, _wrapAt) = DailyTime(daily, "自动显示收尾", options.WrapUpEnabled, options.WrapUpMinute);
        Hint(daily, "每天到点后首次运行时显示，免打扰期间暂缓。错过早报且已到收尾时间时只显示收尾。右键「今日工作」随时查看。");
    }

    private StackPanel Group(string label)
    {
        var panel = new StackPanel { Margin = new Thickness(12, 6, 0, 10) };
        var section = new Expander { Header = label, Content = panel, Margin = new Thickness(0, 6, 0, 6) };
        section.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        Children.Add(section);
        return panel;
    }

    private static void Hint(Panel panel, string label) =>
        panel.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 2) });

    private static CheckBox Toggle(Panel parent, string label, bool value)
    {
        var check = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, 5, 12, 6), VerticalAlignment = VerticalAlignment.Center };
        parent.Children.Add(check);
        return check;
    }

    private static ComboBox Level(Panel parent, string label, AlertLevel level)
    {
        var row = new StackPanel { Margin = new Thickness(0, 4, 10, 4) };
        parent.Children.Add(row);
        row.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 4) });
        var box = new ComboBox { ItemsSource = new[] { "仅悬浮窗提示", "Windows 静默通知", "通知＋弹窗", "通知＋弹窗＋声音与动画" }, SelectedIndex = (int)level };
        AutomationProperties.SetName(box, label + "优先级提醒");
        row.Children.Add(box);
        return box;
    }

    private static TextBox Clock(Panel panel, string label, int minute)
    {
        var box = new TextBox { Text = $"{minute / 60:00}:{minute % 60:00}", Width = 88, MinHeight = 32,
            Padding = new Thickness(4, 0, 4, 0), TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 3, 0, 3) };
        AutomationProperties.SetName(box, label);
        panel.Children.Add(box);
        return box;
    }

    private static (CheckBox, TextBox, TextBox) Interval(Panel panel, string label, bool enabled, int start, int end)
    {
        var row = new WrapPanel();
        panel.Children.Add(row);
        var check = Toggle(row, label, enabled);
        var from = Clock(row, label + "开始", start);
        row.Children.Add(new TextBlock { Text = " 至 ", VerticalAlignment = VerticalAlignment.Center });
        return (check, from, Clock(row, label + "结束", end));
    }

    private static (CheckBox, TextBox) DailyTime(Panel panel, string label, bool enabled, int time)
    {
        var row = new WrapPanel();
        panel.Children.Add(row);
        return (Toggle(row, label, enabled), Clock(row, label, time));
    }

    internal string? ReadInto(ReminderPreferences options)
    {
        var times = new List<int>();
        foreach (var box in new[] { _start, _end, _breakStart, _breakEnd, _morningAt, _wrapAt })
        {
            if (!TimeOnly.TryParseExact(box.Text.Trim(), ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                return $"{AutomationProperties.GetName(box)}：请输入 09:30 这样的时间。";
            times.Add(time.Hour * 60 + time.Minute);
        }
        if (_work.IsChecked == true && times[0] == times[1] || _rest.IsChecked == true && times[2] == times[3])
            return "工作和休息时段的开始与结束不能相同。";
        if (_morning.IsChecked == true && _wrap.IsChecked == true && times[4] >= times[5])
            return "早报时间应早于收尾时间。";
        options.UsePriority = _graded.IsChecked == true;
        options.LowAlert = (AlertLevel)_low.SelectedIndex;
        options.NormalAlert = (AlertLevel)_normal.SelectedIndex;
        options.HighAlert = (AlertLevel)_high.SelectedIndex;
        options.UrgentAlert = (AlertLevel)_urgentLevel.SelectedIndex;
        options.QuietDuringFocus = _focus.IsChecked == true;
        options.UrgentBypass = _urgent.IsChecked == true;
        options.QuietOutsideWork = _work.IsChecked == true;
        options.QuietDuringBreak = _rest.IsChecked == true;
        options.MorningEnabled = _morning.IsChecked == true;
        options.WrapUpEnabled = _wrap.IsChecked == true;
        (options.WorkStart, options.WorkEnd, options.BreakStart, options.BreakEnd, options.MorningMinute, options.WrapUpMinute)
            = (times[0], times[1], times[2], times[3], times[4], times[5]);
        return null;
    }
}
