using System.Windows;
using System.Windows.Controls;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

public partial class FloatingWidgetWindow
{
    private bool IsMyDay => !CalendarEnabled && _runtime.State.Settings.WidgetView is "myday" or "today";
    private bool _deadlinesOpen;
    private bool? _suggestionsOpen;
    private Guid? _dayCandidate;
    private sealed record DayCandidate(TodoTask? Task, string Label);

    private static string DayLabel(TodoTask task, DateTime today)
    {
        var label = "";
        if (task.Plan is { } plan)
        {
            if (plan.Date == today)
            {
                label = plan.Pinned ? "置顶" : "计划";
                if (plan.StartMinute.HasValue) label += $" {plan.TimeLabel}";
                label += " · ";
            }
            else if (plan.Date > today) label = $"计划 {plan.Date:M/d} · ";
        }
        if (task.StartDate == today) label += "今天开始 · ";
        if (task.ReminderAt?.Date == today) label += $"{task.ReminderAt:HH:mm} 提醒 · ";
        return label.TrimEnd(' ', '·');
    }

    private void TodayWork_Click(object sender, RoutedEventArgs e)
    {
        FilterExpander.IsExpanded = false;
        ShowPersonalView("today");
    }

    internal void ShowPersonalView(string view)
    {
        _personalOpen = true;
        _returnCaptureFocus = null;
        _quickOpen = _settingsOpen = _shortcutsOpen = false;
        _runtime.State.Settings.WidgetView = view;
        _listVisibleLimit = 12;
        _runtime.State.Settings.WidgetProjectFilter = "";
        WidgetSearchBox.Clear();
        WidgetSearchPanel.Visibility = Visibility.Collapsed;
        _runtime.State.Settings.CalendarModeEnabled = false;
        _runtime.SetWidgetVisibility(true);
        _runtime.SaveAndRefresh();
        Activate();
    }

    private void AddPlanningActions(ContextMenu menu, TodoTask task)
    {
        if (task.IsCompleted || task.IsDeleted) return;
        void Add(string label, Action action)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        if (task.Plan?.Date != DateTime.Today)
            Add("加入今天", () => _runtime.PlanForDay(task, DateTime.Today));
        Add("安排到明天（保留截止日）", () => _runtime.PlanForDay(task, DateTime.Today.AddDays(1)));
        Add(task.FollowUp is null ? "等待反馈…" : "修改跟进…", () => _runtime.EditFollowUp(this, task));
        if (task.FollowUp is not null) Add("结束等待", () => _runtime.SetFollowUp(task, null));
        if (task.Plan is { } plan)
        {
            Add(plan.Pinned ? "取消计划置顶" : "置顶工作计划", () => _runtime.TogglePlanPin(task));
            Add("在计划中上移", () => _runtime.MoveInDayPlan(task, -1));
            Add("在计划中下移", () => _runtime.MoveInDayPlan(task, 1));
            Add("移出工作计划", () => _runtime.ClearDayPlan(task));
        }
        if (task.NeedsTriage) Add("已整理，保留在全部待办", () => _runtime.FinishTriage(task));
        if (task.NextStep is not null) Add("完成整个待办", () => _runtime.ToggleTaskCompleted(task, true));
        menu.Items.Add(new Separator());
    }

