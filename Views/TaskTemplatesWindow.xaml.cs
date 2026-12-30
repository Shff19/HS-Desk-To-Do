using System.Windows;
using System.Windows.Controls;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

public partial class TaskTemplatesWindow : Window
{
    private readonly AppRuntime _runtime;
    private TaskTemplate? _selected;
    private bool _loading;
    private bool _modified;

    internal TaskTemplatesWindow(AppRuntime runtime, TodoTask? source)
    {
        _runtime = runtime;
        InitializeComponent();
        ThemedWindows.Prepare(this);
        Loaded += (_, _) => DesktopLayout.FitDialog(this);
        Form.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler(FormChanged));
        PriorityBox.SelectionChanged += FormChanged;
        Closing += (_, e) => { if (!_runtime.IsExiting && !CanDiscard()) e.Cancel = true; };
        LoadForm(source is null ? runtime.State.Personal.TaskTemplates.FirstOrDefault() : null, source);
    }

    private void FormChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _modified = true;
        StatusText.Text = _selected is null ? "先保存模板，即可从这里创建待办。"
            : "直接创建只使用这次的修改。要更新模板，请点「保存模板」。";
    }

    private bool CanDiscard() => !_modified || ThemedMessageBox.Show(this, "放弃未保存的模板修改？",
        "个人任务模板", MessageBoxButton.YesNo) == MessageBoxResult.Yes;

    private void LoadForm(TaskTemplate? selected, TodoTask? source = null)
    {
        _loading = true;
        try
        {
            _selected = selected;
            Templates.ItemsSource = _runtime.State.Personal.TaskTemplates.ToList();
            Templates.SelectedItem = selected;
            Placeholder.Visibility = selected is null ? Visibility.Visible : Visibility.Collapsed;
            var template = selected ?? (source is null ? new TaskTemplate() : TaskTemplate.FromTask(source));
            NameBox.Text = template.Name;
            TitleBox.Text = template.Title;
            ProjectBox.Text = template.Project;
            CategoryBox.Text = template.Category;
            PriorityBox.SelectedIndex = (int)template.Priority;
            StepsBox.Text = string.Join(Environment.NewLine, template.Steps);
            NotesBox.Text = template.Notes;
            DueDaysBox.Text = template.DueDays?.ToString() ?? "";
            ReminderDaysBox.Text = template.ReminderDays?.ToString() ?? "";
            TimeBox.Text = template.ReminderMinute is { } t ? DayPlan.Clock(t) : "";
            CreateButton.IsEnabled = DeleteButton.IsEnabled = selected is not null;
            StatusText.Text = source is not null ? "已复制内容和子任务。原日期、提醒、重复规则与完成记录已略过。"
                : selected is null ? "填写标题后保存模板，以后可重复套用。" : "创建独立待办，子任务从头开始。";
            _modified = false;
        }
        finally { _loading = false; }
    }

    private void Templates_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || Templates.SelectedItem is not TaskTemplate template) return;
        if (CanDiscard())
        {
            PlanToday.IsChecked = false;
            LoadForm(template);
        }
        else
        {
            _loading = true;
            Templates.SelectedItem = _selected;
            _loading = false;
        }
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        if (!CanDiscard()) return;
        LoadForm(null);
        PlanToday.IsChecked = false;
        NameBox.Focus();
    }

    private TaskTemplate? ReadForm()
    {
        static int? Days(string text) => string.IsNullOrWhiteSpace(text) ? null
            : int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var days) ? days : -1;
        int? minute = null;
        if (!string.IsNullOrWhiteSpace(TimeBox.Text))
        {
            if (!TimeOnly.TryParseExact(TimeBox.Text.Trim(), ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            {
                StatusText.Text = "请填写有效时间，例如 09:30。";
                return null;
            }
            minute = time.Hour * 60 + time.Minute;
        }
        var template = new TaskTemplate
        {
            Id = _selected?.Id ?? Guid.NewGuid(),
            Name = string.IsNullOrWhiteSpace(NameBox.Text) ? TitleBox.Text.Trim() : NameBox.Text.Trim(),
            Title = TitleBox.Text.Trim(), Project = ProjectBox.Text.Trim(), Category = CategoryBox.Text.Trim(),
            Priority = (TodoPriority)PriorityBox.SelectedIndex, Notes = NotesBox.Text.Trim(),
            Steps = QuickCaptureBatch.Lines(StepsBox.Text).ToList(),
            DueDays = Days(DueDaysBox.Text), ReminderDays = Days(ReminderDaysBox.Text), ReminderMinute = minute
        };
        if (template.ValidationError() is not { } error) return template;
        StatusText.Text = error;
        return null;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (ReadForm() is not { } template) return;
        if (_runtime.SaveTemplate(template) is { } error) { StatusText.Text = error; return; }
        LoadForm(template);
        StatusText.Text = _runtime.LastSaveError is null ? "已保存模板。点「创建待办」即可套用。"
            : "模板仍在内存中，写入失败，将自动重试。请勿强制退出。";
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } template || ThemedMessageBox.Show(this,
            $"删除模板「{template.Name}」及未保存的修改？已创建的待办将保留。",
            "删除模板", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        _runtime.RemoveTemplate(template);
        LoadForm(_runtime.State.Personal.TaskTemplates.FirstOrDefault());
        if (_runtime.LastSaveError is not null) StatusText.Text = "删除尚未写入磁盘，将自动重试。";
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null || ReadForm() is not { } template) return;
        var now = DateTime.Now;
        if (template.ReminderDays == 0 && template.ReminderMinute <= now.TimeOfDay.TotalMinutes
            && ThemedMessageBox.Show(this, "今天的提醒时间已过，创建后可能立即提醒。继续创建？",
                "确认提醒", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        try { _runtime.AddFromTemplate(template, now.Date, PlanToday.IsChecked == true); }
        catch (InvalidDataException ex) { StatusText.Text = ex.Message; return; }
        _modified = false;
        Close();
    }
}
