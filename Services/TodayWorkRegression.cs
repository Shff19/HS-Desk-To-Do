using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DeskTodoWidget.Models;
using DeskTodoWidget.Views;

namespace DeskTodoWidget.Services;

internal static partial class RegressionValidation
{
    private static void RunTodayWorkChecks(string directory)
    {
        var store = new AppDataStore(Path.Combine(directory, "today-work.json"));
        var runtime = new AppRuntime(store, false);
        var settings = runtime.State.Settings;
        settings.WidgetAlwaysOnTop = false;
        settings.WidgetWidth = 380;
        settings.WorkspaceMode = "personal";
        var main = new MainWindow(runtime);
        var widget = new FloatingWidgetWindow(runtime);
        runtime.AttachWindows(main, widget);
        try
        {
            widget.Show();
            DrainDispatcher();
            widget.Width = 380;
            CheckTodayView(runtime, widget, main, store);
            CheckFocusedSteps(runtime, widget, store);
            CheckTemplateEditor(runtime, widget, store, directory);
        }
        finally
        {
            runtime.Dispose();
            widget.Close();
            main.Close();
            DrainDispatcher();
        }
        CheckBrokenTemplates(directory);
    }

    private static void CheckTodayView(AppRuntime runtime, FloatingWidgetWindow widget, MainWindow main, AppDataStore store)
    {
        var today = DateTime.Today;
        var overdue = new TodoTask { Title = "核对客户反馈", DueDate = today.AddDays(-2), ReminderAt = today.AddHours(16),
            Repeat = RepeatRule.Monthly, RepeatAnchorDay = 31 };
        var delivery = new TodoTask { Title = "交付修订稿", DueDate = today, Priority = TodoPriority.High };
        var meeting = new TodoTask { Title = "项目例会", ReminderAt = today.AddHours(14) };
        var review = new TodoTask { Title = "复核术语", Priority = TodoPriority.Urgent };
        var carry = new TodoTask { Title = "补充项目说明", Plan = new(today.AddDays(-1), 0) };
        var start = new TodoTask { Title = "准备下周排期", StartDate = today };
        var future = new TodoTask { Title = "计划保留到明天", DueDate = today, Plan = new(today.AddDays(1), 0) };
        var completed = new TodoTask { Title = "发送会议纪要", Status = TodoStatus.Completed, CompletedAt = today };
        runtime.State.Tasks = [overdue, delivery, meeting, review, carry, start, future, completed,
            new() { Title = "隐藏", DueDate = today.AddDays(-3), ShowOnWidget = false },
            new() { Title = "已删除", DueDate = today, DeletedAt = today },
            new() { Title = "受阻", Status = TodoStatus.Blocked, Priority = TodoPriority.Urgent },
            new() { Title = "未来开始", StartDate = today.AddDays(1), Priority = TodoPriority.Urgent }];
        var before = JsonSerializer.Serialize(runtime.State.Tasks);
        var suggestions = TaskQueryService.DaySuggestions(runtime.State.Tasks, today).ToList();
        Check(suggestions.Select(s => s.Task).SequenceEqual([overdue, delivery, meeting, review, carry, start])
            && suggestions.All(s => s.Reason.Length > 0), "Recommendations must explain their order, exclude inactive work and respect future plans.");
        Named<Button>(widget, "TodayWorkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        DrainDispatcher();
        var actions = Named<StackPanel>(widget, "DayActionsPanel");
        var panel = Named<StackPanel>(widget, "TaskPanel");
        List<Button> Suggestions() => Descendants(actions).OfType<Button>().Where(b => b.Tag is TodoTask).ToList();
        Border Row(TodoTask task) => panel.Children.OfType<Border>().Single(b => b.Tag == task);
        Check(Suggestions().Select(b => b.Tag).SequenceEqual(new[] { overdue, delivery, meeting })
            && panel.Children.OfType<Border>().Select(b => b.Tag).ToHashSet().SetEquals([overdue, delivery, meeting, start, future, completed])
            && JsonSerializer.Serialize(runtime.State.Tasks) == before, "Opening Today shows a unified, deduplicated list and three suggestions without scheduling them.");
        Check(Named<Border>(widget, "GlassSurface").ActualWidth <= 381 && Named<Button>(widget, "TodayWorkButton").IsVisible,
            "Today work must be reachable at minimum widget width.");
        var picker = Descendants(actions).OfType<ComboBox>().Single();
        Check(!Descendants(actions).OfType<Button>().Single(b => Equals(b.Content, "加入今天")).IsEnabled,
            "Manual selection must not default to moving a future task.");
        picker.SelectedValue = overdue;
        DrainDispatcher();
        CheckSelectedLabel(picker, overdue.Title);
        Descendants(actions).OfType<Button>().Single(b => Equals(b.Content, "5 条")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Suggestions().Count == 5 && store.Load().Settings.DaySuggestionLimit == 5, "The suggestion limit must survive restart.");
        Suggestions().Single(b => b.Tag == review).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(review.Plan?.Date == today && review.DueDate is null && future.Plan?.Date == today.AddDays(1),
            "Only a selected suggestion becomes a plan.");
        runtime.PlanForDay(delivery, today);
        runtime.SetDayPlan(meeting, today, 840, 30);
        var menu = Row(delivery).ContextMenu;
        Check(!menu.HasItems, "Unused task menus should not build their actions.");
        menu.PlacementTarget = Row(delivery);
        menu.IsOpen = true;
        DrainDispatcher();
        var pin = menu.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "置顶工作计划"));
        menu.IsOpen = false;
        pin.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(delivery.Plan!.Pinned && panel.Children.OfType<Border>().First().Tag == delivery,
            "A pinned plan must take precedence over ordinary plans.");
        DragDropEffects Drop(TodoTask source, TodoTask target)
        {
            var row = Row(target);
            var e = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), BindingFlags.Instance | BindingFlags.NonPublic,
                null, [new DataObject(typeof(TodoTask), source), DragDropKeyStates.None, DragDropEffects.Move, row, new Point()], null)!;
            e.RoutedEvent = DragDrop.DropEvent;
            row.RaiseEvent(e);
            Check(row.AllowDrop && e.Handled, "The planned task row must handle a task drop.");
            return e.Effects;
        }
        Check(Drop(review, delivery) == DragDropEffects.None && Drop(meeting, review) == DragDropEffects.Move,
            "Dragging can reorder within a group but cannot cross the pin boundary.");
        var restored = store.Load();
        var ordered = TaskQueryService.SortToday(TaskQueryService.Filter(restored.Tasks, "today", today, true), today).ToList();
        Check(ordered.Take(3).Select(t => t.Id).SequenceEqual([delivery.Id, meeting.Id, review.Id])
            && ordered[0].Plan!.Pinned && ordered[1].Plan!.StartMinute == 840, "Plan order, pin and clock must round-trip together.");
        Check(runtime.SetDayPlan(delivery, today, 900, 30) && delivery.Plan.Pinned && !runtime.SetDayPlan(delivery, today, 840, 30)
            && delivery.Plan is { Pinned: true, StartMinute: 900 }, "Rescheduling a pinned task must preserve the pin and reject overlaps.");
        main.Show();
        DrainDispatcher();
        var grid = Named<DataGrid>(main, "TaskGrid");
        Check(grid.Items.Cast<TodoTask>().Take(3).SequenceEqual([delivery, meeting, review])
            && grid.Items.Cast<TodoTask>().Count(t => t == delivery) == 1, "Management must agree with the floating list without duplicating dated plans.");
        main.Hide();
        runtime.State.Settings.WidgetProjectFilter = "其他";
        start.Project = "其他";
        runtime.SaveAndRefresh();
        var deadlines = Descendants(actions).OfType<Expander>().Single(e => e.Header.ToString()!.Contains("截止提示"));
        deadlines.IsExpanded = true;
        var dueRow = (DockPanel)Descendants(deadlines).OfType<Button>().Single(b => b.Tag == overdue).Parent;
        dueRow.Children.OfType<Button>().Single(b => Equals(b.Content, "明天做")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(overdue.Plan?.Date == today.AddDays(1) && overdue.DueDate == today.AddDays(-2) && overdue.ReminderAt == today.AddHours(16)
            && overdue.RepeatAnchorDay == 31 && TaskQueryService.IsToday(overdue, today) && !TaskQueryService.IsDaySuggestion(overdue, today),
            "Overdue actions must preserve the real deadline, reminder and recurrence even outside the chosen project.");
        runtime.State.Settings.WidgetHeight = 320;
        runtime.TogglePlanPin(delivery);
        runtime.ClearDayPlan(delivery);
        runtime.ClearDayPlan(meeting);
        runtime.ClearDayPlan(review);
        widget.ShowPersonalView("today");
        // The window still accepts external file drops. Only planned rows register their own drop target.
        Check(Row(delivery).ReadLocalValue(UIElement.AllowDropProperty) == DependencyProperty.UnsetValue,
            "Removing a plan must retain its dated row without a local plan drop target.");
        Check(!Descendants(actions).OfType<Expander>().Single(e => e.Header.ToString()!.StartsWith("推荐")).IsExpanded,
            "A short widget must keep suggestions folded until explicitly opened.");
        widget.ShowPersonalView("all");
    }

    private static void CheckFocusedSteps(AppRuntime runtime, FloatingWidgetWindow widget, AppDataStore store)
    {
        var now = DateTime.UtcNow;
        runtime.UtcNow = () => now;
        var year = DateTime.Today.Year + 1;
        while (!DateTime.IsLeapYear(year)) year++;
        var task = new TodoTask { Title = "月末核对", Repeat = RepeatRule.Monthly, DueDate = new(year, 1, 31),
            Checklist = [new() { Title = "核对" }, new() { Title = "提交" }] };
        runtime.State.Tasks = [task];
        runtime.StartFocus(task, 25);
        var button = Named<Button>(widget, "FocusCompleteButton");
        var command = runtime.BuildSearchEntries().Single(h => h.Label.StartsWith("完成专注下一步"));
        now = now.AddSeconds(67);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        command.Open();
        Check(!task.IsCompleted && task.NextStep?.Title == "提交" && runtime.IsFocusRunning && task.NextOccurrenceId is null
            && Equals(Named<Button>(widget, "FocusTitleButton").Content, "提交") && store.Load().Tasks.Single().TrackedSeconds == 67,
            "The focus checkmark saves elapsed time, advances one step and ignores a stale palette action.");
        now = now.AddSeconds(13);
        runtime.ToggleFocusPause();
        now = now.AddMinutes(20);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(task.IsCompleted && !runtime.IsFocusActive && task.TrackedSeconds == 80 && runtime.State.Tasks.Count == 2,
            "Completing the paused last step must end focus exactly once without counting paused time.");
        var feb = runtime.State.Tasks.Last();
        runtime.StartFocus(feb, null);
        button.ContextMenu.Items.OfType<MenuItem>().Single().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        var march = runtime.State.Tasks.Last();
        Check(feb.IsCompleted && feb.DueDate == new DateTime(year, 2, 29) && march.DueDate == new DateTime(year, 3, 31)
            && march.TrackedSeconds == 0 && march.Checklist.All(s => !s.Done) && march.RepeatAnchorDay == 31,
            "Explicit whole-task completion must preserve the original month-end anchor through February.");
    }

    private static void CheckTemplateEditor(AppRuntime runtime, FloatingWidgetWindow widget, AppDataStore store, string directory)
    {
        var today = DateTime.Today;
        var original = runtime.State.Tasks.First();
        original.Project = "月报";
        original.Notes = "核对原始表格";
        original.Priority = TodoPriority.High;
        var dialog = new TaskTemplatesWindow(runtime, original);
        dialog.Show();
        Check(Named<TextBox>(dialog, "DueDaysBox").Text == "" && Named<TextBox>(dialog, "StepsBox").Text.Contains("提交"),
            "Save as template copies steps but leaves old dates behind.");
        Named<TextBox>(dialog, "DueDaysBox").Text = "2";
        Named<TextBox>(dialog, "ReminderDaysBox").Text = "1";
        Named<TextBox>(dialog, "TimeBox").Text = "25:00";
        Named<Button>(dialog, "SaveButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(runtime.State.Personal.TaskTemplates.Count == 0, "Invalid reminder clocks must not create a template.");
        Named<TextBox>(dialog, "TimeBox").Text = "09:30";
        Named<Button>(dialog, "SaveButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var saved = store.Load().Personal.TaskTemplates.Single();
        Named<TextBox>(dialog, "NameBox").Text = "月末清单";
        Named<Button>(dialog, "SaveButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        DrainDispatcher();
        CheckSelectedLabel(Named<ComboBox>(dialog, "Templates"), "月末清单");
        dialog.Close();
        var template = runtime.State.Personal.TaskTemplates.Single();
        Check(template.Id == saved.Id && template.Name == "月末清单" && template.Steps.Count == 2
            && new TaskTemplate { Name = "重复", Title = "超限", Steps = Enumerable.Repeat("步骤", 100).ToList() }.ValidationError() is not null,
            "Editing must preserve template identity and enforce the task checklist limit.");
        widget.ShowQuickCapture();
        Named<TextBox>(widget, "QuickTitleBox").Text = "保留这份草稿";
        widget.Dispatcher.BeginInvoke(() =>
        {
            var window = Application.Current.Windows.OfType<TaskTemplatesWindow>().Single();
            Named<CheckBox>(window, "PlanToday").IsChecked = true;
            Named<TextBox>(window, "TitleBox").Text = "本月核对";
            Named<Button>(window, "CreateButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }, DispatcherPriority.ApplicationIdle);
        Named<Button>(widget, "QuickTemplatesButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var first = runtime.State.Tasks.Last();
        TodoTask second;
        using (var locked = new FileStream(runtime.DataFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            second = runtime.AddFromTemplate(template, today.AddDays(5), false);
            Check(runtime.HasUnsavedChanges && runtime.State.Tasks.Contains(second), "A failed save must retain the created task for retry.");
        }
        Check(runtime.PersistState() && store.Load().Tasks.Count(t => t.Id == second.Id) == 1,
            "Retry must write the pending task once.");
        try
        {
            runtime.AddFromTemplate(template, DateTime.MaxValue, false);
            throw new InvalidOperationException("Template dates must not exceed the maximum date.");
        }
        catch (InvalidDataException) { Check(runtime.State.Tasks.Last() == second, "Date overflow must leave the task collection unchanged."); }
        Check(first.Title == "本月核对" && second.Title == original.Title && first.Plan?.Date == today && second.Plan is null
            && first.DueDate == today.AddDays(2) && first.ReminderAt == today.AddDays(1).AddMinutes(570)
            && second.DueDate == today.AddDays(7) && second.ReminderAt == today.AddDays(6).AddMinutes(570)
            && first.Project == original.Project && first.Priority == original.Priority && first.Notes == original.Notes
            && first.Id != second.Id && first.TrackedSeconds == 0 && !first.IsCompleted && first.NextOccurrenceId is null
            && first.Repeat == RepeatRule.None && first.Checklist.All(s => !s.Done)
            && first.Checklist.Concat(second.Checklist).Concat(original.Checklist).Select(s => s.Id).Distinct().Count() == 6
            && store.Load().QuickDraft.Title == "保留这份草稿", "Template use must preserve draft and create independent, clean tasks with relative dates.");
        var backup = Path.Combine(directory, "template-backup.json");
        AppDataStore.Export(runtime.State, backup);
        var imported = AppDataStore.ReadBackup(backup);
        Check(imported.SchemaVersion == 5 && imported.Personal.TaskTemplates.Single().Id == saved.Id
            && imported.Personal.TaskTemplates.Single().Steps.SequenceEqual(["核对", "提交"]), "Full backups must include the personal template library.");
        runtime.RemoveTemplate(template);
        Check(store.Load().Personal.TaskTemplates.Count == 0 && runtime.State.Tasks.Contains(first) && runtime.State.Tasks.Contains(second),
            "Deleting a template must leave the independent tasks intact.");
    }

    private static void CheckBrokenTemplates(string directory)
    {
        var path = Path.Combine(directory, "bad-template.json");
        const string json = """
            {"schemaVersion":5,"personal":{"tasks":[{"title":"保留"}],"taskTemplates":[null,{"title":"无效","name":"无效","reminderDays":1}]}}
            """;
        File.WriteAllText(path, json);
        var store = new AppDataStore(path);
        var state = store.Load();
        Check(state.Tasks.Single().Title == "保留" && state.Personal.TaskTemplates.Count == 0 && store.LastLoadWarning is not null
            && File.ReadAllText(Directory.GetFiles(directory, "bad-template.json.unreadable-*").Single()) == json,
            "Partial template recovery must preserve the original document.");
        var tooLongForBackup = Path.Combine(directory, new string('t', 215) + ".json");
        File.WriteAllText(tooLongForBackup, json);
        var stopped = false;
        try { new AppDataStore(tooLongForBackup).Load(); }
        catch (IOException) { stopped = true; }
        Check(stopped && File.ReadAllText(tooLongForBackup) == json, "Template repair must stop when the original cannot be backed up.");
        try { AppDataStore.ReadBackup(path); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Invalid templates in a backup must be rejected.");
    }

    private static void CheckSelectedLabel(ComboBox box, string expected)
    {
        var presenter = (ContentPresenter)box.Template.FindName("SelectionPresenter", box);
        var text = System.Windows.Media.VisualTreeHelper.GetChild(presenter, 0) as TextBlock;
        Check(text?.Text.Contains(expected) == true, $"Selected label must render '{expected}' instead of '{text?.Text}'.");
    }

}
