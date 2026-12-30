using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Xml.Linq;
using DeskTodoWidget.Models;
using DeskTodoWidget.Views;

namespace DeskTodoWidget.Services;

internal static partial class RegressionValidation
{
    private static void RunReminderWorkflowChecks(string directory)
    {
        CheckPriorityAlerts(directory);
        CheckQuietInbox(directory);
        CheckResumeDelivery(directory);
        CheckFeedback(directory);
        CheckBriefings(directory);
        CheckCarryPlans(directory);
        CheckDailyFocus(directory);
        CheckReminderControls(directory);
    }

    private static ReminderCenterWindow? Center(AppRuntime runtime) => Field<ReminderCenterWindow?>(runtime, "_reminderCenter");
    private static DailyReviewWindow? Review(AppRuntime runtime) => Field<DailyReviewWindow?>(runtime, "_dailyReview");
    private static Button ReviewButton(Window window, string label) =>
        Descendants(window).OfType<Button>().Single(b => Equals(b.Content, label));

    private static void CheckPriorityAlerts(string directory)
    {
        var store = new AppDataStore(Path.Combine(directory, "priority-alerts.json"));
        using var runtime = new AppRuntime(store, false);
        var options = runtime.State.Settings.Reminders;
        var now = DateTime.Today.AddHours(10);
        Check(!options.UsePriority && !options.MorningEnabled && !options.WrapUpEnabled
            && options.LevelFor(TodoPriority.Low) == AlertLevel.Alarm, "Legacy settings must preserve normal delivery.");
        options.UsePriority = true;
        var tasks = Enum.GetValues<TodoPriority>().Select(p => new TodoTask
            { Title = "优先级 " + p, Priority = p, ReminderAt = now, DueDate = now.Date }).ToArray();
        runtime.State.Tasks = [.. tasks];
        runtime.ProcessReminders(now);
        var center = Center(runtime)!;
        var titles = Descendants(center).OfType<TextBlock>().Select(t => t.Text).ToList();
        Check(center.IsVisible && titles.Contains(tasks[2].Title) && titles.Contains(tasks[3].Title)
            && !titles.Contains(tasks[0].Title) && !titles.Contains(tasks[1].Title)
            && tasks.Single(t => t.IsReminderHighlighted) == tasks[3]
            && Enum.GetValues<TodoPriority>().Select(options.LevelFor).SequenceEqual(Enum.GetValues<AlertLevel>()),
            "Only high and urgent priorities open the center; only the alarm tier highlights.");
        var saved = store.Load();
        Check(saved.ReminderInbox.Count == 4 && saved.Personal.PendingAlerts.Count == 4 && saved.Tasks.All(t => t.ReminderSent)
            && saved.DueReminderDeliveries.Count == 4 && saved.TaskActivities.Count == 4,
            "Coincident date and custom reminders must share a single durable receipt for each priority.");
        center.Close();
        runtime.ProcessReminders(now.AddMinutes(1));
        Check(Center(runtime) is null && runtime.State.TaskActivities.Count == 4, "Closing the center should not cause re-delivery.");
        var normal = tasks[1];
        var token = saved.Personal.PendingAlerts[normal.Id].Token;
        var xml = XDocument.Parse(DesktopNotifications.BuildToast(normal.Title, normal.Id, token, true).GetToastContent().GetContent());
        var actions = xml.Descendants("action").Select(a => (string)a.Attribute("arguments")!).ToArray();
        Check((string?)xml.Descendants("audio").Single().Attribute("silent") == "true" && actions.Length == 3
            && actions.All(a => a.Contains($"id={normal.Id}") && a.Contains($"event={token}")),
            "Silent Windows notifications must carry the current receipt on all three action buttons.");
        runtime.HandleReminderCommand(actions.Single(a => a.Contains("action=hour")));
        var next = normal.ReminderAt!.Value;
        runtime.ProcessReminders(next);
        runtime.HandleReminderCommand(actions.Single(a => a.Contains("action=complete")));
        runtime.HandleReminderCommand($"id={normal.Id}&action=complete");
        Check(!normal.IsCompleted && runtime.State.Personal.PendingAlerts[normal.Id].Token != token,
            "An old receipt or untagged button must not act on a new occurrence.");
    }

