using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskTodoWidget.Models;
using DeskTodoWidget.Services;

namespace DeskTodoWidget.Views;

public partial class StickyNoteEditorWindow : Window
{
    private readonly StickyNote _workingCopy;
    private readonly List<(TextBox Title, TextBox Body)> _rows = [];

    public StickyNoteEditorWindow(StickyNote? note, bool appendSection = false)
    {
        _workingCopy = note?.Clone() ?? new StickyNote();
        InitializeComponent();
        ThemedWindows.Prepare(this);
        Title = note is null ? "新建便签" : "编辑便签";
        TitleBox.Text = _workingCopy.Title;
        ContentBox.Text = _workingCopy.Content;
        DesktopVisibleCheckBox.IsChecked = _workingCopy.DesktopVisible;
        PinOnTopCheckBox.IsChecked = _workingCopy.PinOnTop;
        SelectColor(_workingCopy.Color);
        if (_workingCopy.ReadSections() is { } sections)
        {
            foreach (var section in sections) InsertSection(_rows.Count, section);
            SectionsCheck.IsChecked = true;
        }
        CustomCheck.IsChecked = _workingCopy.Appearance is not null;
        Loaded += (_, _) =>
        {
            DesktopLayout.FitDialog(this);
            if (appendSection && _rows.Count is > 0 and < StickyNote.MaxSections) AddSection(_rows.Count, "");
            else if (note is null) ContentBox.Focus();
            else TitleBox.Focus();
        };
    }

    public StickyNote? Result { get; private set; }

    private NoteSection[] CurrentSections() =>
        _rows.Select(row => new NoteSection(row.Title.Text.ReplaceLineEndings(" "), row.Body.Text)).ToArray();

