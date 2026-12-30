using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using DeskTodoWidget.Models;
using DeskTodoWidget.Views;

namespace DeskTodoWidget.Services;

internal static partial class RegressionValidation
{
    private static void RunCaptureAndLauncherChecks(string directory)
    {
        var old = Path.Combine(directory, "old-capture.json");
        File.WriteAllText(old, """
            {"schemaVersion":5,"settings":{"favoriteShortcutIds":["237c966c-69a7-48ed-884d-b0ec93524e59"]},
            "personal":{"quickDraft":{"title":"旧草稿","relativeDays":1},
            "shortcuts":[{"id":"237c966c-69a7-48ed-884d-b0ec93524e59","name":"旧入口","target":"https://example.org/"}]}}
            """);
        var legacy = new AppDataStore(old).Load();
        Check(legacy.QuickDraft is { Title: "旧草稿", RelativeDays: 1, Plan: QuickPlan.None, PriorityOverride: null }
            && legacy.Settings.FavoriteShortcutIds.Single() == legacy.Shortcuts.Single().Id
            && ShortcutLayout.GroupOf(legacy.Shortcuts[0]) == "web" && legacy.Settings.ShortcutIconSize == 24,
            "A format 5 file without any new preferences must keep its quick draft and favorites.");
        var store = new AppDataStore(Path.Combine(directory, "capture-launcher.json"));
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
            Check(settings.ShortcutIconSize == 24 && !settings.ClipboardCaptureEnabled, "New options must be safe by default.");
            runtime.EnableClipboardCapture(true);
            Check(Field<QuickCaptureHotkey?>(runtime, "_clipboardHotkey") is null && store.Load().Settings.ClipboardCaptureEnabled,
                "Isolated windows must never claim the OS hotkey.");
            CheckBatchCapture(runtime, widget, store);
            CheckShortcutGroups(runtime, widget, store, directory);
        }
        finally
        {
            runtime.Dispose();
            widget.Close();
            main.Close();
            DrainDispatcher();
        }
    }

    private static void CheckBatchCapture(AppRuntime runtime, FloatingWidgetWindow widget, AppDataStore store)
    {
        var title = Named<TextBox>(widget, "QuickTitleBox");
        var preview = Named<StackPanel>(widget, "BatchPreview");
        var popup = Named<Popup>(widget, "QuickPopup");
        var tasks = Named<ScrollViewer>(widget, "TaskListScroll");
        void Click(string name) => Named<Button>(widget, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var size = (widget.RenderSize, tasks.RenderSize);
        widget.ShowQuickCapture();
        widget.AppendQuickText("  后天 14:30 核对 #手册 !低 \r\n\r\n  跳过我 \n 整理资料  ");
        Click("PlanToday");
        Click("QuickUrgent");
        DrainDispatcher();
        Check(popup.IsOpen && title.IsVisible && preview.Children.Count == 3 && size == (widget.RenderSize, tasks.RenderSize),
            "Multiline preview must ignore blanks and take no space from the task list.");
        var line = (CheckBox)preview.Children[1];
        line.IsChecked = false;
        line.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        var original = title.Text;
        widget.ShowClipboardCapture(null);
        Check(title.Text == original && runtime.State.Tasks.Count == 0, "Clipboard capture must not overwrite or submit an existing draft.");
        SendKey(title, Key.Escape, Keyboard.PreviewKeyDownEvent);
        var draft = store.Load().QuickDraft;
        Check(!popup.IsOpen && draft.Title == original && draft.PriorityOverride == TodoPriority.Urgent && draft.Plan == QuickPlan.Today
            && draft.ExcludedLines?.Single() == 1, "Esc must preserve all preview choices in the draft.");
        runtime.State.QuickDraft = draft;
        widget.RestoreQuickDraft();
        widget.ShowQuickCapture();
        DrainDispatcher();
        Check(((CheckBox)preview.Children[1]).IsChecked == false, "Reopening a draft must retain skipped rows.");
        var before = File.ReadAllBytes(runtime.DataFilePath);
        var today = DateTime.Today;
        Click("SaveQuickButton");
        var persisted = store.Load();
        Check(persisted.Tasks.Count == 2 && persisted.QuickDraft.Title == "" && persisted.TaskActivities.Count == 2
            && before.SequenceEqual(File.ReadAllBytes(runtime.DataFilePath + ".previous.json")),
            "Batch save must write the selected tasks, activities and cleared draft together in one snapshot.");
        var first = persisted.Tasks[0];
        Check(first.Title == "核对" && first.Project == "手册" && first.DueDate == today.AddDays(2)
            && first.ReminderAt == today.AddDays(2).AddHours(14.5) && persisted.Tasks[1].DueDate is null
            && persisted.Tasks.All(t => t.Priority == TodoPriority.Urgent && !t.NeedsTriage && t.Plan?.Date == today)
            && persisted.Tasks.Select(t => t.Plan!.Order).SequenceEqual([0, 1]),
            "A batch plan must preserve deadlines, keep line order and apply explicit urgency.");

        widget.ShowQuickCapture();
        title.Text = "明天 14:00 原文 #资料 !高";
        Click("PlanLater");
        Click("SaveQuickButton");
        Check(store.Load().Tasks.Last() is { NeedsTriage: true, DueDate: null, ReminderAt: null, Plan: null,
            Title: "明天 14:00 原文 #资料 !高", Priority: TodoPriority.Normal }, "Later must keep the literal text.");
        widget.ShowQuickCapture();
        Click("BatchButton");
        title.Text = string.Join('\n', Enumerable.Repeat("一行", 101));
        Click("SaveQuickButton");
        Check(runtime.State.Tasks.Count == 3 && title.Text.Length > 0 && popup.IsOpen, "Excess input must not partially commit.");
        title.Text = "一";
        widget.AppendQuickText("二");
        foreach (var box in preview.Children.OfType<CheckBox>())
        {
            box.IsChecked = false;
            box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        }
        Click("SaveQuickButton");
        Check(runtime.State.Tasks.Count == 3 && popup.IsOpen, "An empty selection must leave the editor open.");
        widget.AppendQuickText("三");
        Check(preview.Children.OfType<CheckBox>().Select(b => b.IsChecked == true).SequenceEqual([false, false, true]),
            "Appending clipboard text must not reselect skipped items.");
        title.Text = string.Join('\n', Enumerable.Range(1, 20).Select(i => $"批量 {i}"));
        Click("PlanTomorrow");
        Click("QuickDueToday");
        Named<ComboBox>(widget, "QuickPriority").SelectedIndex = 3;
        using (var locked = new FileStream(runtime.DataFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Click("SaveQuickButton");
            Check(runtime.HasUnsavedChanges && runtime.State.Tasks.Count == 23 && runtime.State.QuickDraft.Title == "",
                "A failed batch write must leave a single unsaved set of tasks.");
        }
        Check(runtime.PersistState(), "The batch must save once the lock is released.");
        var saved = store.Load().Tasks.Skip(3).ToList();
        Check(saved.Count == 20 && saved.Select(t => t.Id).Distinct().Count() == 20
            && saved.All(t => t.Plan?.Date == today.AddDays(1) && t.DueDate == today && t.Priority == TodoPriority.High)
            && saved.Select(t => t.Title).SequenceEqual(Enumerable.Range(1, 20).Select(i => $"批量 {i}")),
            "Retry must not duplicate or reorder the 20 new tasks or conflate work day with deadline.");
    }

    private static void CheckShortcutGroups(AppRuntime runtime, FloatingWidgetWindow widget, AppDataStore store, string directory)
    {
        var app = new QuickShortcut { Name = "工具", Target = @"C:\Tools\Example.lnk" };
        var folder = new QuickShortcut { Name = "项目", Target = @"C:\Work\项目" };
        var web = new QuickShortcut { Name = "客户", Target = "https://example.com" };
        foreach (var item in new[] { app, folder, web }) runtime.State.Shortcuts.Add(item);
        runtime.State.Settings.FavoriteShortcutIds = [app.Id, folder.Id];
        runtime.SaveAndRefresh();
        DrainDispatcher();
        var popup = Named<Popup>(widget, "ShortcutsPopup");
        var tasks = Named<ScrollViewer>(widget, "TaskListScroll");
        var size = (widget.RenderSize, tasks.RenderSize);
        Named<Button>(widget, "AddShortcutButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        DrainDispatcher();
        var groups = Named<StackPanel>(widget, "BackupShortcutPanel");
        var favorites = Named<StackPanel>(widget, "FavoriteShortcutPanel");
        StackPanel Section(string key) => groups.Children.OfType<StackPanel>().Single(p => Equals(p.Tag, key));
        Button Tile(string group, QuickShortcut item) => Descendants(Section(group)).OfType<Button>().Single(b => b.Tag == item);
        Check(popup.IsOpen && Tile("apps", app).IsVisible && Tile("folders", folder).IsVisible && Tile("web", web).IsVisible
            && size == (widget.RenderSize, tasks.RenderSize), "Opening all three groups must preserve the narrow widget and task viewport.");
        var sizes = Named<WrapPanel>(widget, "ShortcutSizes");
        sizes.Children.OfType<Button>().Single(b => Equals(b.Tag, 32)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        DrainDispatcher();
        Check(((Button)favorites.Children[0]).Content is Viewbox { Width: 32, Height: 32 } && store.Load().Settings.ShortcutIconSize == 32
            && size == (widget.RenderSize, tasks.RenderSize), "Large icons must fit the existing toolbar and survive a reload.");
        Drop(web, Tile("folders", folder));
        Check(ShortcutLayout.GroupOf(web) == "folders" && web.GroupOrder == 0 && folder.GroupOrder == 1,
            "Dropping before a tile must move the item to its group at the specified position.");
        Drop(web, (Button)favorites.Children[0]);
        Drop(folder, (Button)favorites.Children[0]);
        var expected = new[] { folder.Id, web.Id, app.Id };
        Check(store.Load().Settings.FavoriteShortcutIds.SequenceEqual(expected) && web.Target == "https://example.com",
            "Dragging to favorites pins exactly once and changing toolbar order must not rewrite the target.");
        var retained = Tile("folders", web);
        runtime.AddQuickTask("仅改变待办", null, "");
        Check(ReferenceEquals(retained, Tile("folders", web)), "Ordinary changes must retain the grouped launcher controls.");
        var backup = Path.Combine(directory, "launcher-backup.json");
        AppDataStore.Export(runtime.State, backup);
        var state = AppDataStore.ReadBackup(backup);
        Check(state.SchemaVersion == 5 && state.Settings.FavoriteShortcutIds.SequenceEqual(expected)
            && state.Shortcuts.Single(s => s.Id == web.Id) is { Group: "folders", GroupOrder: 0 },
            "Full backup must retain the classification, order and schema.");
        SendKey(widget, Key.Escape, Keyboard.PreviewKeyDownEvent);
        Check(!popup.IsOpen, "Escape must dismiss the launcher.");

        void Drop(QuickShortcut item, Button target)
        {
            var source = typeof(FloatingWidgetWindow).GetField("_draggingShortcut", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var data = new DataObject("DeskTodoWidget.ShortcutId", item.Id.ToString());
            var e = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), BindingFlags.Instance | BindingFlags.NonPublic,
                null, [data, DragDropKeyStates.None, DragDropEffects.Move, target, new Point()], null)!;
            e.RoutedEvent = DragDrop.DropEvent;
            source.SetValue(widget, item);
            try { target.RaiseEvent(e); }
            finally { source.SetValue(widget, null); }
            DrainDispatcher();
            Check(target.AllowDrop && e.Handled && e.Effects == DragDropEffects.Move, "A real shortcut tile must handle the internal drop.");
        }
    }
}
