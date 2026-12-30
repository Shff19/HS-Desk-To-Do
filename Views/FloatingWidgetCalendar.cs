using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

public partial class FloatingWidgetWindow
{
    private DateTime _calendarDate = DateTime.Today;
    private DateTime? _selectedCalendarDay;
    private DateTime CalendarListDate => _selectedCalendarDay ?? _calendarDate;
    private CalendarView CalendarListView => _selectedCalendarDay.HasValue ? CalendarView.Day : CurrentCalendarView;
    private int _calendarVisibleLimit = 50;
    private (CalendarView View, DateTime Anchor, int Pending, bool Quiet)? _calendarHeader;
    private readonly List<Button> _calendarCells = [];
    private Button? _openSelectedDay;
    private TextBlock? _calendarSummary;
    private MenuItem? _calendarExport;
    private bool CalendarEnabled => _runtime.State.Settings.CalendarModeEnabled;
    private CalendarView CurrentCalendarView => CalendarLayout.Parse(_runtime.State.Settings.CalendarViewMode);

    public void ShowCalendarMode() => SetCalendarMode(true, CurrentCalendarView);

    internal void SetCalendarMode(bool enabled, CalendarView view, DateTime? date = null)
    {
        // Draft values have already been captured by ConnectInlineDraft. Keep them in
        // the draft store, but do not pin an out-of-range editor into the new period.
        var saveDraft = _draftTimer.IsEnabled;
        var changedMode = CalendarEnabled != enabled || CurrentCalendarView != view;
        _draftTimer.Stop(); _editingTaskId = null; _inlineTaskEditor = null;
        _runtime.State.Settings.CalendarModeEnabled = enabled;
        _runtime.State.Settings.CalendarViewMode = view.ToString();
        if (date.HasValue) _calendarDate = date.Value.Date;
        _selectedCalendarDay = null;
        _calendarVisibleLimit = 50;
        if (changedMode) _runtime.SaveAndRefresh();
        else
        {
            if (saveDraft) _runtime.PersistState();
            Refresh();
        }
        TaskListScroll.ScrollToTop();
    }

    internal TodoTask[] CalendarTasks()
        => CalendarLayout.Tasks(_runtime.State.Tasks, CalendarListDate, CalendarListView).ToArray();

    internal void SelectCalendarDay(DateTime date)
    {
        var saveDraft = _draftTimer.IsEnabled;
        _draftTimer.Stop(); _editingTaskId = null; _inlineTaskEditor = null;
        _selectedCalendarDay = _selectedCalendarDay == date.Date ? null : date.Date;
        _calendarVisibleLimit = 50;
        if (saveDraft) _runtime.PersistState();
        RefreshTasks(RefreshCalendar());
        TaskListScroll.ScrollToTop();
    }

    internal void ToggleCalendarModeFromCommand()
        => SetCalendarMode(!CalendarEnabled, CurrentCalendarView);

    private void CalendarMode_Click(object sender, RoutedEventArgs e)
        => SetCalendarMode(!CalendarEnabled, CurrentCalendarView);

    private void ExportRange_Click(object sender, RoutedEventArgs e)
        => _runtime.ChooseCalendarExport(this, CalendarListDate, CalendarEnabled ? CalendarListView : CalendarView.All);

    private Button CalendarButton(string label, Action action)
    {
        var button = new Button { Content = label, Style = (Style)FindResource("PanelButton"), Margin = new Thickness(2), Padding = new Thickness(8, 6, 8, 6) };
        button.Click += (_, _) => action(); return button;
    }

    private TodoTask[]? RefreshCalendar()
    {
        CalendarPanel.Visibility = CalendarEnabled ? Visibility.Visible : Visibility.Collapsed;
        FilterExpander.Visibility = CalendarEnabled ? Visibility.Collapsed : Visibility.Visible;
        WidgetSummaryCard.Visibility = !CalendarEnabled && _runtime.State.Settings.WidgetSummaryVisible ? Visibility.Visible : Visibility.Collapsed;
        if (!CalendarEnabled) CalendarModeButton.ClearValue(BackgroundProperty);
        else if (_runtime.State.Settings.KeepToolbarReadable) CalendarModeButton.Background = ReadableCalendarBrush;
        else CalendarModeButton.SetResourceReference(BackgroundProperty, "WidgetHighlightBrush");
        CalendarModeButton.ToolTip = CalendarEnabled ? "返回待办列表" : "切换到日历模式";
        System.Windows.Automation.AutomationProperties.SetItemStatus(CalendarModeButton, CalendarEnabled ? "日历模式" : "待办列表");
        if (!CalendarEnabled)
        {
            if (_calendarHeader.HasValue) ClearCalendar();
            return null;
        }
        var view = CurrentCalendarView;
        // The day scheduler owns task references. Only reuse the date-based controls of other views.
        var key = (view, _calendarDate, _runtime.State.ReminderInbox.Count, _runtime.IsQuiet);
        if (view == CalendarView.Day || _calendarHeader != key)
        {
            ClearCalendar();
            BuildCalendar(view);
            _calendarHeader = key;
        }
        var tasks = CalendarTasks();
        if (_calendarCells.Count > 0) UpdateCalendarCells(view, tasks);
        _calendarExport!.ToolTip = "默认导出" + CalendarLayout.Label(CalendarListDate, CalendarListView) + "，也可选择其他范围";
        if (_openSelectedDay is not null)
            _openSelectedDay.Visibility = _selectedCalendarDay.HasValue ? Visibility.Visible : Visibility.Collapsed;
        var scope = _selectedCalendarDay.HasValue ? $"{_selectedCalendarDay:M月d日}（再次点选恢复本范围）" : "本范围";
        var hint = view is CalendarView.Week or CalendarView.Month ? " · ● 有计划 · 拖入改截止日" : "";
        _calendarSummary!.Text = $"{scope} {tasks.Length} 项 · {tasks.Count(t => !t.IsCompleted)} 项未完成{hint}";
        return tasks;
    }

