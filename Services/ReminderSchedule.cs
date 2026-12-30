using DeskTodoWidget.Models;
namespace DeskTodoWidget.Services;
public static class ReminderSchedule
{
    public static bool Highlighted(TodoTask task, ReminderPreferences options, DateTime now, bool pending)
        => options.Highlight && (options.UsePriority
            ? pending && options.LevelFor(task.Priority) == AlertLevel.Alarm && !task.IsCompleted && !task.IsDeleted
            : IsDue(task, options, now));

    public static DateTime? DueAt(TodoTask task, ReminderPreferences options) => task.DueDate?.Date.AddHours(options.DueHour).AddMinutes(options.DueMinute);
    public static bool IsDue(TodoTask task, ReminderPreferences options, DateTime now) => options.Enabled && !task.IsDeleted && !task.IsCompleted && DueAt(task,options) is DateTime due && due<=now;
    public static bool NeedsDelivery(TodoTask task, AppState state, DateTime now) => IsDue(task,state.Settings.Reminders,now) && (!state.DueReminderDeliveries.TryGetValue(task.Id,out var delivered) || delivered!=DueAt(task,state.Settings.Reminders));
}
