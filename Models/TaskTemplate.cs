namespace DeskTodoWidget.Models;

// Store only reusable content. In particular a template has no completion snapshot,
// recurrence chain, work slot, source path, or original checklist identities.
public sealed class TaskTemplate
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = "";
    public string Title { get; init; } = "";
    public string Project { get; init; } = "";
    public string Category { get; init; } = "";
    public TodoPriority Priority { get; init; } = TodoPriority.Normal;
    public string Notes { get; init; } = "";
    public List<string> Steps { get; init; } = [];
    public int? DueDays { get; init; }
    public int? ReminderDays { get; init; }
    public int? ReminderMinute { get; init; }

    internal static TaskTemplate FromTask(TodoTask task) => new()
    {
        Name = task.Title, Title = task.Title, Project = task.Project, Category = task.Category,
        Priority = task.Priority, Notes = task.Notes,
        Steps = task.Checklist.Where(s => !string.IsNullOrWhiteSpace(s.Title)).Select(s => s.Title).ToList()
    };

    internal string? ValidationError()
    {
        if (string.IsNullOrWhiteSpace(Title)) return "请填写待办标题。";
        if (Id == Guid.Empty || string.IsNullOrWhiteSpace(Name) || Project is null || Category is null
            || Notes is null || !Enum.IsDefined(Priority)) return "请检查模板名称和内容。";
        if (Steps is null || Steps.Count > 99 || Steps.Any(string.IsNullOrWhiteSpace))
            return "每行一条子任务，最多 99 条。";
        if (DueDays is < 0 or > 3650 || ReminderDays is < 0 or > 3650)
            return "相对天数可填写 0 到 3650，0 代表当天。";
        if (ReminderDays.HasValue != ReminderMinute.HasValue || ReminderMinute is < 0 or >= 1440)
            return "提醒需同时填写天数和时间，例如 0 天后 09:30。";
        return null;
    }

    internal TodoTask CreateTask(DateTime day)
    {
        if (ValidationError() is { } error) throw new InvalidDataException(error);
        day = day.Date;
        var remaining = (DateTime.MaxValue.Date - day).Days;
        if (DueDays > remaining || ReminderDays > remaining)
            throw new InvalidDataException("模板日期超出支持范围，请缩短天数。");
        var task = new TodoTask
        {
            Title = Title, Project = Project, Category = Category, Priority = Priority, Notes = Notes,
            Checklist = Steps.Select(title => new ChecklistItem { Title = title }).ToList(),
            DueDate = DueDays is { } due ? day.AddDays(due) : null,
            ReminderAt = ReminderDays is { } reminder ? day.AddDays(reminder).AddMinutes(ReminderMinute!.Value) : null
        };
        task.Normalize();
        return task;
    }
}
