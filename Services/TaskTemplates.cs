using DeskTodoWidget.Models;
using DeskTodoWidget.Views;

namespace DeskTodoWidget.Services;

public sealed partial class AppRuntime
{
    internal void ShowTaskTemplates(TodoTask? source = null)
    {
        var dialog = new TaskTemplatesWindow(this, source);
        SetDialogOwner(dialog);
        dialog.ShowDialog();
    }

    internal string? SaveTemplate(TaskTemplate template)
    {
        if (template.ValidationError() is { } error) return error;
        var list = State.Personal.TaskTemplates;
        if (list.Any(t => t.Id != template.Id && string.Equals(t.Name, template.Name, StringComparison.CurrentCultureIgnoreCase)))
            return "已有同名模板，请换个名称。";
        var index = list.FindIndex(t => t.Id == template.Id);
        if (index < 0) list.Add(template);
        else list[index] = template;
        SaveAndRefresh();
        return null;
    }

    internal void RemoveTemplate(TaskTemplate template)
    {
        if (State.Personal.TaskTemplates.Remove(template)) SaveAndRefresh();
    }

    internal TodoTask AddFromTemplate(TaskTemplate template, DateTime today, bool planToday)
    {
        var task = template.CreateTask(today);
        if (planToday) task.Plan = new(today.Date, NextPlanOrder(today.Date));
        State.Tasks.Add(task);
        RecordActivity(task, "从模板创建", template.Name);
        SaveAndRefresh();
        Announce("已添加：" + task.Title, task.Id);
        return task;
    }
}
