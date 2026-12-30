using System.Text.Json.Serialization;

namespace DeskTodoWidget.Models;

public sealed record NoteAppearance(string FontFamily, int FontSize, string TextColor, string BackgroundColor, int BackgroundOpacity);
public sealed record NoteSectionSpan(int TitleLength, int TextLength);
internal sealed record NoteSection(string Title, string Text);

public sealed class StickyNote : ObservableObject
{
    private string _title = "提醒";
    private string _content = string.Empty;
    private string _color = "#FFF4B8";
    private bool _desktopVisible = true;
    private bool _pinOnTop = true;
    private bool _hasSavedPosition;
    private double _desktopLeft;
    private double _desktopTop;
    private double _desktopWidth;
    private double _desktopHeight;
    private DateTime _createdAt = DateTime.Now;
    private DateTime _updatedAt = DateTime.Now;

    public Guid Id { get; set; } = Guid.NewGuid();

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsCollapsed { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NoteAppearance? Appearance { get; set; }

    // Content stays readable by older clients and by workspace search. Only the boundaries
    // are additional data: no delimiter in a pasted prompt can create a new section.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NoteSectionSpan[]? SectionSpans { get; set; }

    internal const int MaxSections = 100;
    private const string Line = "\r\n";
    private const string Gap = Line + Line;

    internal static string JoinSections(IEnumerable<NoteSection> sections) =>
        string.Join(Gap, sections.Select(s => s.Title.Length == 0 ? s.Text : s.Title + Line + s.Text));

    internal void SetSections(IReadOnlyList<NoteSection> sections)
    {
        if (sections.Count is < 1 or > MaxSections) throw new ArgumentOutOfRangeException(nameof(sections));
        SectionSpans = sections.Select(s => new NoteSectionSpan(s.Title.Length, s.Text.Length)).ToArray();
        Content = JoinSections(sections);
    }

    internal NoteSection[]? ReadSections()
    {
        if (SectionSpans is not { Length: > 0 and <= MaxSections } spans) return null;
        var remaining = Content.AsSpan();
        var result = new NoteSection[spans.Length];
        for (var i = 0; i < spans.Length; i++)
        {
            if (i > 0)
            {
                if (!remaining.StartsWith(Gap, StringComparison.Ordinal)) return null;
                remaining = remaining[Gap.Length..];
            }
            var span = spans[i];
            if (span is null || span.TitleLength < 0 || span.TitleLength > remaining.Length) return null;
            var title = remaining[..span.TitleLength].ToString();
            remaining = remaining[span.TitleLength..];
            if (title.Length > 0)
            {
                if (!remaining.StartsWith(Line, StringComparison.Ordinal) || title.AsSpan().ContainsAny('\r', '\n')) return null;
                remaining = remaining[Line.Length..];
            }
            if (span.TextLength < 0 || span.TextLength > remaining.Length) return null;
            result[i] = new(title, remaining[..span.TextLength].ToString());
            remaining = remaining[span.TextLength..];
        }
        return remaining.IsEmpty ? result : null;
    }

    public string Title
    {
        get => _title;
        set => SetField(ref _title, string.IsNullOrWhiteSpace(value) ? "提醒" : value.Trim());
    }

    public string Content
    {
        get => _content;
        set
        {
            if (SetField(ref _content, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(Preview));
            }
        }
    }

    public string Color
    {
        get => _color;
        set => SetField(ref _color, string.IsNullOrWhiteSpace(value) ? "#FFF4B8" : value.Trim());
    }

    public bool DesktopVisible
    {
        get => _desktopVisible;
        set => SetField(ref _desktopVisible, value);
    }

    public bool PinOnTop
    {
        get => _pinOnTop;
        set => SetField(ref _pinOnTop, value);
    }

    public bool HasSavedPosition
    {
        get => _hasSavedPosition;
        set => SetField(ref _hasSavedPosition, value);
    }

    public double DesktopLeft
    {
        get => _desktopLeft;
        set => SetField(ref _desktopLeft, double.IsFinite(value) ? value : 0);
    }

    public double DesktopTop
    {
        get => _desktopTop;
        set => SetField(ref _desktopTop, double.IsFinite(value) ? value : 0);
    }

    public double DesktopWidth
    {
        get => _desktopWidth;
        set => SetField(ref _desktopWidth, double.IsFinite(value) ? value : 0);
    }

    public double DesktopHeight
    {
        get => _desktopHeight;
        set => SetField(ref _desktopHeight, double.IsFinite(value) ? value : 0);
    }

    public bool HasSavedSize => DesktopWidth >= 210 && DesktopHeight >= 150;

    public DateTime CreatedAt
    {
        get => _createdAt;
        set => SetField(ref _createdAt, value);
    }

    public DateTime UpdatedAt
    {
        get => _updatedAt;
        set => SetField(ref _updatedAt, value);
    }

    public string Preview => string.IsNullOrWhiteSpace(Content)
        ? "（空白便签）"
        : Content.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Trim();

    public StickyNote Clone() => new()
    {
        Id = Id,
        Title = Title,
        Content = Content,
        SectionSpans = SectionSpans?.ToArray(),
        Appearance = Appearance,
        IsCollapsed = IsCollapsed,
        Color = Color,
        DesktopVisible = DesktopVisible,
        PinOnTop = PinOnTop,
        HasSavedPosition = HasSavedPosition,
        DesktopLeft = DesktopLeft,
        DesktopTop = DesktopTop,
        DesktopWidth = DesktopWidth,
        DesktopHeight = DesktopHeight,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt
    };

    public void CopyFrom(StickyNote other)
    {
        Title = other.Title;
        Content = other.Content;
        SectionSpans = other.SectionSpans?.ToArray();
        Appearance = other.Appearance;
        IsCollapsed = other.IsCollapsed;
        Color = other.Color;
        DesktopVisible = other.DesktopVisible;
        PinOnTop = other.PinOnTop;
        HasSavedPosition = other.HasSavedPosition;
        DesktopLeft = other.DesktopLeft;
        DesktopTop = other.DesktopTop;
        DesktopWidth = other.DesktopWidth;
        DesktopHeight = other.DesktopHeight;
        UpdatedAt = DateTime.Now;
        OnPropertyChanged(nameof(Preview));
    }
}