    private static void CheckQuietInbox(string directory)
    {
        var store = new AppDataStore(Path.Combine(directory, "quiet-alerts.json"));
        var day = DateTime.Today;
        var night = day.AddHours(22);
        var options = new ReminderPreferences { QuietOutsideWork = true, WorkStart = 22 * 60, WorkEnd = 6 * 60,
            QuietDuringBreak = true, BreakStart = 23 * 60, BreakEnd = 60, UsePriority = true };
        Check(options.IsQuiet(night.AddSeconds(-1), false) && !options.IsQuiet(night, false)
            && options.IsQuiet(night.AddHours(1), false) && options.IsQuiet(night.AddHours(2), false)
            && !options.IsQuiet(night.AddHours(3), false) && options.IsQuiet(night.AddHours(8), false),
            "Work and rest windows must support midnight and half-open boundaries.");
        var at = night.AddHours(1);
        var regular = new TodoTask { Title = "等待下个工作时段", ReminderAt = at, Priority = TodoPriority.High };
        var urgent = new TodoTask { Title = "紧急发布", ReminderAt = at, Priority = TodoPriority.Urgent };
        var done = new TodoTask { Title = "已处理", ReminderAt = at };
        var deleted = new TodoTask { Title = "作废", ReminderAt = at };
        using (var runtime = new AppRuntime(store, false))
        {
            runtime.State.Settings.Reminders = options;
            runtime.State.Tasks = [regular, urgent, done, deleted];
            runtime.ProcessReminders(at);
            var titles = Descendants(Center(runtime)!).OfType<TextBlock>().Select(t => t.Text).ToArray();
            Check(titles.Contains(urgent.Title) && !titles.Contains(regular.Title)
                && runtime.State.Personal.PendingAlerts.Values.Count(a => a.Deferred) == 3,
                "Urgent exceptions must not reveal quiet reminders in the automatic popup.");
            runtime.ToggleTaskCompleted(done, true);
            runtime.DeleteTask(deleted);
            runtime.DismissTaskReminder(urgent);
            options.UrgentBypass = false;
            urgent.ReminderAt = at.AddMinutes(1);
            using (var locked = new FileStream(store.DataFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                runtime.ProcessReminders(at.AddMinutes(1));
                Check(runtime.HasUnsavedChanges && runtime.State.Personal.PendingAlerts[urgent.Id].Deferred,
                    "A failed write must keep the deferred reminder in memory.");
            }
            runtime.PersistState();
            Check(Center(runtime) is null && store.Load().Personal.PendingAlerts.Values.Count(a => a.Deferred) == 2,
                "Disabling urgent exceptions must hold the new receipt and remove completed or deleted work.");
            var backup = Path.Combine(directory, "quiet-export.json");
            AppDataStore.Export(runtime.State, backup);
            var imported = AppDataStore.ReadBackup(backup);
            Check(imported.SchemaVersion == 5 && imported.Personal.PendingAlerts[urgent.Id] == runtime.State.Personal.PendingAlerts[urgent.Id],
                "The full backup must round-trip the deferred receipt and token without a schema change.");
            runtime.RestoreWorkspace(imported);
            Check(Center(runtime) is null, "Import must not bypass deferred delivery.");
        }
        using var next = new AppRuntime(store, false);
        next.Initialize();
        next.ProcessReminders(at.AddMinutes(5), restore: true);
        Check(Center(next) is null && next.State.ReminderInbox.Count == 2, "Restart must respect quiet hours.");
        next.ProcessReminders(at.AddHours(2));
        Check(Center(next)?.Title.Contains("2 项") == true && store.Load().Personal.PendingAlerts.Values.All(a => !a.Deferred),
            "One summary must release pending receipts durably without dismissing them.");
        Center(next)!.Close();
        next.ProcessReminders(at.AddHours(3));
        Check(Center(next) is null && next.State.ReminderInbox.Count == 2, "The summary must not replay on the next tick.");
    }

    private static void CheckResumeDelivery(string directory)
    {
        var day = DateTime.Today;
        var now = day.AddHours(11);
        using var runtime = new AppRuntime(new AppDataStore(Path.Combine(directory, "resume-delivery.json")), false)
            { UtcNow = () => now.ToUniversalTime() };
        var options = runtime.State.Settings.Reminders;
        options.QuietDuringBreak = true;
        var task = new TodoTask { Title = "校对提交", ReminderAt = day.AddHours(12.5) };
        var focus = new TodoTask { Title = "整理附件", ReminderAt = now.AddMinutes(3) };
        runtime.State.Tasks = [task, focus];
        runtime.StartFocus(focus, 15);
        now = day.AddHours(14);
        runtime.ResumeReminders();
        Check(!runtime.IsFocusActive && focus.TrackedSeconds == 900 && Center(runtime)?.Title.Contains("2 项") == true
            && runtime.State.TaskActivities.Count(a => a.Action.Contains("免打扰")) == 2,
            "A wake event must cap focus and summarize missed focus and break reminders.");
        Center(runtime)!.Close();
        runtime.ResumeReminders();
        Check(Center(runtime) is null && runtime.State.ReminderInbox.Count == 2, "Repeated resume signals must be idempotent.");
        runtime.DismissTaskReminder(task);
        runtime.DismissTaskReminder(focus);
        runtime.StartFocus(focus, null);
        task.ReminderAt = now.AddSeconds(8);
        focus.ReminderAt = now.AddSeconds(18);
        now = now.AddSeconds(10);
        runtime.ProcessReminders(now);
        Check(Center(runtime) is null && runtime.State.Personal.PendingAlerts[task.Id].Deferred, "Running focus must defer normal alerts.");
        now = now.AddSeconds(10);
        runtime.ToggleFocusPause();
        DrainDispatcher();
        Check(Center(runtime)?.Title.Contains("2 项") == true && runtime.State.ReminderInbox.Count == 2,
            "Pause must include the alarm between the last tick and the focus boundary.");
    }

    private static void CheckFeedback(string directory)
    {
        var store = new AppDataStore(Path.Combine(directory, "follow-up.json"));
        using var runtime = new AppRuntime(store, false);
        var day = DateTime.Today.AddDays(2);
        var at = day.AddHours(11);
        var task = new TodoTask { Title = "客户确认", NeedsTriage = true, Priority = TodoPriority.High,
            DueDate = day.AddDays(1), ReminderAt = day.AddHours(18), Repeat = RepeatRule.Monthly, RepeatAnchorDay = 31 };
        runtime.State.Tasks.Add(task);
        Check(!runtime.SetFollowUp(task, new(DateTime.Now.AddMinutes(-5), "过期")) && runtime.SetFollowUp(task, new(at, " 校对反馈 "))
            && !task.NeedsTriage && !TaskQueryService.IsDaySuggestion(task, at.AddSeconds(-1))
            && TaskQueryService.IsDaySuggestion(task, at) && TaskQueryService.MatchesQuery(task, "校对反馈")
            && task.Clone().FollowUp == task.FollowUp, "Following up must suppress premature suggestions and preserve searchable context.");
        runtime.ProcessReminders(at);
        runtime.ProcessReminders(at.AddMinutes(1));
        Check(store.Load().Tasks.Single().FollowUp is { Notified: true, Reason: "校对反馈" } && !task.ReminderSent
            && runtime.State.TaskActivities.Count(a => a.Action == "跟进提醒") == 1,
            "The follow-up must be delivered independently and only once.");
        runtime.SnoozeTaskUntil(task, at.AddHours(1));
        Check(task.FollowUp?.At == at.AddHours(1) && task.ReminderAt == day.AddHours(18) && runtime.State.ReminderInbox.Count == 0,
            "Snoozing a follow-up must keep the custom alarm intact.");
        runtime.ProcessReminders(day.AddHours(18));
        Check(runtime.State.Personal.PendingAlerts[task.Id] is { FollowUp: true, Standard: true }
            && runtime.SetFollowUp(task, null) && runtime.State.Personal.PendingAlerts[task.Id] is { Standard: true, FollowUp: false },
            "Receiving feedback must not dismiss a coincident independent alarm.");
        runtime.SetFollowUp(task, new(day.AddDays(4), "再次确认"));
        runtime.ToggleTaskCompleted(task, true);
        Check(runtime.State.Tasks.Last().FollowUp is null && runtime.State.Tasks.Last().RepeatAnchorDay == 31
            && runtime.State.Personal.PendingAlerts.Count == 0 && task.ReminderAt == day.AddHours(18),
            "Completion must drop pending alerts and keep one-off follow-ups out of the next recurring occurrence.");
    }

    private static void CheckBriefings(string directory)
    {
        var store = new AppDataStore(Path.Combine(directory, "daily-review.json"));
        var day = DateTime.Today;
        using var runtime = new AppRuntime(store, false);
        var options = runtime.State.Settings.Reminders;
        options.MorningEnabled = options.WrapUpEnabled = true;
        options.QuietOutsideWork = true;
        options.WorkStart = 600;
        var task = new TodoTask { Title = "复核字数", Plan = new(day.AddDays(-1), 0), DueDate = day.AddDays(-1) };
        runtime.State.Tasks = [task, new() { Title = "等客户回复", FollowUp = new(day.AddHours(13), "确认译名"), DueDate = day }];
        runtime.CheckDailyReview(day.AddHours(9));
        Check(Review(runtime) is null, "Quiet hours must defer the automatic morning briefing.");
        runtime.ShowDailyReview(true, day.AddHours(9));
        Review(runtime)!.Close();
        Check(runtime.State.Personal.LastWrapUp is null, "Opening wrap-up manually before its scheduled time must not cancel it.");
        runtime.CheckDailyReview(day.AddHours(10));
        var morning = Review(runtime)!;
        var labels = Descendants(morning).OfType<TextBlock>().Select(t => t.Text).ToArray();
        Check(!morning.WrapUp && !morning.ShowActivated && labels.Any(s => s.Contains("今天截止 1 · 逾期 1 · 昨日未完成 1"))
            && labels.Any(s => s.Contains("确认译名")) && task.Plan?.Date == day.AddDays(-1),
            "Briefings must explain risks and follow-ups without changing the plan.");
        ReviewButton(morning, "加入今天").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(task.Plan?.Date == day && task.DueDate == day.AddDays(-1), "Accepting a morning suggestion only changes the plan.");
        morning.Close();
        runtime.CheckDailyReview(day.AddHours(11));
        Check(Review(runtime) is null && store.Load().Personal.LastMorning == day, "The morning briefing must be recorded once per day.");
        runtime.CheckDailyReview(day.AddHours(17.5));
        Check(Review(runtime)?.WrapUp == true && store.Load().Personal.LastWrapUp == day, "The wrap-up has an independent clock.");
        Review(runtime)!.Close();
        runtime.CheckDailyReview(day.AddDays(1).AddHours(17.75));
        Check(Review(runtime)?.WrapUp == true && runtime.State.Personal.LastMorning == day,
            "A late start must skip the stale morning briefing.");
    }

    private static void CheckCarryPlans(string directory)
    {
        var day = DateTime.Today;
        var target = day.AddDays(1);
        var store = new AppDataStore(Path.Combine(directory, "carry-plans.json"));
        using var runtime = new AppRuntime(store, false);
        var first = new TodoTask { Title = "月末交付", DueDate = day, ReminderAt = day.AddHours(9), ReminderSent = true,
            Repeat = RepeatRule.Monthly, RepeatAnchorDay = 31, Plan = new(day, 0, 540, 60), FollowUp = new(target.AddHours(11), "等反馈") };
        var other = new TodoTask { Title = "补昨日记录", Plan = new(day.AddDays(-1), 1, 570, 30) };
        var booked = new TodoTask { Title = "已有计划", Plan = new(target, 1, 540, 30), DueDate = day };
        var done = new TodoTask { Title = "归档完成", Status = TodoStatus.Completed, CompletedAt = day.AddHours(16) };
        runtime.State.Tasks = [first, other, booked, done];
        runtime.State.ReminderInbox.Add(first.Id);
        runtime.State.DueReminderDeliveries[first.Id] = day.AddHours(9);
        var original = first.Plan;
        Check(runtime.CarryTasks([(first, first.Plan)], day, target) is not null
            && runtime.CarryTasks([(first, first.Plan), (other, other.Plan)], day, target.AddDays(1)) is not null
            && runtime.CarryTasks([(first, first.Plan), (other, null)], day, target.AddDays(1)) is not null
            && first.Plan == original && runtime.State.TaskActivities.Count == 0, "Conflicts or stale selections must leave the whole batch unchanged.");
        other.Plan = new(day.AddDays(-1), 0, 600, 30);
        runtime.ShowDailyReview(true);
        var review = Review(runtime)!;
        var choices = Descendants(review).OfType<CheckBox>().Where(c => c.Tag is TodoTask).ToArray();
        Check(choices.Length == 2 && choices.All(c => c.IsChecked != true && c.Tag != booked)
            && Descendants(review).OfType<TextBlock>().Any(t => t.Text.Contains("今天完成 1 项")), "Wrap-up must exclude future plans and start with nothing selected.");
        foreach (var box in choices) box.IsChecked = true;
        Descendants(review).OfType<DatePicker>().Single().SelectedDate = target.AddDays(1);
        ReviewButton(review, "按所选日期安排").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var saved = store.Load();
        var carried = saved.Tasks[0];
        Check(carried.Plan?.Date == target.AddDays(1) && carried.Plan is { StartMinute: 540, Minutes: 60 }
            && saved.Tasks[1].Plan?.Date == carried.Plan.Date && saved.Tasks[2].Plan?.Date == target
            && carried.DueDate == day && carried.ReminderAt == day.AddHours(9) && carried.ReminderSent
            && carried.FollowUp == first.FollowUp && saved.ReminderInbox.SequenceEqual([first.Id])
            && saved.DueReminderDeliveries[first.Id] == day.AddHours(9) && carried.Repeat == RepeatRule.Monthly && carried.RepeatAnchorDay == 31,
            "Bulk scheduling must preserve actual deadlines, time slots, reminder receipts, follow-ups and recurrence.");
    }

    private static void CheckDailyFocus(string directory)
    {
        var day = new DateTime(2026, 12, 10);
        var now = day.ToUniversalTime().AddSeconds(-40);
        var store = new AppDataStore(Path.Combine(directory, "daily-focus.json"));
        using var runtime = new AppRuntime(store, false) { UtcNow = () => now };
        var task = new TodoTask { Title = "跨日专注", TrackedSeconds = 500 };
        runtime.State.Tasks.Add(task);
        runtime.StartFocus(task, null);
        now = now.AddSeconds(75);
        Check(runtime.TodayFocusSeconds(day) == 35 && runtime.TodayFocusSeconds(day.AddDays(-1)) == 40,
            "Running focus must count only the overlap with the local day.");
        runtime.ToggleFocusPause();
        now = now.AddMinutes(4);
        runtime.ToggleFocusPause();
        now = now.AddSeconds(15);
        runtime.StopFocus(false);
        var personal = store.Load().Personal;
        Check(personal.FocusDay == day && personal.DailyFocusSeconds == 50 && task.TrackedSeconds == 590,
            "Daily totals must exclude pauses, previous days and old per-task totals.");
    }

    private static void CheckReminderControls(string directory)
    {
        var store = new AppDataStore(Path.Combine(directory, "reminder-controls.json"));
        var runtime = new AppRuntime(store, false);
        runtime.State.Settings.WidgetWidth = 380;
        runtime.State.Settings.WorkspaceMode = "personal";
        var widget = new FloatingWidgetWindow(runtime);
        var main = new MainWindow(runtime);
        runtime.AttachWindows(main, widget);
        var settings = new ReminderSettingsWindow(runtime);
        try
        {
            settings.Show();
            var panel = Descendants(settings).OfType<ReminderWorkflowPanel>().Single();
            foreach (var expander in panel.Children.OfType<Expander>()) expander.IsExpanded = true;
            DrainDispatcher();
            var times = Descendants(panel).OfType<TextBox>().ToList();
            var morning = times.Single(b => AutomationProperties.GetName(b) == "自动显示早报");
            morning.Text = "25:30";
            Check(panel.ReadInto(new()) is not null, "Invalid reminder times must be rejected.");
            morning.Text = "8:15";
            Descendants(panel).OfType<CheckBox>().First().IsChecked = true;
            ReviewButton(settings, "保存设置").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(store.Load().Settings.Reminders is { UsePriority: true, MorningMinute: 495 }, "Workflow controls must save to reminder preferences.");
            var task = new TodoTask { Title = "仅显示计数", Priority = TodoPriority.Low, ReminderAt = DateTime.Now.AddMinutes(-1) };
            runtime.State.Tasks.Add(task);
            widget.Show();
            DrainDispatcher();
            widget.Width = 380;
            runtime.ProcessReminders(DateTime.Now);
            DrainDispatcher();
            widget.UpdateLayout();
            var pending = Named<Button>(widget, "PendingReminderButton");
            var today = Named<Button>(widget, "TodayWorkButton");
            Check(Center(runtime) is null && pending.IsVisible && today.IsVisible && Equals(pending.Content, "提醒 1")
                && pending.ActualWidth > 0 && Named<Border>(widget, "GlassSurface").ActualWidth <= 381,
                $"Status-only receipts must fit the minimum width. Popup: {Center(runtime) is not null}; pending: {pending.IsVisible}, {pending.Content}, {pending.ActualWidth}; Today: {today.IsVisible}; width: {widget.ActualWidth}.");
            pending.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Center(runtime)?.IsVisible == true, "Opening the persistent inbox must include status-only items.");
            Center(runtime)!.Close();
            widget.SetCalendarMode(true, CalendarView.Week, DateTime.Today);
            var inbox = Descendants(Named<StackPanel>(widget, "CalendarPanel")).OfType<Button>().Single(b => b.Name == "CalendarInbox");
            inbox.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Center(runtime)?.IsVisible == true && Equals(inbox.Content, "提醒 1"), "Status-only alerts must also be reachable in calendar mode.");
            widget.SetCalendarMode(false, CalendarView.Week);
            runtime.DismissTaskReminder(task);
            Check(pending.Visibility == Visibility.Collapsed, "Empty receipts must not occupy the widget.");
            today.ContextMenu.Items.OfType<MenuItem>().First().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            ReviewButton(Review(runtime)!, "打开今日工作").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(runtime.State.Settings.WidgetView == "today" && Review(runtime) is null, "The briefing must open Today work directly.");
        }
        finally
        {
            if (settings.IsVisible) settings.Close();
            runtime.Dispose();
            widget.Close();
            main.Close();
            DrainDispatcher();
        }
    }
}
