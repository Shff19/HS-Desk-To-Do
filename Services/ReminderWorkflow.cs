using System.Windows;
using DeskTodoWidget.Models;
using DeskTodoWidget.Views;
using Microsoft.Win32;

namespace DeskTodoWidget.Services;

public sealed partial class AppRuntime
{
    private bool _lastFocusRunning;
    private DateTime? _focusQuietFrom;
    private DateTime? _focusQuietUntil;
    private bool _lastQuiet;
    private bool _checkingReminders;
    internal bool IsQuiet => State.Settings.Reminders.IsQuiet(DateTime.Now, IsFocusRunning);

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
            _reminderTimer.Dispatcher.InvokeAsync(() =>
            {
                if (!_stateLoaded || IsExiting) return;
                ResumeReminders();
            });
    }

    internal void ResumeReminders()
    {
        AdvanceFocusTick();
        ProcessReminders(UtcNow().ToLocalTime());
    }

    private void OnReminderFocusChanged(object? sender, EventArgs e)
    {
        if (_lastFocusRunning == IsFocusRunning) return;
        _lastFocusRunning = IsFocusRunning;
        if (!State.Settings.Reminders.QuietDuringFocus) return;
        if (IsFocusRunning)
        {
            _focusQuietFrom = UtcNow().ToLocalTime();
            _focusQuietUntil = null;
            StopReminder();
            return;
        }
        // An alarm may have fallen between the last timer tick and the end of focus.
        // Let completion/deletion finish changing the inbox before looking for it.
        _focusQuietUntil ??= UtcNow().ToLocalTime();
        var workspace = State;
        _reminderTimer.Dispatcher.InvokeAsync(() =>
        {
            if (State == workspace && !IsFocusRunning && _focusQuietUntil.HasValue)
                ProcessReminders(UtcNow().ToLocalTime());
        });
    }

    internal void ApplyReminderSettings(ReminderPreferences preferences)
    {
        preferences.Normalize();
        State.Settings.Reminders = preferences;
        if (!preferences.QuietDuringFocus) _focusQuietFrom = _focusQuietUntil = null;
        else if (IsFocusRunning) _focusQuietFrom ??= UtcNow().ToLocalTime();
        SaveAndRefresh();
        CheckReminders();
    }

    private static bool Suppressed(ReminderPreferences options, bool quiet, TodoTask task)
        => quiet && !(options.UrgentBypass && task.Priority == TodoPriority.Urgent);

    private void RestorePendingWindow()
    {
        var options = State.Settings.Reminders;
        var pending = State.ReminderInbox.ToHashSet();
        var quiet = IsQuiet;
        var visible = State.Tasks.Where(t => pending.Contains(t.Id) && !Suppressed(options, quiet, t)
            && options.LevelFor(t.Priority) >= AlertLevel.Popup && State.Personal.PendingAlerts.GetValueOrDefault(t.Id)?.Deferred != true)
            .Select(t => t.Id).ToArray();
        if (visible.Length > 0) PresentReminders(visible);
    }

    internal void ProcessReminders(DateTime now, bool restore = false)
    {
        if (IsExiting || _checkingReminders) return;
        _checkingReminders = true;
        try
        {
            var options = State.Settings.Reminders;
            var quiet = options.IsQuiet(now, IsFocusRunning);
            bool WasQuiet(DateTime? time) => time is { } at && options.IsQuiet(at, at >= _focusQuietFrom && at <= _focusQuietUntil);
            if (quiet && !_lastQuiet) StopReminder();
            var refresh = UpdateReminderHighlights() || now.Date != _lastReminderDay || quiet != _lastQuiet;
            _lastQuiet = quiet;
            _lastReminderDay = now.Date;
            var changed = false;
            var pending = State.ReminderInbox.ToHashSet();
            var alerts = State.Personal.PendingAlerts;
            var popup = new HashSet<Guid>();
            var summary = new List<Guid>();
            var deliver = new List<TodoTask>();
            foreach (var task in State.Tasks)
            {
                if (task.IsCompleted || task.IsDeleted) continue;
                var id = task.Id;
                var held = Suppressed(options, quiet, task);
                var prior = alerts.GetValueOrDefault(id);
                var custom = task.ReminderAt <= now && !task.ReminderSent;
                var deadline = ReminderSchedule.NeedsDelivery(task, State, now);
                var follow = task.FollowUp is { Notified: false } next && next.At <= now;
                if (custom || deadline || follow)
                {
                    // When the computer wakes outside quiet hours, group missed quiet
                    // alarms without replaying media. A fresh non-quiet event still wins.
                    var deferred = held || (!(options.UrgentBypass && task.Priority == TodoPriority.Urgent)
                        && (!custom || WasQuiet(task.ReminderAt))
                        && (!deadline || WasQuiet(ReminderSchedule.DueAt(task, options)))
                        && (!follow || WasQuiet(task.FollowUp!.At)));
                    var added = pending.Add(id);
                    if (added) State.ReminderInbox.Add(id);
                    if (custom) task.ReminderSent = true;
                    if (deadline) State.DueReminderDeliveries[id] = ReminderSchedule.DueAt(task, options)!.Value;
                    if (follow) task.FollowUp = task.FollowUp! with { Notified = true };
                    alerts[id] = new(custom || deadline || (!added && (prior?.Standard ?? true)),
                        follow || prior?.FollowUp == true, deferred || prior?.Deferred == true, Guid.NewGuid());
                    RecordActivity(task, deferred ? "免打扰期间收到提醒" : follow ? "跟进提醒" : "到时提醒");
                    changed = true;
                    if (!deferred && prior?.Deferred != true) deliver.Add(task);
                }
                // Restarting in quiet hours must not re-queue previously displayed receipts.
                if (!pending.Contains(id) || held) continue;
                if (alerts.GetValueOrDefault(id)?.Deferred == true) summary.Add(id);
                else if ((restore || custom || deadline || follow) && options.LevelFor(task.Priority) >= AlertLevel.Popup) popup.Add(id);
            }
            if (!IsFocusRunning) _focusQuietFrom = _focusQuietUntil = null;

            // A deferred item is still pending after the single summary; only an explicit action removes it.
            popup.UnionWith(summary);
            if (popup.Count > 0)
            {
                if (PresentReminders(popup, summary.Count))
                {
                    foreach (var id in summary) alerts[id] = alerts[id] with { Deferred = false };
                    changed |= summary.Count > 0;
                }
                else
                {
                    foreach (var id in popup)
                        alerts[id] = (alerts.GetValueOrDefault(id) ?? new(true, false, false, Guid.NewGuid())) with { Deferred = true };
                    changed = true;
                }
            }
            if (deliver.Count != 0) NotifyDueTasks(deliver, options);
            if (changed) SaveAndRefresh();
            else if (refresh) StateChanged?.Invoke(this, EventArgs.Empty);
            if (!quiet) CheckDailyReview(now);
        }
        finally { _checkingReminders = false; }
    }

    private void NotifyDueTasks(List<TodoTask> tasks, ReminderPreferences options)
    {
        var notify = tasks.Where(t => options.LevelFor(t.Priority) >= AlertLevel.Silent)
            .OrderByDescending(t => options.LevelFor(t.Priority)).ThenByDescending(t => t.Priority).ToArray();
        if (notify.Length == 0) return;
        string Label(TodoTask t) => State.Personal.PendingAlerts[t.Id].FollowUp ? "跟进：" + t.Title : t.Title;
        var title = notify.Length == 1 ? Label(notify[0]) : $"{notify.Length} 项待办已到提醒时间";
        var shown = _enableSystemIntegration && DesktopNotifications.TryShow(
            notify.Select(t => (Label(t), t.Id, State.Personal.PendingAlerts[t.Id].Token)).ToArray(), options.UsePriority);
        // A tray balloon can make a sound. Silent notifications fall back to the persistent inbox.
        if (!shown && !options.UsePriority) Notify("待办提醒", title);
        if (!options.UsePriority) Announce("待办提醒：" + title, notify[0].Id);
        if (options.LevelFor(notify[0].Priority) == AlertLevel.Alarm && (options.Sound || options.Animation))
            _reminderPlayback.Show(options, Label(notify[0]));
    }

    internal void EditFollowUp(Window owner, TodoTask task)
    {
        var initial = task.FollowUp is { } f && f.At > DateTime.Now ? f.At : TomorrowMorning();
        if (SnoozeTimeWindow.TryPickFollowUp(owner, initial, task.FollowUp?.Reason, out var follow))
            SetFollowUp(task, follow);
    }

    internal bool SetFollowUp(TodoTask task, FollowUp? follow)
    {
        if (task.IsCompleted || task.IsDeleted || !State.Tasks.Contains(task) || follow?.At <= DateTime.Now) return false;
        if (State.Personal.PendingAlerts.GetValueOrDefault(task.Id) is { FollowUp: true } alert)
        {
            if (alert.Standard) State.Personal.PendingAlerts[task.Id] = alert with { FollowUp = false, Token = Guid.NewGuid() };
            else CloseTaskReminder(task.Id);
        }
        task.FollowUp = follow is null ? null : follow with { Notified = false, Reason = (follow.Reason ?? "").Trim() };
        if (follow is not null) task.NeedsTriage = false;
        task.UpdatedAt = DateTime.Now;
        RecordActivity(task, follow is null ? "结束等待" : "等待反馈", follow is null ? "" : $"{follow.At:yyyy/M/d HH:mm} · {follow.Reason}");
        SaveAndRefresh();
        return true;
    }
}
