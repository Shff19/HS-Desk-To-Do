using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DeskTodoWidget.Models;
using DeskTodoWidget.Views;

namespace DeskTodoWidget.Services;

internal static partial class RegressionValidation
{
    private static void RunStickyNoteChecks(string directory)
    {
        CheckNoteRecovery(directory);
        var store = new AppDataStore(Path.Combine(directory, "sections.json"));
        var runtime = new AppRuntime(store, false);
        runtime.State.Settings.WidgetAlwaysOnTop = false;
        var main = new MainWindow(runtime);
        var widget = new FloatingWidgetWindow(runtime);
        runtime.AttachWindows(main, widget);
        try
        {
            widget.Show();
            DrainDispatcher();
            var hotkey = Named<CheckBox>(widget, "NoteHotkeyBox");
            Check(hotkey.IsChecked == false && QuickCaptureHotkey.TryParse("Ctrl+Alt+B", out var modifiers, out var key, out _)
                && modifiers == 3 && key == 'B', "The note hotkey must be opt-in and parse as Ctrl+Alt+B.");
            hotkey.IsChecked = true;
            hotkey.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Check(store.Load().Settings.NoteHotkeyEnabled && Field<QuickCaptureHotkey?>(runtime, "_noteHotkey") is null,
                "Isolated workspaces must save the preference without registering a global hotkey.");
            var returned = false;
            NoteDialog(() => runtime.ShowNewNoteFromHotkey(() => returned = true), editor =>
            {
                var box = Named<TextBox>(editor, "ContentBox");
                Check(FocusManager.GetFocusedElement(editor) == box, "A new hotkey note must accept body input immediately.");
                box.Text = "未保存的输入";
                runtime.ShowNewNoteFromHotkey(null);
                Check(box.Text == "未保存的输入" && Application.Current.Windows.OfType<StickyNoteEditorWindow>().Count() == 1,
                    "Repeated activation must keep the existing note editor.");
                editor.Close();
            });
            Check(returned && runtime.State.Notes.Count == 0, "Cancelling a quick note must not create an empty record.");
            var note = CheckNoteEditor(runtime, store);
            DrainDispatcher();
            var window = Application.Current.Windows.OfType<StickyNoteWindow>().Single();
            var area = DesktopLayout.WorkAreaForWindow(widget);
            if (widget.Left + widget.ActualWidth + window.Width + 8 <= area.Right)
                Check(window.Left >= widget.Left + widget.ActualWidth, "A new note must leave the task list clear when space is available.");
            CheckDesktopSections(runtime, window, note, store);
            CheckFoldedNote(runtime, window, note, store, directory);
            runtime.EnableNoteHotkey(false);
            Check(!store.Load().Settings.NoteHotkeyEnabled && hotkey.IsChecked == false, "The note hotkey must be independently switchable.");
        }
        finally
        {
            runtime.Dispose();
            main.Close();
            widget.Close();
            DrainDispatcher();
        }
    }

