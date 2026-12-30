using DeskTodoWidget.Models;
using DeskTodoWidget.Views;

namespace DeskTodoWidget.Services;

public sealed partial class AppRuntime
{
    private DailyReviewWindow? _dailyReview;

    internal void CheckDailyReview(DateTime now)
    {
        var options = State.Settings.Reminders;
        var minute = now.Hour * 60 + now.Minute;
        var wrap = options.WrapUpEnabled && minute >= options.WrapUpMinute;
        if (!wrap && (!options.MorningEnabled || minute < options.MorningMinute)) return;
        var last = wrap ? State.Personal.LastWrapUp : State.Personal.LastMorning;
        if (last >= now.Date || options.IsQuiet(now, IsFocusRunning)) return;
        // Do not discard a user's wrap-up selections if an earlier briefing becomes due.
        if (!wrap && _dailyReview is { IsVisible: true, WrapUp: true } open && open.Day == now.Date) return;
        ShowDailyReview(wrap, now, automatic: true);
    }

    internal void ShowDailyReview(bool wrap, DateTime? at = null, bool automatic = false)
    {
        var now = at ?? DateTime.Now;
        if (_dailyReview is { IsVisible: true } open && open.Day == now.Date && open.WrapUp == wrap)
        {
            if (!automatic) open.Activate();
        }
        else
        {
            _dailyReview?.Close();
            var dialog = new DailyReviewWindow(this, now, wrap) { ShowActivated = !automatic };
            _dailyReview = dialog;
            dialog.Closed += (_, _) => _dailyReview = null;
            dialog.Show();
        }
        // Previewing the review before the scheduled time must not consume today's prompt.
        var options = State.Settings.Reminders;
        var minute = now.Hour * 60 + now.Minute;
        if (wrap ? !options.WrapUpEnabled || minute < options.WrapUpMinute || State.Personal.LastWrapUp == now.Date
                 : !options.MorningEnabled || minute < options.MorningMinute || State.Personal.LastMorning == now.Date) return;
        if (wrap) State.Personal.LastWrapUp = now.Date;
        else State.Personal.LastMorning = now.Date;
        PersistState();
    }

    internal static bool CanCarry(TodoTask task, DateTime day) =>
        !task.IsCompleted && !task.IsDeleted && !(task.Plan?.Date > day)
        && (TaskQueryService.IsToday(task, day) || task.Plan?.Date < day);

    internal string? CarryTasks(IReadOnlyList<(TodoTask Task, DayPlan? Plan)> selected, DateTime from, DateTime target)
    {
        if (from.Date != DateTime.Today) return "日期已变化，请重新打开今日收尾。";
        target = target.Date;
        if (target <= from.Date) return "请选择今天以后的日期。";
        if (selected.Count == 0) return "请勾选要安排的事项。";
        var current = State.Tasks.ToHashSet();
        if (selected.Select(s => s.Task.Id).Distinct().Count() != selected.Count ||
            selected.Any(s => !current.Contains(s.Task) || !CanCarry(s.Task, from.Date) || s.Task.Plan != s.Plan))
            return "所选事项已变更，请刷新后重新选择。";
        // Preflight the whole batch, including conflicts between plans from different source days.
        var slots = State.Tasks.Where(t => !t.IsDeleted && !t.IsCompleted && t.Plan?.Date == target && t.Plan.StartMinute.HasValue).ToList();
        foreach (var (task, plan) in selected)
        {
            if (plan?.StartMinute is not { } start) continue;
            var conflict = slots.FirstOrDefault(t => t.Plan!.StartMinute < start + plan.Minutes
                && start < t.Plan.StartMinute + t.Plan.Minutes);
            if (conflict is not null) return $"「{task.Title}」与「{conflict.Title}」时段冲突，本批尚未安排。可取消勾选或另选日期。";
            slots.Add(task);
        }
        var order = NextPlanOrder(target, selected.Count);
        foreach (var (task, plan) in selected) WriteDayPlan(task, target, order++, plan?.StartMinute, plan?.Minutes ?? 30);
        SaveAndRefresh();
        return null;
    }
}
