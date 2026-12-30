using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

public partial class StickyNoteWindow : Window
{
    private readonly AppRuntime _runtime;
    private readonly StickyNote _note;
    private readonly DispatcherTimer _positionSaveTimer;
    private bool _closingForRuntime;
    private bool _isInitializing = true;
    private bool _contentPending;
    private bool _loadingContent;
    private readonly List<(string Title, TextBox Body)> _sections = [];
    private (string Content, NoteSectionSpan[]? Spans)? _displayed;
    private (WidgetThemeDefinition Theme, string Color, int Opacity, NoteAppearance? Custom)? _appearance;
    private readonly IReadOnlyList<Thumb> _resizeHandles;
    private readonly double _expandedMinHeight;
    private double _expandedHeight;
    private Point? _dragStart;
    internal Action<string> CopyText { get; set; } = Clipboard.SetText;

    public StickyNoteWindow(AppRuntime runtime, StickyNote note)
    {
        _runtime = runtime;
        _note = note;
        _positionSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _positionSaveTimer.Tick += (_, _) =>
        {
            _positionSaveTimer.Stop();
            FlushPendingChanges();
        };

        InitializeComponent();
        DesktopLayout.OnDpiChange(this, RepositionToVisibleDesktop);
        WorkspaceSearchWindow.Bind(this, runtime);
        _resizeHandles = BorderResize.Attach(this, FlushPendingChanges);
        _expandedMinHeight = MinHeight;
        if (note.HasSavedSize) Width = note.DesktopWidth;
        _expandedHeight = note.HasSavedSize ? note.DesktopHeight : Height;
        ApplyFold();
        _runtime.StateChanged += Runtime_StateChanged;
        RefreshFromNote();
        Loaded += (_, _) =>
        {
            RepositionToVisibleDesktop();
            _isInitializing = false;
        };
    }

    public void RefreshFromNote()
    {
        var settings = _runtime.State.Settings;
        _runtime.ApplyResourcesIfChanged();
        TitleText.Text = _note.Title;
        var displayed = (_note.Content, _note.SectionSpans);
        if (!_contentPending && _displayed != displayed) LoadContent();
        Topmost = _runtime.ShouldNoteBeTopmost(_note);
        var theme = WidgetThemeCatalog.GetTheme(settings.WidgetTheme);
        var appearance = (theme, _note.Color, settings.BackgroundOpacityPercent, _note.Appearance);
        if (_appearance == appearance) return;
        _appearance = appearance;
        if (!WidgetThemeCatalog.TryNormalizeTextColor(_note.Color, out _, out var noteColor))
            noteColor = Color.FromRgb(255, 244, 184);
        var font = "Microsoft YaHei UI";
        var size = 12;
        var opacity = settings.BackgroundOpacityPercent;
        if (_note.Appearance is { } custom &&
            WidgetThemeCatalog.TryNormalizeTextColor(custom.TextColor, out _, out var ink) &&
            WidgetThemeCatalog.TryNormalizeTextColor(custom.BackgroundColor, out _, out var paper))
        {
            if (TypographySettings.FontNames.Contains(custom.FontFamily)) font = custom.FontFamily;
            size = Math.Clamp(custom.FontSize, 10, 24);
            opacity = Math.Clamp(custom.BackgroundOpacity, 0, 100);
            Surface.Background = new SolidColorBrush(paper) { Opacity = opacity / 100.0 };
            HeaderSurface.Background = BodySurface.Background = Brushes.Transparent;
            Resources["NoteInk"] = new SolidColorBrush(ink);
        }
        else
        {
            var background = (LinearGradientBrush)CreateGlassNoteBrush(noteColor, theme);
            background.Opacity = opacity / 100.0;
            Surface.Background = background;
            HeaderSurface.Background = new SolidColorBrush(Color.FromArgb(24, noteColor.R, noteColor.G, noteColor.B));
            BodySurface.Background = new SolidColorBrush(Color.FromRgb(250, 251, 253));
            Resources["NoteInk"] = new SolidColorBrush(Color.FromRgb(36, 52, 75));
        }
        Resources["NoteFont"] = TypographySettings.Family(font);
        Resources["NoteSize"] = (double)size;
        Surface.BorderBrush = WidgetThemeCatalog.CreateMetalEdge(opacity);
        AccentBar.Background = new SolidColorBrush(Color.FromArgb(235, noteColor.R, noteColor.G, noteColor.B));
    }