    private void Mode_Changed(object sender, RoutedEventArgs e)
    {
        var segmented = SectionsCheck.IsChecked == true;
        if (!segmented)
        {
            ContentBox.Text = StickyNote.JoinSections(CurrentSections());
            ContentLabel.Text = "正文 · 保存后合为普通文本";
        }
        else
        {
            // Toggling back without editing the flattened text restores the exact boundaries.
            if (_rows.Count == 0 || ContentBox.Text != StickyNote.JoinSections(CurrentSections()))
            {
                _rows.Clear();
                SectionRows.Children.Clear();
                InsertSection(0, new("", ContentBox.Text));
            }
            ContentLabel.Text = "每段单独复制 · 小标题可留空，复制时只取正文";
        }
        ContentBox.Visibility = segmented ? Visibility.Collapsed : Visibility.Visible;
        SectionsEditor.Visibility = segmented ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddSection_Click(object sender, RoutedEventArgs e) => AddSection(_rows.Count, "");

    private void AddSection(int index, string text)
    {
        InsertSection(index, new("", text));
        var body = _rows[index].Body;
        body.Focus();
        body.BringIntoView();
    }

    private void InsertSection(int index, NoteSection section)
    {
        var title = new TextBox { Text = section.Title, MinHeight = 32, ToolTip = "小标题（可选）" };
        var body = new TextBox { Text = section.Text, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MinHeight = 76, MaxHeight = 184, Margin = new(0, 5, 0, 0) };
        AutomationProperties.SetName(title, "小标题");
        AutomationProperties.SetName(body, "分段正文");
        var row = new StackPanel { Margin = new(0, 4, 0, 12) };
        var header = new DockPanel();
        row.Children.Add(header);
        row.Children.Add(body);
        void ActionButton(string label, Action action)
        {
            var button = new Button { Content = label, Style = (Style)FindResource("GhostButton"),
                Padding = new(6, 3, 6, 3), Margin = new(6, 0, 0, 0) };
            button.Click += (_, _) => action();
            DockPanel.SetDock(button, Dock.Right);
            header.Children.Add(button);
        }
        ActionButton("删除", () =>
        {
            if ((body.Text.Length > 0 || title.Text.Length > 0) &&
                ThemedMessageBox.Show(this, "确定移除这一段？保存便签后生效。", "删除段落", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            if (_rows.Count == 1) { title.Clear(); body.Clear(); return; }
            _rows.Remove((title, body));
            SectionRows.Children.Remove(row);
            AddSectionButton.IsEnabled = true;
        });
        ActionButton("从光标拆分", () =>
        {
            var at = body.CaretIndex;
            if (at <= 0 || at >= body.Text.Length || _rows.Count >= StickyNote.MaxSections)
            {
                ThemedMessageBox.Show(this, $"请先在正文中间点选拆分位置。每张便签最多 {StickyNote.MaxSections} 段。", "拆分段落");
                return;
            }
            var tail = body.Text[at..];
            body.Text = body.Text[..at];
            AddSection(_rows.IndexOf((title, body)) + 1, tail);
        });
        header.Children.Add(new TextBlock { Text = "小标题", Margin = new(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        header.Children.Add(title);
        _rows.Insert(index, (title, body));
        SectionRows.Children.Insert(index, row);
        AddSectionButton.IsEnabled = _rows.Count < StickyNote.MaxSections;
    }

    private void Custom_Changed(object sender, RoutedEventArgs e)
    {
        AppearancePanel.Visibility = CustomCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (CustomCheck.IsChecked != true) return;
        if (FontBox.ItemsSource is null)
        {
            var style = _workingCopy.Appearance;
            FontBox.ItemsSource = TypographySettings.FontNames;
            FontBox.SelectedItem = style?.FontFamily;
            if (FontBox.SelectedIndex < 0) FontBox.SelectedIndex = 0;
            SizeBox.ItemsSource = Enumerable.Range(10, 15);
            SizeBox.SelectedItem = Math.Clamp(style?.FontSize ?? 12, 10, 24);
            TextColorBox.Text = style?.TextColor ?? "#24344B";
            BackgroundBox.Text = style?.BackgroundColor ?? (ColorBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "#FFF4B8";
            OpacitySlider.Value = style?.BackgroundOpacity ?? ThemedWindows.Settings().BackgroundOpacityPercent;
            FontBox.SelectionChanged += (_, _) => UpdatePreview();
            SizeBox.SelectionChanged += (_, _) => UpdatePreview();
            TextColorBox.TextChanged += (_, _) => UpdatePreview();
            BackgroundBox.TextChanged += (_, _) => UpdatePreview();
            OpacitySlider.ValueChanged += (_, _) => UpdatePreview();
            UpdatePreview();
        }
        if (IsLoaded) Dispatcher.InvokeAsync(() => AppearancePanel.BringIntoView());
    }

    private void PickText_Click(object sender, RoutedEventArgs e) => TextColorBox.Text = TypographySettings.ChooseColor(TextColorBox.Text);
    private void PickBackground_Click(object sender, RoutedEventArgs e) => BackgroundBox.Text = TypographySettings.ChooseColor(BackgroundBox.Text);

    private NoteAppearance? UpdatePreview()
    {
        if (!WidgetThemeCatalog.TryNormalizeTextColor(TextColorBox.Text, out var ink, out var text) ||
            !WidgetThemeCatalog.TryNormalizeTextColor(BackgroundBox.Text, out var paper, out var background))
        {
            ContrastHint.Text = "请输入完整的 #RRGGBB 色值，例如 #24344B。";
            return null;
        }
        var font = FontBox.SelectedItem as string ?? "Microsoft YaHei UI";
        var size = SizeBox.SelectedItem is int selectedSize ? selectedSize : 12;
        PreviewText.FontFamily = TypographySettings.Family(font);
        PreviewText.FontSize = size;
        PreviewText.Foreground = new SolidColorBrush(text);
        PreviewPaper.Background = new SolidColorBrush(background) { Opacity = OpacitySlider.Value / 100 };
        ContrastHint.Text = TypographySettings.Contrast(text, background) < 4.5 ? "文字与背景的对比度较低，建议换色。"
            : OpacitySlider.Value < 60 ? "背景较透明，文字可读性会受桌面壁纸影响。" : "";
        return new(font, size, ink, paper, (int)OpacitySlider.Value);
    }

    private void Editor_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control) return;
        e.Handled = true;
        Save_Click(sender, e);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _workingCopy.Appearance = CustomCheck.IsChecked == true ? UpdatePreview() : null;
        if (CustomCheck.IsChecked == true && _workingCopy.Appearance is null)
        {
            ContrastHint.BringIntoView();
            return;
        }
        _workingCopy.Title = TitleBox.Text;
        if (SectionsCheck.IsChecked == true) _workingCopy.SetSections(CurrentSections());
        else
        {
            _workingCopy.SectionSpans = null;
            _workingCopy.Content = ContentBox.Text;
        }
        _workingCopy.Color = (ColorBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "#FFF4B8";
        _workingCopy.DesktopVisible = DesktopVisibleCheckBox.IsChecked == true;
        _workingCopy.PinOnTop = PinOnTopCheckBox.IsChecked == true;
        _workingCopy.UpdatedAt = DateTime.Now;
        Result = _workingCopy;
        DialogResult = true;
    }

    private void SelectColor(string color)
    {
        foreach (var item in ColorBox.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag?.ToString(), color, StringComparison.OrdinalIgnoreCase))
            {
                ColorBox.SelectedItem = item;
                return;
            }
        }

        if (WidgetThemeCatalog.TryNormalizeTextColor(color, out var normalized, out _))
            ColorBox.SelectedIndex = ColorBox.Items.Add(new ComboBoxItem { Content = $"自定义 · {normalized}", Tag = normalized });
        else ColorBox.SelectedIndex = 0;
    }
}
