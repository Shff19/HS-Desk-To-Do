using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace DeskTodoWidget.Views;

public partial class FloatingWidgetWindow
{
    private void InitializeFlyouts()
    {
        QuickPopup.CustomPopupPlacementCallback = PlaceFlyout;
        ShortcutsPopup.CustomPopupPlacementCallback = PlaceFlyout;
        InitializeShortcutControls();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                _returnCaptureFocus = null;
                _shortcutsOpen = false;
            }
            RefreshFlyouts();
        };
        Deactivated += (_, _) =>
        {
            if (_shortcutsOpen) CloseFlyouts();
            if (_quickOpen && !QuickDueDatePicker.IsDropDownOpen)
            {
                _returnCaptureFocus = null;
                _quickOpen = false;
                RefreshFlyouts();
            }
        };
        PreviewMouseDown += (_, e) =>
        {
            // A Popup has a separate presentation source but shares the logical event route.
            if (e.OriginalSource is not Visual hit || PresentationSource.FromVisual(hit) != PresentationSource.FromVisual(this)) return;
            if ((_shortcutsOpen && !AddShortcutButton.IsMouseOver) || (_quickOpen && !AddTodoButton.IsMouseOver))
            {
                _returnCaptureFocus = null;
                _quickOpen = _shortcutsOpen = false;
                RefreshFlyouts();
            }
        };
    }

    private void RefreshFlyouts()
    {
        QuickPanel.Visibility = _quickOpen ? Visibility.Visible : Visibility.Collapsed;
        ShortcutsPanel.Visibility = _shortcutsOpen ? Visibility.Visible : Visibility.Collapsed;
        QuickPopup.IsOpen = IsVisible && _quickOpen;
        ShortcutsPopup.IsOpen = IsVisible && _shortcutsOpen;
    }

    private CustomPopupPlacement[] PlaceFlyout(Size size, Size target, Point offset)
    {
        var gap = 6 * VisualTreeHelper.GetDpi(this).DpiScaleX;
        var positions = new[]
        {
            new Point(target.Width + gap, 0), new Point(-size.Width - gap, 0),
            new Point(0, target.Height + gap), new Point(0, -size.Height - gap)
        };
        // WPF placement coordinates are device pixels relative to the target.
        var origin = GlassSurface.PointToScreen(new Point());
        var notes = Application.Current.Windows.OfType<StickyNoteWindow>().Where(n => n.IsVisible)
            .Select(n => new Rect(n.PointToScreen(new Point()), n.PointToScreen(new Point(n.ActualWidth, n.ActualHeight)))).ToArray();
        double CoveredArea(Point point)
        {
            var bounds = new Rect(new Point(origin.X + point.X, origin.Y + point.Y), size);
            return notes.Select(note => Rect.Intersect(bounds, note)).Where(r => !r.IsEmpty).Sum(r => r.Width * r.Height);
        }
        return positions.OrderBy(CoveredArea).Select(p => new CustomPopupPlacement(p,
            p.Y == 0 ? PopupPrimaryAxis.Vertical : PopupPrimaryAxis.Horizontal)).ToArray();
    }

    private void CloseFlyout_Click(object sender, RoutedEventArgs e) => CloseFlyouts();

    private void CloseFlyouts()
    {
        var wasQuick = _quickOpen;
        _quickOpen = _shortcutsOpen = false;
        if (wasQuick)
        {
            _draftTimer.Stop();
            _runtime.PersistState();
        }
        RefreshFlyouts();
        if (wasQuick) FinishHotkeyCapture();
    }
}
