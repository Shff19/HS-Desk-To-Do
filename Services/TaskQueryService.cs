using DeskTodoWidget.Models;

namespace DeskTodoWidget.Services;

public static class TaskQueryService
{
    public static bool IsToday(TodoTask task, DateTime today) => !task.IsDeleted &&
        (task.Plan?.Date == today.Date || task.DueDate?.Date == today.Date || task.StartDate?.Date == today.Date || task.ReminderAt?.Date == today.Date
         || task.CompletedAt?.Date == today.Date || (!task.IsCompleted && (task.DueDate?.Date < today.Date || task.FollowUp?.At.Date <= today.Date)));

    public static IEnumerable<TodoTask> Filter(IEnumerable<TodoTask> tasks, string view, DateTime today, bool widget = false)
    {
        var query = view == "recycle" ? tasks.Where(t => t.IsDeleted) : tasks.Where(t => !t.IsDeleted);
        if (widget) query = query.Where(t => !t.IsCompleted && t.ShowOnWidget);
        return view switch
        {
            "inbox" => query.Where(t => !t.IsCompleted && t.NeedsTriage),
            "myday" => query.Where(t => !t.IsCompleted && t.Plan?.Date == today.Date),
            "today" => query.Where(t => IsToday(t, today)),
            "week" or "upcoming" => query.Where(t => !t.IsCompleted && t.DueDate?.Date <= today.Date.AddDays(6)),
            "overdue" => query.Where(t => !t.IsCompleted && t.DueDate?.Date < today.Date),
            "undated" => query.Where(t => !t.IsCompleted && !t.DueDate.HasValue),
            "completed" => query.Where(t => t.IsCompleted),
            "recycle" => query,
            _ => query.Where(t => !t.IsCompleted)
        };
    }

    public static IOrderedEnumerable<TodoTask> Sort(IEnumerable<TodoTask> tasks, string sort) => sort switch
    {
        "plan" => tasks.OrderByDescending(t => t.Plan?.Pinned == true)
            .ThenBy(t => t.Plan?.Order ?? int.MaxValue).ThenBy(t => t.CreatedAt).ThenBy(t => t.Id),
        "priority" => tasks.OrderByDescending(t => t.Priority).ThenBy(t => t.DueDate ?? DateTime.MaxValue),
        "due" => tasks.OrderBy(t => t.DueDate ?? DateTime.MaxValue).ThenByDescending(t => t.Priority),
        "progress" => tasks.OrderByDescending(t => t.Progress).ThenBy(t => t.DueDate ?? DateTime.MaxValue),
        "updated" => tasks.OrderByDescending(t => t.UpdatedAt),
        "title" => tasks.OrderBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase),
        _ => tasks.OrderBy(t => t.IsOverdue ? 0 : t.IsDueToday ? 1 : 2).ThenByDescending(t => t.Priority)
            .ThenBy(t => t.DueDate ?? DateTime.MaxValue).ThenByDescending(t => t.UpdatedAt)
    };

    // A different day's plan must not affect today's order even if the task is overdue.
    public static IOrderedEnumerable<TodoTask> SortToday(IEnumerable<TodoTask> tasks, DateTime day)
        => tasks.OrderBy(t => t.IsCompleted ? 3 : t.Plan?.Date != day.Date ? 2 : t.Plan.Pinned ? 0 : 1)
            .ThenBy(t => t.Plan?.Date == day.Date ? t.Plan.Order : 0)
            .ThenBy(t => t.Plan?.Date == day.Date ? t.CreatedAt : t.DueDate ?? DateTime.MaxValue)
            .ThenByDescending(t => t.Plan?.Date == day.Date ? TodoPriority.Normal : t.Priority).ThenBy(t => t.Id);

    public static bool IsDaySuggestion(TodoTask task, DateTime day) => SuggestionReason(task, day) is not null;

    internal static IEnumerable<(TodoTask Task, string Reason)> DaySuggestions(IEnumerable<TodoTask> tasks, DateTime day)
        => tasks.Select(t => (Task: t, Hint: SuggestionReason(t, day)))
            .Where(t => t.Hint.HasValue)
            .OrderBy(t => t.Hint!.Value.Rank)
            .ThenByDescending(t => t.Task.Priority)
            .ThenBy(t => t.Task.DueDate ?? DateTime.MaxValue)
            .ThenBy(t => t.Task.CreatedAt).ThenBy(t => t.Task.Id)
            .Select(t => (t.Task, t.Hint!.Value.Reason));

    private static (int Rank, string Reason)? SuggestionReason(TodoTask task, DateTime now)
    {
        var day = now.Date;
        if (task.IsDeleted || task.IsCompleted || !task.ShowOnWidget || task.Plan?.Date >= day) return null;
        if (task.FollowUp is { } follow)
            return follow.At <= now ? (-1, $"跟进 {follow.At:M/d HH:mm}") : null;
        if (task.Status == TodoStatus.Blocked || task.StartDate?.Date > day) return null;
        var days = (task.DueDate?.Date - day)?.Days;
        if (days < 0) return (0, $"逾期 {-days} 天");
        if (days == 0) return (1, "今天截止");
        if (task.ReminderAt?.Date == day) return (2, $"{task.ReminderAt:HH:mm} 提醒");
        if (task.Priority == TodoPriority.Urgent) return (3, "紧急");
        if (task.Plan is { } plan) return (4, $"{plan.Date:M/d} 未完成");
        if (days == 1) return (5, "明天截止");
        if (task.Status == TodoStatus.InProgress) return (6, "进行中");
        if (task.StartDate?.Date <= day) return (7, task.StartDate == day ? "今天开始" : "已到开始日");
        if (task.Priority == TodoPriority.High) return (8, "高优先级");
        return days <= 6 ? (9, $"{days} 天后截止") : null;
    }

    public static bool MatchesProject(TodoTask task, string? project)
        => string.IsNullOrWhiteSpace(project)
           || string.Equals(task.Project.Trim(), project.Trim(), StringComparison.CurrentCultureIgnoreCase);

    public static bool MatchesQuery(TodoTask task, string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        const StringComparison comparison = StringComparison.OrdinalIgnoreCase;
        if (task.Title.Contains(query, comparison) || task.Project.Contains(query, comparison)
            || task.Category.Contains(query, comparison) || task.Notes.Contains(query, comparison)
            || task.FollowUp?.Reason?.Contains(query, comparison) == true) return true;
        foreach (var item in task.Checklist)
            if (item.Title.Contains(query, comparison)) return true;
        return false;
    }
}