    private void RefreshDayActions()
    {
        DayActionsPanel.Children.Clear();
        DayActionsPanel.Visibility = IsMyDay ? Visibility.Visible : Visibility.Collapsed;
        if (!IsMyDay) return;
        var today = DateTime.Today;
        var active = _runtime.State.Tasks.Where(task => !task.IsDeleted && !task.IsCompleted && task.ShowOnWidget).ToList();
        // A real deadline must still be visible if the user has picked a different project or plan.
        var due = active.Where(task => task.DueDate?.Date <= today).ToList();
        if (due.Count > 0)
        {
            var overdue = due.Count(t => t.DueDate < today);
            var deadlines = new Expander { Header = $"全部截止提示 · 今天 {due.Count - overdue} / 逾期 {overdue}",
                IsExpanded = _deadlinesOpen, Margin = new Thickness(0, 3, 0, 5) };
            deadlines.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            void Populate()
            {
                if (deadlines.Content is not null) return;
                var rows = new StackPanel();
                rows.Children.Add(Body("只调整工作计划，截止日和提醒保持不变。", false));
                AddPagedTasks(rows, due.OrderBy(t => t.DueDate).ToArray(), task => DeadlineRow(task, today));
                deadlines.Content = new ScrollViewer { Content = rows, MaxHeight = 200, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            }
            deadlines.Expanded += (_, _) => { _deadlinesOpen = true; Populate(); };
            deadlines.Collapsed += (_, _) => _deadlinesOpen = false;
            if (_deadlinesOpen) Populate();
            DayActionsPanel.Children.Add(deadlines);
        }
        var available = ApplyWidgetNarrowing(active).Where(t => t.Plan?.Date != today);
        if (!available.Any()) return;
        var height = _runtime.State.Settings.WidgetHeight;
        var suggestions = new Expander
        {
            Header = "推荐与手选",
            IsExpanded = _suggestionsOpen ?? ((height == 0 || height >= 480) && !active.Any(t => t.Plan?.Date == today)),
            Margin = new Thickness(0, 2, 0, 4)
        };
        suggestions.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        void PopulateSuggestions()
        {
            if (suggestions.Content is null) BuildDaySuggestions(suggestions, available.ToList());
        }
        suggestions.Expanded += (_, _) => { _suggestionsOpen = true; PopulateSuggestions(); };
        suggestions.Collapsed += (_, _) => _suggestionsOpen = false;
        if (suggestions.IsExpanded) PopulateSuggestions();
        DayActionsPanel.Children.Add(suggestions);
    }

    private void AddPagedTasks(StackPanel rows, IReadOnlyList<TodoTask> tasks, Func<TodoTask, UIElement> createRow)
    {
        var shown = 0;
        Button? more = null;
        void ShowMore()
        {
            if (more is not null) rows.Children.Remove(more);
            var end = Math.Min(shown + 20, tasks.Count);
            while (shown < end) rows.Children.Add(createRow(tasks[shown++]));
            if (shown >= tasks.Count) return;
            more ??= CalendarButton("", ShowMore);
            more.Content = $"继续显示（还有 {tasks.Count - shown} 项）";
            rows.Children.Add(more);
        }
        ShowMore();
    }

    private DockPanel DeadlineRow(TodoTask task, DateTime today)
    {
        var row = new DockPanel();
        foreach (var (offset, label) in new[] { (1, "明天做"), (0, "今天做") })
        {
            var button = CalendarButton(label, () => _runtime.PlanForDay(task, DateTime.Today.AddDays(offset)));
            button.IsEnabled = task.Plan?.Date != today.AddDays(offset);
            HighlightDueChip(button, !button.IsEnabled);
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(button);
        }
        row.Children.Add(DayTaskButton(task, $"{task.DueDate:M/d} · {task.Title}", () => _runtime.ShowTaskDetails(task)));
        return row;
    }

    private void BuildDaySuggestions(Expander suggestions, List<TodoTask> available)
    {
        var limit = _runtime.State.Settings.DaySuggestionLimit;
        var suggested = TaskQueryService.DaySuggestions(available, DateTime.Now).Take(limit).ToList();
        var recommendations = suggested.Select(s => s.Task).ToHashSet();
        var candidates = suggested.Select(s => new DayCandidate(s.Task, $"建议 · {s.Reason} · {s.Task.Title}"))
            .Concat(available.Where(t => !recommendations.Contains(t)).OrderBy(t => t.Title)
                .Select(t => new DayCandidate(t, (t.Plan is { } p ? $"原计划 {p.Date:M/d} · " : "") + t.Title))).ToList();
        candidates.Insert(0, new(null, "手动挑选待办…"));
        var panel = new StackPanel();
        var controls = new WrapPanel();
        controls.Children.Add(Body("最多推荐", false));
        foreach (var count in new[] { 3, 4, 5 })
        {
            var size = CalendarButton($"{count} 条", () =>
            {
                _runtime.State.Settings.DaySuggestionLimit = count;
                _runtime.SaveAndRefresh();
            });
            size.Padding = new Thickness(8, 2, 8, 2);
            HighlightDueChip(size, count == limit);
            controls.Children.Add(size);
        }
        panel.Children.Add(controls);
        foreach (var (task, reason) in suggested)
        {
            var button = DayTaskButton(task, $"＋ {reason} · {task.Title}", () => _runtime.PlanForDay(task, DateTime.Today));
            button.ToolTip = $"加入今天：{task.Title}（{reason}）";
            panel.Children.Add(button);
        }
        var picker = new ComboBox { MinHeight = 30, MinWidth = 100, ToolTip = "手动挑选，已有计划将移到今天",
            ItemsSource = candidates, DisplayMemberPath = nameof(DayCandidate.Label), SelectedValuePath = nameof(DayCandidate.Task),
            SelectedIndex = Math.Max(0, candidates.FindIndex(c => c.Task?.Id == _dayCandidate)) };
        System.Windows.Automation.AutomationProperties.SetName(picker, "手选今天的工作");
        var add = CalendarButton("加入今天", () =>
        {
            if (picker.SelectedItem is DayCandidate { Task: { } task }) _runtime.PlanForDay(task, DateTime.Today);
        });
        add.IsEnabled = picker.SelectedIndex > 0;
        picker.SelectionChanged += (_, _) =>
        {
            _dayCandidate = (picker.SelectedItem as DayCandidate)?.Task?.Id;
            add.IsEnabled = _dayCandidate.HasValue;
        };
        var bar = new DockPanel();
        DockPanel.SetDock(add, Dock.Right);
        bar.Children.Add(add);
        bar.Children.Add(picker);
        panel.Children.Add(bar);
        suggestions.Header = suggested.Count == 0 ? "手选今天的工作" : $"推荐 {suggested.Count} 项 · 点 ＋ 加入或手选";
        suggestions.Content = panel;
    }

    private Button DayTaskButton(TodoTask task, string label, Action action)
    {
        var button = CalendarButton(label, action);
        button.Tag = task;
        button.Content = new TextBlock { Text = label.ReplaceLineEndings(" "), TextTrimming = TextTrimming.CharacterEllipsis };
        button.ToolTip = task.Title;
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        button.Padding = new Thickness(6, 4, 6, 4);
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        return button;
    }

    private void EnablePlanDrop(Border row, TodoTask target)
    {
        row.AllowDrop = true;
        var normalBorder = row.BorderThickness;
        row.DragLeave += (_, _) => row.BorderThickness = normalBorder;
        void Handle(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(typeof(TodoTask))) return;
            e.Handled = true;
            e.Effects = DragDropEffects.None;
            row.BorderThickness = normalBorder;
            if (!IsMyDay || target.Plan?.Date != DateTime.Today
                || e.Data.GetData(typeof(TodoTask)) is not TodoTask task || task == target
                || task.Plan?.Date != target.Plan.Date || task.Plan.Pinned != target.Plan.Pinned
                || task.IsCompleted || task.IsDeleted || !_runtime.State.Tasks.Contains(task)) return;
            var after = e.GetPosition(row).Y > row.ActualHeight / 2;
            if (e.RoutedEvent == DragDrop.DropEvent)
            {
                if (!_runtime.ReorderPlan(task, target, after)) return;
            }
            else row.BorderThickness = new Thickness(normalBorder.Left, after ? 1 : 3, normalBorder.Right, after ? 3 : 1);
            e.Effects = DragDropEffects.Move;
        }
        row.DragOver += Handle;
        row.Drop += Handle;
    }
}