    private void LoadContent()
    {
        _loadingContent = true;
        try
        {
            var sections = _note.ReadSections();
            _sections.Clear();
            SectionPanel.Children.Clear();
            ContentBox.Visibility = sections is null ? Visibility.Visible : Visibility.Collapsed;
            ContentBox.Text = sections is null ? _note.Content : "";
            SectionPanel.Visibility = sections is null ? Visibility.Collapsed : Visibility.Visible;
            AppendButton.Visibility = sections is { Length: < StickyNote.MaxSections } ? Visibility.Visible : Visibility.Collapsed;
            if (sections is not null)
                foreach (var section in sections) AddSectionRow(section);
            _displayed = (_note.Content, _note.SectionSpans);
            UpdateHint();
        }
        finally { _loadingContent = false; }
    }

    private void UpdateHint() => NoteStatus.Text = _sections.Count == 0 ? "直接输入自动保存 · 双击标题折叠" : $"{_sections.Count} 段 · 自动保存";

    private void AddSectionRow(NoteSection section)
    {
        var number = _sections.Count + 1;
        var label = string.IsNullOrWhiteSpace(section.Title) ? $"第 {number} 段" : section.Title;
        var header = new DockPanel { Margin = new(0, 0, 0, 3) };
        var body = new TextBox { Style = (Style)FindResource("NoteText"), Text = section.Text, Padding = new(0), Margin = new(0, 0, 2, 4) };
        AutomationProperties.SetName(body, label + " 正文");
        _sections.Add((section.Title, body));
        var copy = new Button { Content = "复制", Style = (Style)FindResource("GhostButton"), FontSize = 11,
            Margin = new(4, 0, 2, 0), Padding = new(7, 2, 7, 2), ToolTip = "只复制这一段的正文" };
        AutomationProperties.SetName(copy, "复制 " + label);
        copy.Click += (_, _) =>
        {
            if (body.Text.Length == 0) { NoteStatus.Text = "这段还没有正文"; return; }
            try { CopyText(body.Text); NoteStatus.Text = $"已复制第 {number} 段"; }
            catch (ExternalException) { NoteStatus.Text = "剪贴板忙，请重试"; }
        };
        DockPanel.SetDock(copy, Dock.Right);
        header.Children.Add(copy);
        var title = new TextBlock { Text = label, ToolTip = label, TextTrimming = TextTrimming.CharacterEllipsis,
            FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        title.SetResourceReference(TextBlock.ForegroundProperty, "NoteInk");
        title.SetResourceReference(TextBlock.FontFamilyProperty, "NoteFont");
        title.SetResourceReference(TextBlock.FontSizeProperty, "NoteSize");
        header.Children.Add(title);
        if (number > 1) SectionPanel.Children.Add(new Separator { Margin = new(0, 2, 2, 6) });
        SectionPanel.Children.Add(header);
        SectionPanel.Children.Add(body);
    }

    private void Runtime_StateChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(RefreshFromNote);
            return;
        }

