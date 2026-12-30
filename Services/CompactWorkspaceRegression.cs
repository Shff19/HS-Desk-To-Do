using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeskTodoWidget.Models;
using DeskTodoWidget.Views;

namespace DeskTodoWidget.Services;

internal static partial class RegressionValidation
{
    private static void RunCompactWorkspaceChecks(string directory)
    {
        CheckDesktopAreas();
        var folder = Directory.CreateDirectory(Path.Combine(directory, "compact")).FullName;
        var store = new AppDataStore(Path.Combine(folder, "workspace.json"));
        var runtime = new AppRuntime(store, false);
        var settings = runtime.State.Settings;
        settings.WidgetWidth = 380;
        settings.WidgetHeight = 560;
        settings.WidgetAlwaysOnTop = false;
        settings.WidgetTheme = "night";
        settings.TaskFontSize = 24;
        settings.WidgetView = "today";
        settings.Reminders.Enabled = false;
        var day = DateTime.Today;
        var task = new TodoTask
        {
            Title = "客户反馈\r\n" + new string('甲', 300), Project = "长项目" + new string('乙', 180),
            DueDate = day, Plan = new(day, 0) { Pinned = true }, FollowUp = new(day.AddHours(10), "确认"),
            Checklist = [new() { Title = "🙂 " + new string('校', 240) }]
        };
        runtime.State.Tasks.Add(task);
        runtime.State.TaskActivities.Add(new() { TaskId = task.Id, Action = "原有历史", Details = "已收件" });
        for (var i = 1; i <= 1200; i++)
            runtime.State.Tasks.Add(new TodoTask { Title = $"条目 {i}", Project = $"项目 {i % 50}",
                DueDate = day, Plan = i < 48 ? new(day, i) : null });
        runtime.ApplyResourcesIfChanged();
        var main = new MainWindow(runtime);
        var widget = new FloatingWidgetWindow(runtime);
        runtime.AttachWindows(main, widget);
        try
        {
            widget.Show();
            DrainDispatcher();
            var panel = Named<StackPanel>(widget, "TaskPanel");
            var row = panel.Children.OfType<Border>().First();
            var texts = Descendants(row).OfType<TextBlock>().ToArray();
            var title = texts.Single(t => t.Text == task.NextStep!.Title);
            var info = texts.Single(t => t.Text.StartsWith("今天截止"));
            Check(row.Tag == task && title.TextTrimming == TextTrimming.CharacterEllipsis
                && title.ActualHeight > 0 && title.ActualHeight <= title.LineHeight * 2 + 1
                && info.TextTrimming == TextTrimming.CharacterEllipsis && !info.Text.Contains('\n')
                && (info.Text.Contains("待跟进") || info.Text.Contains("等待反馈")),
                "Narrow rows must bound the next step and put deadlines first.");
            Check(row.ToolTip is TextBlock tip && tip.Text.Contains(task.NextStep!.Title) && tip.Text.Contains(task.Title)
                && tip.Text.Contains(task.Project) && row.ActualHeight < 170 && row.ActualWidth <= 380
                && Descendants(row).OfType<Button>().Where(b => b.Content is "↗" or "▶" or "✎").Count(b => b.ActualWidth >= 28) == 3,
                "Long step, parent and project must stay readable without displacing row actions.");
            var actions = Named<StackPanel>(widget, "DayActionsPanel");
            var groups = actions.Children.OfType<Expander>().ToArray();
            Check(panel.Children.Count == 12 && groups.Length == 2 && groups.All(x => x.Content is null),
                "A collapsed day panel must not build a task picker or a deadline list.");
            groups[0].IsExpanded = true;
            CheckPages(groups[0], 40);
            groups[0].IsExpanded = false;
            groups[1].IsExpanded = true;
            Check(Descendants(groups[1]).OfType<ComboBox>().Single().Items.Count == 1154,
                "The picker must still offer every unplanned task plus its placeholder.");
            groups[1].IsExpanded = false;
            CheckDeferredControls(runtime, widget, task);
            CheckCalendarReuse(runtime, widget, day, task);
            CheckLegacyReplacement(runtime, store, widget, folder, task);
        }
        finally
        {
            runtime.Dispose();
            widget.Close();
            main.Close();
            DrainDispatcher();
        }
    }

