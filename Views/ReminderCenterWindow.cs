using System.Windows;
using System.Windows.Controls;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

public sealed class ReminderCenterWindow : Window
{
    private readonly AppRuntime _runtime;
    private readonly StackPanel _items = new() { Margin = new Thickness(18) };
    private readonly HashSet<Guid> _included = [];
    private bool _summary;
    private (TodoTask Task, string Title, string? Follow)[] _displayed = [];
    public ReminderCenterWindow(AppRuntime runtime)
    {
        ThemedWindows.Prepare(this);
        _runtime = runtime; Title = "到时提醒"; Width = 390; Height = 360; MinHeight = 200;
        Icon = runtime.ManagementWindow?.Icon;
        Topmost = true; ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "AppBackgroundBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");
        Content = new ScrollViewer { Content = _items, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Loaded += (_, _) => { var area = DesktopLayout.WorkAreaForWindow(this); Left = area.Right - ActualWidth - 16; Top = area.Bottom - ActualHeight - 16; DesktopLayout.FitDialog(this); };
        runtime.StateChanged += Refresh;
        Closed += (_, _) => runtime.StateChanged -= Refresh;
    }
    private void Refresh(object? sender, EventArgs e) => RefreshInbox();

    internal void Include(IEnumerable<Guid> ids, int deferred)
    {
        _included.UnionWith(ids);
        _summary = deferred > 0;
        RefreshInbox();
    }

    internal void RefreshInbox()
    {
        var pending = _runtime.State.ReminderInbox.ToHashSet();
        _included.IntersectWith(pending);
        var tasks = _runtime.State.Tasks.Where(t => _included.Contains(t.Id) && !t.IsDeleted && !t.IsCompleted)
            .OrderByDescending(t => t.Priority)
            .Select(t => (Task: t, t.Title, Follow: _runtime.State.Personal.PendingAlerts.GetValueOrDefault(t.Id)?.FollowUp == true
                && t.FollowUp is { } f ? $"跟进 {f.At:M/d HH:mm} · {f.Reason}" : null)).ToArray();
        if (tasks.Length == 0) { Close(); return; }
        Title = _summary ? $"免打扰结束 · {tasks.Length} 项待处理" : "到时提醒";
        if (_displayed.SequenceEqual(tasks)) return;
        _displayed = tasks;
        _items.Children.Clear();
        foreach (var (task, title, follow) in tasks)
        {
            _items.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
            if (follow is not null) _items.Children.Add(new TextBlock { Text = follow, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
            var actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 18) };
            void Add(string label, Action action) { var button = new Button { Content = label, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 6, 10, 6) }; button.Click += (_, _) => action(); actions.Children.Add(button); }
            Add("完成", () => _runtime.ToggleTaskCompleted(task, true));
            Add("10 分钟后", () => _runtime.SnoozeTask(task, TimeSpan.FromMinutes(10)));
            Add("1 小时后", () => _runtime.SnoozeTask(task, TimeSpan.FromHours(1)));
            Add("明天早上", () => _runtime.SnoozeTaskUntil(task, _runtime.TomorrowMorning()));
            Add("选择时间…", () =>
            {
                if (SnoozeTimeWindow.TryPick(this, _runtime.TomorrowMorning(), out var when))
                {
                    _runtime.SnoozeTaskUntil(task, when);
                }
            });
            Add("详情", () => _runtime.ShowTaskDetails(task));
            if (follow is not null) Add("收到反馈", () => _runtime.SetFollowUp(task, null));
            Add("知道了", () => _runtime.DismissTaskReminder(task));
            _items.Children.Add(actions);
        }
    }
}