        RefreshFromNote();
    }

    private static Brush CreateGlassNoteBrush(Color noteColor, WidgetThemeDefinition theme)
    {
        if (theme.Dark)
        {
            theme = new WidgetThemeDefinition(
                Color.FromRgb(244, 246, 248),
                Color.FromRgb(236, 239, 242),
                Color.FromRgb(228, 232, 236),
                Color.FromRgb(176, 186, 196));
        }

        var brush = WidgetThemeCatalog.CreateMetalBrush(theme, false);
        foreach (var stop in brush.GradientStops) stop.Color = Blend(stop.Color, noteColor, 0.04);
        return brush;
    }

    private static Color Blend(Color basis, Color accent, double accentAmount)
    {
        var amount = Math.Clamp(accentAmount, 0, 1);
        return Color.FromRgb(
            (byte)Math.Clamp(Math.Round(basis.R * (1 - amount) + accent.R * amount), 0, 255),
            (byte)Math.Clamp(Math.Round(basis.G * (1 - amount) + accent.G * amount), 0, 255),
            (byte)Math.Clamp(Math.Round(basis.B * (1 - amount) + accent.B * amount), 0, 255));
    }

    public void CloseForRuntime()
    {
        _closingForRuntime = true;
        Close();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (e.ClickCount == 2) { ToggleFold(); return; }
        _dragStart = e.GetPosition(this);
        HeaderSurface.CaptureMouse();
    }

    private void Header_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _dragStart = null;
        HeaderSurface.ReleaseMouseCapture();
    }

    private void Header_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is not { } start || e.LeftButton != MouseButtonState.Pressed || !HeaderSurface.IsMouseCaptured) return;
        var delta = e.GetPosition(this) - start;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragStart = null;
        HeaderSurface.ReleaseMouseCapture();
        DragMove();
        RepositionToVisibleDesktop();
    }

    private void FoldButton_Click(object sender, RoutedEventArgs e) => ToggleFold();

    private void ToggleFold()
    {
        CapturePendingChanges();
        if (!_note.IsCollapsed) _expandedHeight = Height;
        _note.IsCollapsed = !_note.IsCollapsed;
        ApplyFold();
        UpdateLayout();
        DesktopLayout.ClampWindow(this);
        CapturePendingChanges();
        _runtime.PersistState();
    }

    private void ApplyFold()
    {
        var folded = _note.IsCollapsed;
        FoldButton.Content = folded ? "▸" : "▾";
        var label = folded ? "展开便签" : "折叠便签";
        FoldButton.ToolTip = label;
        AutomationProperties.SetName(FoldButton, label);
        HeaderSurface.ToolTip = $"双击{label} · 拖动移动";
        BodySurface.Visibility = Footer.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;
        foreach (var handle in _resizeHandles) handle.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;
        ResizeMode = folded ? ResizeMode.NoResize : ResizeMode.CanResizeWithGrip;
        MinHeight = folded ? 46 : _expandedMinHeight;
        Height = folded ? MinHeight : _expandedHeight;
    }

    private void AppendButton_Click(object sender, RoutedEventArgs e)
    {
        _runtime.EditNote(_note, appendSection: true);
    }

    private void Window_LocationChanged(object? sender, EventArgs e)
    {
        if (_isInitializing || _runtime.IsExiting)
        {
            return;
        }

        _positionSaveTimer.Stop();
        _positionSaveTimer.Start();
    }

    private void EditButton_Click(object sender, RoutedEventArgs e)
    {
        _runtime.EditNote(_note);
    }

    private void HideButton_Click(object sender, RoutedEventArgs e) => Close();

    private void ContentBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_isInitializing || _loadingContent) return;
        _contentPending = true;
        UpdateHint();

        _positionSaveTimer.Stop();
        _positionSaveTimer.Start();
    }

    private void ContentBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_contentPending && !_loadingContent && !_runtime.IsExiting) FlushPendingChanges();
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_isInitializing || _runtime.IsExiting)
        {
            return;
        }

        _positionSaveTimer.Stop();
        _positionSaveTimer.Start();
    }

    public void RepositionToVisibleDesktop()
    {
        var area = DesktopLayout.WorkAreaForWindow(this);
        MaxWidth = Math.Max(MinWidth, area.Width);
        MaxHeight = Math.Max(MinHeight, area.Height);
        DesktopLayout.ClampWindow(this);
    }

    public void FlushPendingChanges()
    {
        if (CapturePendingChanges()) _runtime.PersistState();
    }

    internal bool CapturePendingChanges()
    {
        _positionSaveTimer.Stop();
        if (_isInitializing) return false;
        var layoutChanged = AppRuntime.CaptureNoteLayout(_note, Left, Top, Width, _note.IsCollapsed ? _expandedHeight : Height);
        if (!_contentPending) return layoutChanged;
        _contentPending = false;
        var previous = (_note.Content, _note.SectionSpans);
        if (_sections.Count == 0) _note.Content = ContentBox.Text;
        else _note.SetSections(_sections.Select(s => new NoteSection(s.Title, s.Body.Text)).ToArray());
        _displayed = (_note.Content, _note.SectionSpans);
        if (_note.Content == previous.Content && (_note.SectionSpans ?? []).SequenceEqual(previous.SectionSpans ?? []))
            return layoutChanged;
        _note.UpdatedAt = DateTime.Now;
        return true;
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        var changed = CapturePendingChanges();
        _runtime.StateChanged -= Runtime_StateChanged;
        if (!_closingForRuntime && !_runtime.IsExiting)
        {
            // Let this close finish; refreshing all desktop windows here would close this one recursively.
            _note.DesktopVisible = false;
            _note.UpdatedAt = DateTime.Now;
            _runtime.SaveAndRefresh();
        }
        else if (changed && !_runtime.IsExiting) _runtime.PersistState();
    }
}