    private void ClearCalendar()
    {
        _calendarHeader = null;
        _calendarCells.Clear();
        _openSelectedDay = null;
        _calendarSummary = null;
        _calendarExport = null;
        CalendarPanel.Children.Clear();
    }

    private void BuildCalendar(CalendarView view)
    {
        var title = new TextBlock { Text = "日历模式", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        var header = new DockPanel();
        if (_runtime.State.ReminderInbox.Count > 0)
        {
            var inbox = CalendarButton($"提醒 {_runtime.State.ReminderInbox.Count}", () => _runtime.PresentReminders());
            inbox.Name = "CalendarInbox";
            inbox.Padding = new Thickness(6, 3, 6, 3);
            inbox.ToolTip = PendingReminderButton.ToolTip;
            DockPanel.SetDock(inbox, Dock.Right);
            header.Children.Add(inbox);
        }
        var modes = new WrapPanel();
        modes.Children.Add(title);
        foreach (var mode in new[] { CalendarView.Day, CalendarView.Week, CalendarView.Month })
        {
            var button = CalendarButton(CalendarLayout.Name(mode), () => SetCalendarMode(true, mode));
            button.Padding = new Thickness(7, 4, 7, 4);
            button.FontWeight = mode == view ? FontWeights.Bold : FontWeights.Normal;
            if (mode == view) button.SetResourceReference(BackgroundProperty, "WidgetHighlightBrush");
            System.Windows.Automation.AutomationProperties.SetItemStatus(button, mode == view ? "已选中" : "未选中");
            modes.Children.Add(button);
        }
        var menu = new ContextMenu { Placement = PlacementMode.Bottom };
        foreach (var mode in new[] { CalendarView.Quarter, CalendarView.Year, CalendarView.All })
        {
            var item = new MenuItem { Header = CalendarLayout.Name(mode), IsChecked = mode == view };
            item.Click += (_, _) => SetCalendarMode(true, mode);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        _calendarExport = new MenuItem { Header = "导出…", Name = "CalendarExportButton" };
        _calendarExport.Click += ExportRange_Click;
        menu.Items.Add(_calendarExport);
        var extended = view is CalendarView.Quarter or CalendarView.Year or CalendarView.All;
        var more = CalendarButton(extended ? $"{CalendarLayout.Name(view)} ▾" : "更多 ▾", () => menu.IsOpen = true);
        more.Name = "CalendarMore";
        more.Padding = new Thickness(7, 4, 7, 4);
        more.ToolTip = "更多：季度、年、全部、导出";
        more.ContextMenu = menu;
        menu.PlacementTarget = more;
        if (extended) HighlightDueChip(more, true);
        modes.Children.Add(more);
        header.Children.Add(modes);
        CalendarPanel.Children.Add(header);
        var navigation = new DockPanel { Margin = new Thickness(0, 3, 0, 4) };
        if (view != CalendarView.All)
        {
            var back = CalendarButton("‹", () => SetCalendarMode(true, view, CalendarLayout.Move(_calendarDate, view, -1)));
            back.ToolTip = "上一" + CalendarLayout.Name(view); DockPanel.SetDock(back, Dock.Left); navigation.Children.Add(back);
            var next = CalendarButton("›", () => SetCalendarMode(true, view, CalendarLayout.Move(_calendarDate, view, 1)));
            next.ToolTip = "下一" + CalendarLayout.Name(view); DockPanel.SetDock(next, Dock.Right); navigation.Children.Add(next);
            var today = CalendarButton("今天", () => SetCalendarMode(true, view, DateTime.Today));
            DockPanel.SetDock(today, Dock.Right); navigation.Children.Add(today);
            if (view == CalendarView.Day)
            {
                back.ToolTip = "前一天；拖入待办可安排到前一天";
                next.ToolTip = "后一天；拖入待办可安排到后一天";
                AcceptTaskDrop(back, task => _runtime.PlanForDay(task, CalendarLayout.Move(_calendarDate, view, -1)));
                AcceptTaskDrop(next, task => _runtime.PlanForDay(task, CalendarLayout.Move(_calendarDate, view, 1)));
            }
        }
        var heading = new TextBlock { Text = CalendarLayout.Label(_calendarDate, view), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 0, 6, 0) };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush"); navigation.Children.Add(heading);
        CalendarPanel.Children.Add(navigation);

        if (view == CalendarView.Day) AddDaySchedule(_calendarDate.Date);
        if (view is CalendarView.Week or CalendarView.Month or CalendarView.Quarter or CalendarView.Year)
        {
            var monthly = view is CalendarView.Quarter or CalendarView.Year;
            var grid = new UniformGrid { Columns = monthly ? 3 : 7 };
            if (!monthly)
                foreach (var label in new[] { "一", "二", "三", "四", "五", "六", "日" })
                {
                    var weekday = new TextBlock { Text = label, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 6) };
                    weekday.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush"); grid.Children.Add(weekday);
                }
            foreach (var date in CalendarLayout.Days(_calendarDate, view))
            {
                if (view == CalendarView.Month && date.Month != _calendarDate.Month)
                {
                    if (date > _calendarDate) break;
                    grid.Children.Add(new Border());
                    continue;
                }
                var button = CalendarButton("", () =>
                {
                    if (monthly) SetCalendarMode(true, CalendarView.Month, date);
                    else SelectCalendarDay(date);
                });
                button.Tag = date;
                button.Padding = new Thickness(1, 4, 1, 4);
                button.FontSize = 11;
                if (!monthly) AcceptTaskDrop(button, task => _runtime.RescheduleDueDate(task, date));
                _calendarCells.Add(button);
                grid.Children.Add(button);
            }
            CalendarPanel.Children.Add(grid);
        }
        if (view is CalendarView.Week or CalendarView.Month)
        {
            _openSelectedDay = CalendarButton("打开所选日的工作时段", () => SetCalendarMode(true, CalendarView.Day, CalendarListDate));
            CalendarPanel.Children.Add(_openSelectedDay);
        }
        _calendarSummary = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(2, 6, 0, 2) };
        _calendarSummary.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        CalendarPanel.Children.Add(_calendarSummary);
    }

    private void UpdateCalendarCells(CalendarView view, TodoTask[] tasks)
    {
        var monthly = view is CalendarView.Quarter or CalendarView.Year;
        var range = _selectedCalendarDay.HasValue ? CalendarLayout.Tasks(_runtime.State.Tasks, _calendarDate, view) : tasks;
        var counts = new Dictionary<DateTime, int>();
        foreach (var task in range)
        {
            var date = TaskExport.DateOf(task)!.Value;
            var key = monthly ? new DateTime(date.Year, date.Month, 1) : date;
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }
        var plans = new Dictionary<DateTime, int>();
        if (!monthly)
        {
            var (start, end) = CalendarLayout.Range(_calendarDate, view);
            foreach (var task in _runtime.State.Tasks)
                if (!task.IsDeleted && !task.IsCompleted && task.Plan is { Date: var day } && day >= start && day <= end)
                    plans[day] = plans.GetValueOrDefault(day) + 1;
        }
        foreach (var button in _calendarCells)
        {
            var date = (DateTime)button.Tag;
            var count = counts.GetValueOrDefault(date);
            var planned = plans.GetValueOrDefault(date);
            var label = monthly ? $"{date.Month}月" : date.Day.ToString();
            if (!monthly && date == DateTime.Today) label += "今";
            if (planned > 0) label += "●";
            var total = !monthly && count > 999 ? "999+" : count > 0 ? $"{count}项" : "—";
            var text = $"{label}\n{total}";
            if (!Equals(button.Content, text)) button.Content = text;
            var tip = monthly ? $"查看{date:yyyy年M月}，共 {count} 项" : $"查看{date:yyyy年M月d日}，共 {count} 项，工作计划 {planned} 项。拖入待办修改截止日";
            if (!Equals(button.ToolTip, tip))
            {
                button.ToolTip = tip;
                System.Windows.Automation.AutomationProperties.SetName(button, tip);
            }
            var selected = !monthly && date == (_selectedCalendarDay ?? _calendarDate);
            var status = selected ? "已选中" : "未选中";
            if (System.Windows.Automation.AutomationProperties.GetItemStatus(button) == status) continue;
            System.Windows.Automation.AutomationProperties.SetItemStatus(button, status);
            if (selected) button.SetResourceReference(BackgroundProperty, "WidgetHighlightBrush");
            else button.ClearValue(BackgroundProperty);
        }
    }

    private static void AcceptTaskDrop(Button button, Action<TodoTask> drop)
    {
        button.AllowDrop = true;
        button.DragOver += (_, e) =>
        {
            if (!e.Data.GetDataPresent(typeof(TodoTask))) return;
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        };
        button.Drop += (_, e) =>
        {
            if (e.Data.GetData(typeof(TodoTask)) is not TodoTask task) return;
            e.Handled = true;
            drop(task);
        };
    }

    private void MoreTasks_Click(object sender, RoutedEventArgs e)
    {
        if (!CalendarEnabled) { _listVisibleLimit += 12; RefreshTasks(); return; }
        _calendarVisibleLimit += 50; RefreshTasks();
    }
}
