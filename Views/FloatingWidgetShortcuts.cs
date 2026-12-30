using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

public partial class FloatingWidgetWindow
{
    private const string ShortcutDragFormat = "DeskTodoWidget.ShortcutId";
    private QuickShortcut? _draggingShortcut;

    private void InitializeShortcutControls()
    {
        ShortcutViewport.Background = Brushes.Transparent;
        AttachShortcutTarget(ShortcutViewport, "favorites", null);
        ShortcutGroupsScroll.PreviewDragOver += (_, e) =>
        {
            if (_draggingShortcut is null) return;
            var y = e.GetPosition(ShortcutGroupsScroll).Y;
            if (y < 20) ShortcutGroupsScroll.LineUp();
            else if (y > ShortcutGroupsScroll.ActualHeight - 20) ShortcutGroupsScroll.LineDown();
        };
        foreach (var size in new[] { 20, 24, 28, 32 })
        {
            var choice = new Button
            {
                Tag = size, Content = size.ToString(), Style = (Style)FindResource("PanelButton"),
                Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 5, 0)
            };
            choice.Click += (_, _) =>
            {
                if (_runtime.State.Settings.ShortcutIconSize == size) return;
                _runtime.State.Settings.ShortcutIconSize = size;
                _runtime.SaveAndRefresh();
            };
            ShortcutSizes.Children.Add(choice);
        }
    }

    private void RenderShortcutGroups(HashSet<Guid> favorites)
    {
        var groups = ShortcutLayout.Ordered(_runtime.State.Shortcuts).ToLookup(ShortcutLayout.GroupOf);
        foreach (var (key, label) in ShortcutLayout.Groups)
        {
            var items = groups[key].ToList();
            if (key == "files" && items.Count == 0) continue;
            var section = new StackPanel { Tag = key, Background = Brushes.Transparent };
            var title = new TextBlock
            {
                Text = items.Count > 0 ? $"{label} · {items.Count}" : $"{label} · 可拖入",
                FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 6, 0, 6)
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            section.Children.Add(title);
            var tiles = new WrapPanel();
            foreach (var item in items)
                tiles.Children.Add(CreateShortcutButton(item, favorites.Contains(item.Id), key));
            section.Children.Add(tiles);
            AttachShortcutTarget(section, key, null);
            BackupShortcutPanel.Children.Add(section);
        }
    }

    private void AttachShortcutDrag(Button button, QuickShortcut shortcut)
    {
        Point? start = null;
        button.PreviewMouseLeftButtonDown += (_, e) => start = e.GetPosition(button);
        button.LostMouseCapture += (_, _) => start = null;
        button.PreviewMouseMove += (_, e) =>
        {
            if (start is not { } origin || e.LeftButton != MouseButtonState.Pressed || !button.IsMouseCaptured) return;
            var delta = e.GetPosition(button) - origin;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            e.Handled = true;
            // Release ButtonBase's press before entering the nested drag loop, including on Esc.
            button.ReleaseMouseCapture();
            _draggingShortcut = shortcut;
            try
            {
                DragDrop.DoDragDrop(button, new DataObject(ShortcutDragFormat, shortcut.Id.ToString()), DragDropEffects.Move);
            }
            finally { _draggingShortcut = null; }
        };
    }

    private void AttachShortcutTarget(Panel panel, string group, QuickShortcut? anchor)
        => ConfigureDrop(panel, Panel.BackgroundProperty, group, anchor);
    private void AttachShortcutTarget(Button tile, string group, QuickShortcut anchor)
        => ConfigureDrop(tile, Control.BackgroundProperty, group, anchor);

    private void ConfigureDrop(FrameworkElement target, DependencyProperty background, string group, QuickShortcut? anchor)
    {
        target.AllowDrop = true;
        var original = target.ReadLocalValue(background);
        void Restore()
        {
            if (original == DependencyProperty.UnsetValue) target.ClearValue(background);
            else target.SetValue(background, original);
        }
        bool CanMove(DragEventArgs e) => _draggingShortcut is { } item && e.AllowedEffects.HasFlag(DragDropEffects.Move)
            && e.Data.GetData(ShortcutDragFormat, false) is string id && item.Id.ToString() == id;
        target.DragOver += (_, e) =>
        {
            if (!CanMove(e)) return;
            e.Handled = true;
            e.Effects = anchor == _draggingShortcut ? DragDropEffects.None : DragDropEffects.Move;
            if (e.Effects == DragDropEffects.Move) target.SetResourceReference(background, "AccentSoftBrush");
        };
        target.DragLeave += (_, _) => Restore();
        target.Drop += (_, e) =>
        {
            Restore();
            if (!CanMove(e)) return;
            e.Handled = true;
            e.Effects = DragDropEffects.Move;
            var after = e.GetPosition(target).X >= target.ActualWidth / 2;
            _runtime.MoveShortcut(_draggingShortcut!, group, anchor, after);
        };
    }
}