    private static void CheckPages(FrameworkElement panel, int expected)
    {
        int Count() => Descendants(panel).OfType<Button>().Count(b => b.Tag is TodoTask);
        Check(Count() == 20, "The first page must create at most 20 task controls.");
        Descendants(panel).OfType<Button>().Single(b => b.Content is string s && s.StartsWith("继续显示"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Count() == expected, "The next page must append the next group without losing the first.");
    }

    private static void CheckDeferredControls(AppRuntime runtime, FloatingWidgetWindow widget, TodoTask task)
    {
        var filter = Named<Expander>(widget, "FilterExpander");
        var projects = Named<ComboBox>(widget, "ProjectBox");
        Check(projects.Items.Count == 0, "Collapsed filters should not populate projects at startup.");
        filter.IsExpanded = true;
        Check(projects.Items.Count == 52 && projects.SelectedIndex == 0, "Expanding filters must enumerate current projects.");
        projects.SelectedItem = task.Project;
        filter.IsExpanded = false;
        var panel = Named<StackPanel>(widget, "TaskPanel");
        Check(panel.Children.Count == 1 && runtime.State.Settings.WidgetProjectFilter == task.Project,
            "A selected project must still filter the collapsed list.");
        task.Project = "改名";
        runtime.SaveAndRefresh();
        Check(runtime.State.Settings.WidgetProjectFilter == "" && panel.Children.Count == 12,
            "A deleted project must not leave the list empty, even with the filter closed.");
        filter.IsExpanded = true;
        Check(projects.Items.Contains("改名") && projects.SelectedIndex == 0, "Reopening must refresh stale choices.");
        filter.IsExpanded = false;
        var detail = new TaskDetailsWindow(runtime, task);
        try
        {
            detail.Show();
            DrainDispatcher();
            Expander History() => Descendants(detail).OfType<Expander>().Single(e => Equals(e.Header, "历史记录"));
            Check(History().Content is null, "History should have no rows until expanded.");
            History().IsExpanded = true;
            Check(Descendants(History()).OfType<TextBlock>().Any(t => t.Text.Contains("原有历史")), "Expanded history must show existing activities.");
            runtime.State.TaskActivities.Add(new() { TaskId = task.Id, Action = "新历史" });
            runtime.SaveAndRefresh();
            Check(History().IsExpanded && Descendants(History()).OfType<TextBlock>().Any(t => t.Text.Contains("新历史")),
                "An open history must remain current after a task update.");
        }
        finally { detail.Close(); }
    }

    private static void CheckCalendarReuse(AppRuntime runtime, FloatingWidgetWindow widget, DateTime day, TodoTask task)
    {
        widget.SetCalendarMode(true, CalendarView.Day, day);
        var calendar = Named<StackPanel>(widget, "CalendarPanel");
        CheckPages(calendar, 40);
        widget.SetCalendarMode(true, CalendarView.Month, day);
        DrainDispatcher();
        var toolbar = Named<Button>(widget, "CalendarModeButton");
        Check(TypographySettings.Contrast(((SolidColorBrush)toolbar.Foreground).Color, ((SolidColorBrush)toolbar.Background).Color) >= 4.5,
            "The calendar icon must remain readable with a light toolbar on a dark theme.");
        Button Cell() => Descendants(calendar).OfType<Button>().Single(b => Equals(b.Tag, day));
        var cell = Cell();
        Check(cell.ToolTip.ToString()!.Contains("1201 项，工作计划 48 项") && cell.Content.ToString()!.Contains("999+"),
            "Large counts must fit a calendar cell while exposing their full value.");
        task.Plan = null;
        task.DueDate = day.AddDays(1);
        runtime.SaveAndRefresh();
        Check(Cell() == cell && cell.ToolTip.ToString()!.Contains("1200 项，工作计划 47 项"),
            "Reused cells must update deadline and plan counts independently.");
        widget.SelectCalendarDay(day);
        var export = Descendants(calendar).OfType<Button>().Single(b => b.Name == "CalendarMore")
            .ContextMenu.Items.OfType<MenuItem>().Last();
        Check(Cell() == cell && widget.CalendarTasks().Length == 1200
            && export.ToolTip.ToString()!.Contains(CalendarLayout.Label(day, CalendarView.Day)),
            "Selecting a day must update the export scope and keep the grid.");
    }

    private static void CheckLegacyReplacement(AppRuntime runtime, AppDataStore store, FloatingWidgetWindow widget, string folder, TodoTask original)
    {
        Named<TextBox>(widget, "WidgetSearchBox").Text = "旧工作区搜索内容";
        var path = Path.Combine(folder, "older.json");
        File.WriteAllText(path, $$"""
            {"schemaVersion":5,"personal":{
              "tasks":[{"id":"{{original.Id}}","title":"旧项目","dueDate":"2032-02-29","repeat":"Monthly","repeatAnchorDay":31,
                "plan":{"date":"2032-02-27","order":1,"startMinute":570,"minutes":60},"trackedSeconds":910}],
              "quickDraft":{"title":"旧快记"},"inlineDrafts":{"{{original.Id}}":{"text":["编辑中"]} },
              "notes":[{"title":"说明","content":"  保留空格  ","desktopVisible":false}],
              "shortcuts":[{"name":"目录","target":"C:\\Projects"}]
            },"settings":{"widgetView":"all","widgetAlwaysOnTop":false} }
            """);
        runtime.RestoreWorkspace(AppDataStore.ReadBackup(path));
        var restored = store.Load();
        var task = restored.Tasks.Single();
        Check(task.Id == original.Id && task.Title == "旧项目" && task.RepeatAnchorDay == 31 && task.TrackedSeconds == 910
            && task.Plan is { Order: 1, StartMinute: 570, Minutes: 60, Pinned: false }
            && restored.QuickDraft.Title == "旧快记" && restored.InlineDrafts[task.Id].Text.Single() == "编辑中"
            && restored.Notes.Single().Content == "  保留空格  " && restored.Shortcuts.Single().Name == "目录"
            && restored.Personal.TaskTemplates.Count == 0 && restored.SchemaVersion == 5,
            "An older format-5 backup must keep existing fields and safely default newer options.");
        var rollback = AppDataStore.ReadBackup(Directory.GetFiles(folder, "before-restore-*.json").Single());
        Check(rollback.Tasks.Count == 1201 && rollback.Tasks.First().FollowUp?.Reason == "确认"
            && Named<TextBox>(widget, "WidgetSearchBox").Text == "" && Field<DateTime?>(widget, "_selectedCalendarDay") is null
            && Named<StackPanel>(widget, "TaskPanel").Children.OfType<Border>().Single().Tag == runtime.State.Tasks.Single()
            && Named<StackPanel>(widget, "CalendarPanel").Children.Count == 0,
            "A workspace replacement must retain rollback data and drop old controls, even for a reused task ID.");
    }

    private static void CheckDesktopAreas()
    {
        foreach (var scale in new[] { 1d, 1.25, 1.5, 2 })
        {
            var area = DesktopLayout.LogicalWorkArea(new Rect(-2560, -240, 2560, 1400), new DpiScale(scale, scale));
            Check(area.Left == -2560 / scale && area.Height == 1400 / scale, "Convert the monitor origin and working size at the window DPI.");
            var size = new Size(380, 560);
            var point = DesktopLayout.ClampOrigin(area, size, 5000, 4000);
            Check(Math.Abs(point.X + size.Width - area.Right) < 0.01 && Math.Abs(point.Y + size.Height - area.Bottom) < 0.01
                && DesktopLayout.ClampOrigin(area, size, area.Left + 20, area.Top + 10) == new Point(area.Left + 20, area.Top + 10)
                && DesktopLayout.ClampOrigin(area, new Size(3000, 2000), double.NaN, double.PositiveInfinity) == area.TopLeft,
                "Negative monitor coordinates must stay valid and oversized windows must retain an accessible origin.");
        }
        var primary = DesktopLayout.LogicalWorkArea(new Rect(0, 0, 1920, 1032), new DpiScale(1.5, 1.5));
        Check(DesktopLayout.ClampOrigin(primary, new Size(310, 286), -800, -50) == new Point(),
            "A note returning from a removed display must not remain off screen.");
    }
}
