using System.Windows;
using System.Windows.Controls;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

internal sealed class DailyReviewWindow : Window
{
    private readonly AppRuntime _runtime;
    private readonly StackPanel _body = new() { Margin = new Thickness(0, 0, 10, 0) };
    private readonly StackPanel _footer = new();
    private readonly WrapPanel _actions = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 4) };
    internal DateTime Day { get; }
    internal bool WrapUp { get; }

    internal DailyReviewWindow(AppRuntime runtime, DateTime now, bool wrap)
    {
        _runtime = runtime;
        Day = now.Date;
        WrapUp = wrap;
        Title = $"{(wrap ? "每日收尾" : "每日早报")} · {Day:M月d日 ddd}";
        Width = 486; Height = 490; MinWidth = 380; MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ThemedWindows.Prepare(this);
        SetResourceReference(ForegroundProperty, "TextBrush");
        _status.SetResourceReference(TextBlock.ForegroundProperty, "WarningTextBrush");
        var root = new DockPanel { Margin = new Thickness(20, 10, 14, 12) };
        Content = root;
        DockPanel.SetDock(_footer, Dock.Bottom); root.Children.Add(_footer);
        DockPanel.SetDock(_status, Dock.Bottom); root.Children.Add(_status);
        root.Children.Add(new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Loaded += (_, _) => DesktopLayout.FitDialog(this);
        Render(now);
    }

    private void Line(string text, bool heading = false) => _body.Children.Add(new TextBlock
    {
        Text = text, FontSize = heading ? 18 : 13, FontWeight = heading ? FontWeights.SemiBold : FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, heading ? 8 : 2, 0, 8)
    });

    private static Button Add(Panel panel, string label, Action action)
    {
        var button = new Button { Content = label, Margin = new Thickness(0, 4, 6, 2), Padding = new Thickness(9, 6, 9, 6) };
        button.Click += (_, _) => action();
        panel.Children.Add(button);
        return button;
    }

    private void Render(DateTime now)
    {
        _status.Text = "";
        _footer.Children.Clear();
        _actions.Children.Clear();
        _body.Children.Clear();
        var active = _runtime.State.Tasks.Where(t => !t.IsDeleted && !t.IsCompleted).ToList();
        if (WrapUp) RenderWrapUp(active);
        else
        {
            var suggestions = TaskQueryService.DaySuggestions(active, now).Take(_runtime.State.Settings.DaySuggestionLimit).ToList();
            Line($"今日待办 {active.Count(t => TaskQueryService.IsToday(t, Day))} 项 · 已安排 {active.Count(t => t.Plan?.Date == Day)} 项", true);
            Line($"今天截止 {active.Count(t => t.DueDate == Day)} · 逾期 {active.Count(t => t.DueDate < Day)} · 昨日未完成 {active.Count(t => t.Plan?.Date == Day.AddDays(-1))}");
            var follow = active.Where(t => t.FollowUp?.At.Date <= Day).OrderBy(t => t.FollowUp!.At).ToList();
            Line($"需要跟进 {follow.Count} 项 · 建议优先处理 {suggestions.Count} 项");
            foreach (var (task, reason) in suggestions)
            {
                var plan = task.Plan;
                var row = new DockPanel();
                var join = Add(row, "加入今天", () =>
                {
                    if (DateTime.Today != Day) { _status.Text = "日期已变化，请重新打开早报。"; return; }
                    if (task.Plan != plan || !TaskQueryService.IsDaySuggestion(task, DateTime.Now) || !_runtime.State.Tasks.Contains(task))
                    { _status.Text = "事项已变更，请刷新早报后重新选择。"; return; }
                    if (_runtime.SetDayPlan(task, Day, task.Plan?.StartMinute, task.Plan?.Minutes ?? 30)) Render(DateTime.Now);
                    else _status.Text = _runtime.Notice;
                });
                DockPanel.SetDock(join, Dock.Right);
                row.Children.Add(new TextBlock { Text = $"{reason} · {task.Title}", TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
                _body.Children.Add(row);
            }
            if (follow.Count > 0) Line("跟进清单", true);
            foreach (var task in follow) Line($"{task.FollowUp!.At:M/d HH:mm} · {task.Title} · {task.FollowUp.Reason}");
            TaskList("截止与逾期", active.Where(t => t.DueDate <= Day).OrderBy(t => t.DueDate), t => $"{t.DueDate:M/d} · {t.Title}");
            TaskList("昨日未完成", active.Where(t => t.Plan?.Date == Day.AddDays(-1)), t => t.Title);
            Add(_actions, "打开今日工作", () => { Close(); _runtime.WidgetWindow?.ShowPersonalView("today"); });
        }
        Add(_actions, "刷新", () =>
        {
            if (Day != DateTime.Today) { _status.Text = "日期已变化，请重新打开。"; return; }
            _status.Text = "";
            Render(DateTime.Now);
        });
        Add(_actions, "稍后处理", Close).IsCancel = true;
        _footer.Children.Add(_actions);
    }

    private void TaskList(string heading, IEnumerable<TodoTask> tasks, Func<TodoTask, string> label)
    {
        var list = tasks.ToList();
        if (list.Count == 0) return;
        var group = new Expander { Header = $"{heading} · {list.Count} 项", Margin = new Thickness(0, 4, 0, 8) };
        group.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        group.Expanded += (_, _) =>
        {
            if (group.Content is not null) return;
            var panel = new StackPanel { Margin = new Thickness(18, 6, 0, 0) };
            foreach (var task in list)
                panel.Children.Add(new TextBlock { Text = label(task), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            group.Content = panel;
        };
        _body.Children.Add(group);
    }

    private void RenderWrapUp(List<TodoTask> active)
    {
        var completed = _runtime.State.Tasks.Where(t => !t.IsDeleted && t.IsCompleted && t.CompletedAt?.Date == Day)
            .OrderByDescending(t => t.CompletedAt).ToList();
        var carry = TaskQueryService.SortToday(active.Where(t => AppRuntime.CanCarry(t, Day)), Day).ToList();
        Line($"今天完成 {completed.Count} 项 · 专注 {FocusDuration.FormatClock(_runtime.TodayFocusSeconds(Day))}", true);
        TaskList("查看已完成", completed, t => $"{t.CompletedAt:HH:mm} · {t.Title}");
        Line($"待安排 {carry.Count} 项（含以前未完成的计划）。勾选后只调整工作日，保留时段、截止日、提醒和重复规则。");
        var choices = new List<(CheckBox Check, TodoTask Task, DayPlan? Plan)>();
        if (carry.Count == 0) return;
        var all = new CheckBox { Content = "全选", Margin = new Thickness(0, 6, 0, 8) };
        all.Click += (_, _) => { foreach (var item in choices) item.Check.IsChecked = all.IsChecked; };
        _body.Children.Add(all);
        foreach (var task in carry)
        {
            var detail = task.Plan is { } p ? $"{p.Date:M/d} {p.TimeLabel}" : "未安排";
            if (task.DueDate.HasValue) detail += $" · {task.DueDate:M/d} 截止";
            if (task.FollowUp is { } f) detail += $" · {f.At:M/d HH:mm} 跟进";
            var check = new CheckBox { Tag = task, Content = new TextBlock { Text = $"{task.Title}\n{detail}", TextWrapping = TextWrapping.Wrap },
                Margin = new Thickness(0, 3, 0, 8) };
            check.Click += (_, _) => all.IsChecked = choices.All(c => c.Check.IsChecked == true);
            choices.Add((check, task, task.Plan));
            _body.Children.Add(check);
        }
        void Schedule(DateTime target)
        {
            var selected = choices.Where(c => c.Check.IsChecked == true).Select(c => (c.Task, c.Plan)).ToArray();
            if (_runtime.CarryTasks(selected, Day, target) is { } error) { _status.Text = error; return; }
            Render(DateTime.Now);
            _status.Text = $"已安排 {selected.Length} 项到 {target:M/d}" + (_runtime.HasUnsavedChanges ? " · 写入失败，将自动重试" : "");
        }
        var schedule = new WrapPanel();
        _footer.Children.Add(schedule);
        Add(schedule, "安排到明天", () => Schedule(Day.AddDays(1)));
        var date = new DatePicker { SelectedDate = Day.AddDays(1), DisplayDateStart = Day.AddDays(1), Width = 150, Margin = new Thickness(0, 4, 6, 0) };
        schedule.Children.Add(date);
        Add(schedule, "按所选日期安排", () =>
        {
            if (date.SelectedDate is { } day) Schedule(day);
            else _status.Text = "请先选择日期。";
        });
    }
}
