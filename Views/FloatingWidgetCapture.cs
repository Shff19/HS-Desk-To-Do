using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

public partial class FloatingWidgetWindow
{
    private QuickField _literalFields;
    private Action? _returnCaptureFocus;
    private bool _hideAfterCapture;
    private QuickPlan _quickPlan;
    private TodoPriority? _priorityOverride;
    private bool _syncingPriority;
    private bool _batch;
    private readonly HashSet<int> _excludedLines = [];
    private bool IsBatch => _batch || QuickTitleBox.Text.AsSpan().ContainsAny('\r', '\n');

    private void QuickTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_restoringDraft) return;
        if (_excludedLines.Count > 0)
        {
            // Preserve exclusions when adjoining lines are edited or new clipboard text is appended.
            var before = QuickCaptureBatch.Lines(_runtime.State.QuickDraft.Title);
            var after = QuickCaptureBatch.Lines(QuickTitleBox.Text);
            var start = 0;
            while (start < Math.Min(before.Length, after.Length) && before[start] == after[start]) start++;
            var suffix = 0;
            while (suffix < Math.Min(before.Length, after.Length) - start && before[^(suffix + 1)] == after[^(suffix + 1)]) suffix++;
            var previous = _excludedLines.ToArray();
            _excludedLines.Clear();
            foreach (var index in previous)
            {
                if (index < start) _excludedLines.Add(index);
                else if (index >= before.Length - suffix) _excludedLines.Add(index + after.Length - before.Length);
            }
        }
        SaveQuickDraft();
    }

    internal void ShowQuickCaptureFromHotkey(Action? returnFocus)
    {
        if (returnFocus is not null)
        {
            if (_returnCaptureFocus is null) _hideAfterCapture = !IsVisible;
            _returnCaptureFocus = returnFocus;
        }
        ShowQuickCapture();
    }

    private void FinishHotkeyCapture()
    {
        var returnFocus = _returnCaptureFocus;
        _returnCaptureFocus = null;
        if (returnFocus is null || _runtime.HasUnsavedChanges) return;
        if (_hideAfterCapture) _runtime.SetWidgetVisibility(false);
        returnFocus();
    }

    internal void ShowClipboardCapture(Action? returnFocus)
    {
        ShowQuickCaptureFromHotkey(returnFocus);
        if (!string.IsNullOrWhiteSpace(QuickTitleBox.Text))
        {
            QuickError("已保留上次草稿。点「粘贴」可在末尾追加剪贴板内容。");
            return;
        }
        PasteQuickText();
    }

    private void ClipboardHotkey_Click(object sender, RoutedEventArgs e)
        => _runtime.EnableClipboardCapture(ClipboardHotkeyBox.IsChecked == true);

    private void PasteQuick_Click(object sender, RoutedEventArgs e) => PasteQuickText();

    private void PasteQuickText()
    {
        try { AppendQuickText(Clipboard.GetText()); }
        catch (ExternalException) { QuickError("剪贴板正被使用，请重试。"); }
    }

    internal void AppendQuickText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) { QuickError("剪贴板中没有可用的文字。"); return; }
        var prefix = string.IsNullOrWhiteSpace(QuickTitleBox.Text) ? "" : QuickTitleBox.Text.TrimEnd() + Environment.NewLine;
        if (text.Length > QuickCaptureBatch.MaxTextLength - prefix.Length)
        {
            QuickError("文字过长，请分批粘贴（每批最多 65,536 个字符）。");
            return;
        }
        QuickTitleBox.Text = prefix + text.Trim();
        QuickTitleBox.CaretIndex = QuickTitleBox.Text.Length;
        QuickTitleBox.Focus();
    }

    private void BatchButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsBatch && QuickTitleBox.Text.AsSpan().ContainsAny('\r', '\n'))
        {
            QuickError("每行会生成一条待办，删除换行即可切回单条。");
            return;
        }
        _batch = !_batch;
        _excludedLines.Clear();
        SaveQuickDraft();
        QuickTitleBox.Focus();
    }

    private void QuickTemplates_Click(object sender, RoutedEventArgs e)
    {
        _returnCaptureFocus = null;
        CloseFlyouts();
        _runtime.ShowTaskTemplates();
    }

    private void QuickPlan_Click(object sender, RoutedEventArgs e)
    {
        var plan = Enum.Parse<QuickPlan>((string)((Button)sender).Tag);
        if (plan == QuickPlan.Later && (_quickCustomDue || _quickDueDays.HasValue || !string.IsNullOrWhiteSpace(QuickProjectBox.Text)))
        {
            QuickDetails.IsExpanded = true;
            QuickError("稍后按原文放入待整理，请先取消手选截止日并清空项目。");
            return;
        }
        _quickPlan = plan == _quickPlan ? QuickPlan.None : plan;
        if (_quickPlan == QuickPlan.Later) _priorityOverride = null;
        SaveQuickDraft();
        QuickTitleBox.Focus();
    }

    private void QuickUrgent_Click(object sender, RoutedEventArgs e)
    {
        _priorityOverride = _priorityOverride == TodoPriority.Urgent ? null : TodoPriority.Urgent;
        if (_quickPlan == QuickPlan.Later) _quickPlan = QuickPlan.None;
        SaveQuickDraft();
        QuickTitleBox.Focus();
    }

    private void QuickPriority_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingPriority || _restoringDraft || _isInitializing) return;
        _priorityOverride = QuickPriority.SelectedIndex > 0 ? (TodoPriority)(QuickPriority.SelectedIndex - 1) : null;
        SaveQuickDraft();
    }

    private void QuickError(string message)
    {
        QuickDateError.Text = message;
        QuickDateError.Visibility = Visibility.Visible;
        QuickScroll.ScrollToHome();
    }

    private QuickCaptureResult ReadQuickInput(string line, QuickField literal, DateTime today)
    {
        var due = _quickCustomDue ? _quickDueDate : _quickDueDays is { } days ? today.AddDays(days) : (DateTime?)null;
        return QuickCaptureBatch.Parse(line, due, QuickProjectBox.Text, today, literal, _quickPlan, _priorityOverride);
    }

    private void RefreshQuickPreview()
    {
        var today = DateTime.Today;
        var batch = IsBatch;
        HighlightDueChip(PlanToday, _quickPlan == QuickPlan.Today);
        HighlightDueChip(PlanTomorrow, _quickPlan == QuickPlan.Tomorrow);
        HighlightDueChip(PlanLater, _quickPlan == QuickPlan.Later);
        HighlightDueChip(QuickUrgent, _priorityOverride == TodoPriority.Urgent);
        _syncingPriority = true;
        try { QuickPriority.SelectedIndex = _priorityOverride is { } priority ? (int)priority + 1 : 0; }
        finally { _syncingPriority = false; }
        HighlightDueChip(BatchButton, batch);
        QuickHeading.Text = batch ? "逐行预览" : "快速记录";
        QuickTitleBox.MinHeight = batch ? 76 : 34;
        QuickDueOptions.IsEnabled = _quickPlan != QuickPlan.Later;
        FieldPreview.Visibility = batch ? Visibility.Collapsed : Visibility.Visible;
        BatchScroll.Visibility = batch ? Visibility.Visible : Visibility.Collapsed;
        var plan = _quickPlan switch
        {
            QuickPlan.Today => "今天做 · ", QuickPlan.Tomorrow => "明天做 · ",
            QuickPlan.Later => "稍后按原文保存 · ", _ => ""
        };
        if (batch)
        {
            RenderBatchPreview(today, plan);
            return;
        }
        BatchPreview.Children.Clear();
        SaveQuickButton.Content = "保存";
        var recognized = ReadQuickInput(QuickTitleBox.Text, QuickField.None, today);
        var result = _literalFields == QuickField.None ? recognized : ReadQuickInput(QuickTitleBox.Text, _literalFields, today);
        var inbox = result.Fields == QuickField.None && _quickPlan is QuickPlan.Later or QuickPlan.None;
        QuickPreviewTitle.Text = result.Title.Length == 0 ? $"{plan}输入标题，回车保存 · Shift+Enter 换行"
            : $"{plan}{(inbox ? "个人待整理" : "待办")}：{result.Title}";
        ShowField(PreviewDeadline, QuickField.Deadline, $"截止 {recognized.DueDate:M/d}");
        ShowField(PreviewReminder, QuickField.Reminder, $"提醒 {recognized.ReminderAt:M/d HH:mm}");
        ShowField(PreviewProject, QuickField.Project, $"项目 {recognized.Project}");
        ShowField(PreviewPriority, QuickField.Priority, recognized.Priority switch
        {
            TodoPriority.High => "高优先级", TodoPriority.Urgent => "紧急", TodoPriority.Low => "低优先级", _ => "普通优先级"
        });

        void ShowField(CheckBox box, QuickField field, string label)
        {
            box.Tag = field;
            box.Content = label;
            box.Visibility = recognized.Fields.HasFlag(field) ? Visibility.Visible : Visibility.Collapsed;
            box.IsEnabled = field != QuickField.Priority || !_priorityOverride.HasValue;
            box.IsChecked = !box.IsEnabled || !_literalFields.HasFlag(field);
            box.SetResourceReference(ForegroundProperty, "TextBrush");
        }
    }

    private void RenderBatchPreview(DateTime today, string plan)
    {
        var lines = QuickCaptureBatch.Lines(QuickTitleBox.Text);
        BatchPreview.Children.Clear();
        void UpdateCount()
        {
            var selected = Enumerable.Range(0, lines.Length).Count(i => !_excludedLines.Contains(i));
            QuickPreviewTitle.Text = $"{plan}每行一条 · 已选 {selected}/{lines.Length} · Ctrl+Enter 保存";
            SaveQuickButton.Content = $"保存 {selected}";
        }
        UpdateCount();
        if (lines.Length > QuickCaptureBatch.Limit)
        {
            QuickPreviewTitle.Text = "超过 100 条，请分批录入。";
            SaveQuickButton.Content = "保存";
            return;
        }
        for (int index = 0; index < lines.Length; index++)
        {
            var i = index;
            var row = ReadQuickInput(lines[i], _literalFields, today);
            var summary = row.Title;
            if (row.DueDate.HasValue) summary += $" · 截止 {row.DueDate:M/d}";
            if (row.ReminderAt.HasValue) summary += $" · 提醒 {row.ReminderAt:M/d HH:mm}";
            if (row.Project.Length > 0) summary += $" · #{row.Project}";
            if (row.Fields.HasFlag(QuickField.Priority))
                summary += row.Priority switch { TodoPriority.Urgent => " · 紧急", TodoPriority.High => " · 高", TodoPriority.Low => " · 低", _ => " · 普通" };
            var check = new CheckBox
            {
                IsChecked = !_excludedLines.Contains(i), Margin = new Thickness(0, 3, 0, 3),
                Content = new TextBlock { Text = summary, TextWrapping = TextWrapping.Wrap, MaxWidth = 288 }
            };
            check.Click += (_, _) =>
            {
                if (check.IsChecked == true) _excludedLines.Remove(i); else _excludedLines.Add(i);
                UpdateCount();
                SaveQuickDraft(updatePreview: false);
            };
            BatchPreview.Children.Add(check);
        }
    }

    private void SaveQuickTask()
    {
        var lines = QuickCaptureBatch.Lines(QuickTitleBox.Text);
        if (lines.Length == 0) { QuickError("请先填写待办标题。"); QuickTitleBox.Focus(); return; }
        if (lines.Length > QuickCaptureBatch.Limit) { QuickError("每批最多 100 条，请分批录入。"); return; }
        if (_quickCustomDue && (_quickDateInvalid || _quickDueDate is null))
        {
            QuickDetails.IsExpanded = true;
            QuickError("请选择有效的到期日期。");
            QuickDueDatePicker.Focus();
            return;
        }
        string? source = null;
        if (!string.IsNullOrWhiteSpace(QuickSourceBox.Text) && !ShortcutTarget.TryCaptureSource(QuickSourceBox.Text, out source))
        {
            QuickDetails.IsExpanded = QuickSourceExpander.IsExpanded = true;
            QuickError("来源需为本机完整路径或 http/https 网页地址。");
            QuickSourceBox.Focus();
            return;
        }
        var today = DateTime.Today;
        var batch = IsBatch;
        var rows = lines.Where((_, i) => !batch || !_excludedLines.Contains(i))
            .Select(line => ReadQuickInput(line, _literalFields, today)).ToList();
        if (rows.Count == 0) { QuickError("请至少勾选一行。"); return; }
        if (rows.Any(row => string.IsNullOrWhiteSpace(row.Title))) { QuickError("请检查每一行的待办标题。"); return; }
        DateTime? plan = _quickPlan switch { QuickPlan.Today => today, QuickPlan.Tomorrow => today.AddDays(1), _ => null };
        if (_returnCaptureFocus is null) _personalOpen = true;
        _quickOpen = false;
        ClearQuickDraft();
        var tasks = _runtime.AddQuickTasks(rows, source, plan);
        var first = tasks[0];
        var message = first.NeedsTriage ? "已放入个人待整理：" : FilterTasks().Contains(first) ? "已添加：" : "已添加，当前筛选未显示：";
        if (_runtime.HasUnsavedChanges) _runtime.Announce($"已加入 {tasks.Count} 项，等待重试保存，请勿重复录入。");
        else if (tasks.Count == 1) _runtime.Announce(message + first.Title, first.Id);
        else _runtime.Announce($"已添加 {tasks.Count} 项待办。");
        FinishHotkeyCapture();
    }

    private void QuickTitleBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
        if (IsBatch && !Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
        e.Handled = true;
        SaveQuickTask();
    }

    private void QuickField_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: QuickField field } box) return;
        if (box.IsChecked == true) _literalFields &= ~field;
        else _literalFields |= field;
        SaveQuickDraft();
    }

    private void PasteSource_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var files = Clipboard.GetFileDropList();
            if (files.Count == 1) QuickSourceBox.Text = files[0] ?? "";
            else if (Clipboard.ContainsText()) QuickSourceBox.Text = Clipboard.GetText().Trim();
            else QuickSourceBox.Focus();
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException) { QuickSourceBox.Focus(); }
    }

    private void ClearQuickDraft()
    {
        _draftTimer.Stop();
        _runtime.State.QuickDraft = new();
        RestoreQuickDraft();
        QuickDateError.Visibility = Visibility.Collapsed;
    }

}