    private static void NoteDialog(Action show, Action<StickyNoteEditorWindow> edit)
    {
        Exception? failure = null;
        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            var editor = Application.Current.Windows.OfType<StickyNoteEditorWindow>().Single();
            try { edit(editor); }
            catch (Exception ex) { failure = ex; }
            finally { if (editor.IsVisible) editor.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        show();
        if (failure is not null) throw new InvalidOperationException("Note editor check failed.", failure);
    }

    private static void NoteClick(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static StickyNote CheckNoteEditor(AppRuntime runtime, AppDataStore store)
    {
        const string first = "  请逐条核对原文与译文。\r\n\r\n保留段落和术语。  ";
        const string second = "已收到，核对后回复。";
        NoteDialog(() => runtime.ShowNewNoteFromHotkey(null), editor =>
        {
            Named<CheckBox>(editor, "PinOnTopCheckBox").IsChecked = false;
            Named<TextBox>(editor, "TitleBox").Text = "常用提示词";
            var plain = Named<TextBox>(editor, "ContentBox");
            plain.Text = first + second;
            var mode = Named<CheckBox>(editor, "SectionsCheck");
            mode.IsChecked = true;
            var rows = Named<StackPanel>(editor, "SectionRows");
            TextBox[] Fields() => Descendants(rows).OfType<TextBox>().ToArray();
            Check(rows.Children.Count == 1 && Fields()[1].Text == first + second, "Blank lines must never split a prompt.");
            Fields()[0].Text = "翻译检查";
            Fields()[1].CaretIndex = first.Length;
            NoteClick(Descendants(rows).OfType<Button>().Single(b => Equals(b.Content, "从光标拆分")));
            Fields()[2].Text = "客户回复";
            NoteClick(Named<Button>(editor, "AddSectionButton"));
            Check(Fields().Length == 6 && Fields()[1].Text == first && Fields()[3].Text == second, "Split and add must retain the exact user boundaries.");
            NoteClick(Descendants(rows).OfType<Button>().Last(b => Equals(b.Content, "删除")));
            mode.IsChecked = false;
            Check(plain.Text == $"翻译检查\r\n{first}\r\n\r\n客户回复\r\n{second}", "Plain text must include all headings and whitespace.");
            mode.IsChecked = true;
            Check(rows.Children.Count == 2 && Fields()[3].Text == second, "Switching back before saving must preserve sections.");
            Named<CheckBox>(editor, "CustomCheck").IsChecked = true;
            Named<ComboBox>(editor, "FontBox").SelectedItem = "Microsoft YaHei UI";
            Named<ComboBox>(editor, "SizeBox").SelectedItem = 14;
            Named<Slider>(editor, "OpacitySlider").Value = 92;
            Named<TextBox>(editor, "TextColorBox").Text = "invalid";
            var save = Named<Button>(editor, "SaveButton");
            NoteClick(save);
            Check(editor.IsVisible && editor.Result is null, "Incomplete colors must keep the editor open.");
            Named<TextBox>(editor, "TextColorBox").Text = "#1d3c42";
            Named<TextBox>(editor, "BackgroundBox").Text = "#def5ed";
            Check(Named<TextBlock>(editor, "PreviewText").FontSize == 14 && Named<Border>(editor, "PreviewPaper").Background.Opacity == 0.92,
                "The note preview must reflect changes before they are saved.");
            NoteClick(save);
        });
        var note = runtime.State.Notes.Single();
        var saved = store.Load().Notes.Single();
        Check(saved.ReadSections() is [ { Title: "翻译检查", Text: first }, { Title: "客户回复", Text: second } ]
            && saved.Appearance == new NoteAppearance("Microsoft YaHei UI", 14, "#1D3C42", "#DEF5ED", 92)
            && runtime.BuildSearchEntries().Any(h => h.Group == "便签" && h.Keywords.Contains("客户回复") && h.Keywords.Contains(first)),
            "A segmented note must be searchable, independently styled and saved exactly.");
        // The runtime commits the first desktop position before editing a newly created note.
        DrainDispatcher();
        runtime.TrySavePendingChanges();
        var before = JsonSerializer.Serialize(note);
        NoteDialog(() => runtime.EditNote(note, appendSection: true), editor =>
        {
            var fields = Descendants(Named<StackPanel>(editor, "SectionRows")).OfType<TextBox>().ToArray();
            Check(fields.Length == 6, "Appending must open a new section in the existing editor.");
            fields[1].Text = "暂不提交";
            editor.Close();
        });
        Check(JsonSerializer.Serialize(note) == before, "Cancel must discard all section changes.");
        return note;
    }

    private static void CheckDesktopSections(AppRuntime runtime, StickyNoteWindow window, StickyNote note, AppDataStore store)
    {
        window.Width = 310;
        window.Height = 286;
        DrainDispatcher();
        var panel = Named<StackPanel>(window, "SectionPanel");
        var boxes = panel.Children.OfType<TextBox>().ToArray();
        var buttons = Descendants(panel).OfType<Button>().ToArray();
        var paper = Named<Border>(window, "Surface").Background;
        Check(boxes.Length == 2 && buttons.Length == 2 && boxes[0].FontSize == 14
            && boxes[0].Foreground is SolidColorBrush { Color: { R: 29, G: 60, B: 66 } }
            && paper is SolidColorBrush { Color: { R: 222, G: 245, B: 237 }, Opacity: 0.92 }
            && window.Opacity == 1, "Only the custom paper should use background opacity.");
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        DrainDispatcher();
        Check(buttons.All(button => button.ActualWidth >= 36) && Named<TextBlock>(window, "TitleText").ActualWidth >= 75
            && Named<Button>(window, "AppendButton").IsVisible && panel.ActualWidth <= window.MinWidth,
            "Narrow notes must keep their title and copy/add buttons accessible.");
        window.Width = 310;
        window.Height = 286;
        DrainDispatcher();
        string? copied = null;
        window.CopyText = value => copied = value;
        NoteClick(buttons[0]);
        Check(copied == note.ReadSections()![0].Text && copied.StartsWith("  ") && copied.EndsWith("  "),
            "One click must copy the exact multiline body without its heading.");
        const string edit = "客户已确认 ✅\r\n\r\n  保留缩进  ";
        boxes[1].Text = edit;
        runtime.RefreshDesktopNotes();
        NoteClick(buttons[1]);
        Check(copied == edit && panel.Children.OfType<TextBox>().Last() == boxes[1]
            && Named<Border>(window, "Surface").Background == paper, "Refresh must retain in-flight edits and clipboard targets.");
        window.CopyText = _ => throw new ExternalException();
        NoteClick(buttons[0]);
        Check(Named<TextBlock>(window, "NoteStatus").Text.Contains("重试") && copied == edit, "A busy clipboard should report a retry.");
        using (var locked = new FileStream(store.DataFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            window.FlushPendingChanges();
            Check(runtime.HasUnsavedChanges && note.ReadSections()![1].Text == edit, "A failed write must retain section edits for retry.");
        }
        Check(runtime.TrySavePendingChanges() && store.Load().Notes.Single().ReadSections()![1].Text == edit,
            "Retry must persist the new boundaries alongside the exact text.");
        runtime.State.Settings.WidgetTheme = "night";
        runtime.State.Settings.BackgroundOpacityPercent = 40;
        runtime.SaveAndRefresh();
        Check(Named<Border>(window, "Surface").Background.Opacity == 0.92 && boxes[0].FontSize == 14
            && runtime.State.Settings.MenuFontSize == 12, "Per-note appearance must survive global changes without affecting other windows.");
    }

    private static void CheckFoldedNote(AppRuntime runtime, StickyNoteWindow window, StickyNote note, AppDataStore store, string directory)
    {
        var width = window.Width;
        var height = window.Height;
        var panel = Named<StackPanel>(window, "SectionPanel");
        panel.Children.OfType<TextBox>().First().Text = "立即折叠前的输入";
        var click = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = UIElement.MouseLeftButtonDownEvent };
        typeof(MouseButtonEventArgs).GetProperty(nameof(MouseButtonEventArgs.ClickCount))!.SetValue(click, 2);
        Named<Border>(window, "HeaderSurface").RaiseEvent(click);
        DrainDispatcher();
        Check(click.Handled && note.IsCollapsed && window.ActualHeight is >= 45 and <= 48 && !panel.IsVisible && window.Width == width
            && Named<Border>(window, "HeaderSurface").ActualHeight >= 40 && Named<Button>(window, "FoldButton").IsVisible,
            $"Double-click must fold the body into one header (height {window.ActualHeight}).");
        window.Left += 7;
        window.Top = DesktopLayout.WorkAreaForWindow(window).Bottom - window.ActualHeight;
        runtime.TrySavePendingChanges();
        var saved = store.Load().Notes.Single();
        Check(saved.IsCollapsed && saved.DesktopHeight == height && saved.DesktopWidth == width && saved.DesktopLeft == window.Left
            && saved.ReadSections()![0].Text == "立即折叠前的输入", "Moving a folded note must retain the expanded size and latest body.");
        var path = Path.Combine(directory, "notes-backup.json");
        AppDataStore.Export(runtime.State, path);
        var imported = AppDataStore.ReadBackup(path);
        var restored = imported.Notes.Single();
        Check(imported.SchemaVersion == 5 && imported.Settings.NoteHotkeyEnabled && restored.Appearance == saved.Appearance
            && restored.ReadSections()!.SequenceEqual(saved.ReadSections()!), "Backup must restore the note and its display preferences.");
        runtime.RestoreWorkspace(imported);
        DrainDispatcher();
        var reopened = Application.Current.Windows.OfType<StickyNoteWindow>().Single();
        Check(reopened.ActualHeight <= 48 && restored.IsCollapsed, "A folded note must reopen folded.");
        NoteClick(Named<Button>(reopened, "FoldButton"));
        DrainDispatcher();
        Check(!restored.IsCollapsed && reopened.Width == width && reopened.Height == height && Math.Abs(reopened.ActualHeight - height) < 1
            && Named<StackPanel>(reopened, "SectionPanel").IsVisible, "Expanding after a restart must restore both dimensions.");
        Check(reopened.Top + reopened.ActualHeight <= DesktopLayout.WorkAreaForWindow(reopened).Bottom + 1,
            "Expanding a note dragged to the bottom edge must keep its body on screen.");
        NoteDialog(() => runtime.EditNote(restored), editor =>
        {
            Named<CheckBox>(editor, "SectionsCheck").IsChecked = false;
            Named<CheckBox>(editor, "CustomCheck").IsChecked = false;
            NoteClick(Named<Button>(editor, "SaveButton"));
        });
        Check(restored.Appearance is null && restored.SectionSpans is null && restored.Content == saved.Content
            && Named<TextBox>(reopened, "ContentBox").Text == saved.Content && Named<Border>(reopened, "Surface").Background is LinearGradientBrush,
            "Switching to ordinary mode must retain the entire note and restore its default appearance.");
        Named<TextBox>(reopened, "ContentBox").Text = "隐藏前的编辑";
        reopened.Close();
        Check(store.Load().Notes.Single() is { Content: "隐藏前的编辑", DesktopVisible: false }
            && !Application.Current.Windows.OfType<StickyNoteWindow>().Any(), "Closing must hide the note and commit the pending edit.");
    }

    private static void CheckNoteRecovery(string directory)
    {
        const string json = """
            {"schemaVersion":5,"personal":{"tasks":[],"notes":[{"title":"旧版","content":"  原文\n\n---\n\n保留  "},
            {"content":"完整保留","sectionSpans":[{"titleLength":1,"textLength":2147483647}]}]}}
            """;
        var path = Path.Combine(directory, "bad-note.json");
        File.WriteAllText(path, json);
        var store = new AppDataStore(path);
        var state = store.Load();
        Check(state.Notes[0] is { Appearance: null, SectionSpans: null, IsCollapsed: false, Content: "  原文\n\n---\n\n保留  " }
            && state.Notes[1] is { SectionSpans: null, Content: "完整保留" } && store.LastLoadWarning is not null
            && File.ReadAllText(Directory.GetFiles(directory, "bad-note.json.unreadable-*").Single()) == json,
            "Broken metadata must leave plain text intact and preserve the exact original before repair.");
        var longPath = Path.Combine(directory, new string('n', 215) + ".json");
        File.WriteAllText(longPath, json);
        var stopped = false;
        try { new AppDataStore(longPath).Load(); }
        catch (IOException) { stopped = true; }
        Check(stopped && File.ReadAllText(longPath) == json, "Repair must stop if a copy cannot be made.");
        try { AppDataStore.ReadBackup(path); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Broken note sections cannot replace a workspace.");
    }

}
