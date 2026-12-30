namespace DeskTodoWidget.Models;

public sealed class QuickShortcut : ObservableObject
{
    private string _name = string.Empty;
    private string _target = string.Empty;
    private string _icon = "↗";
    private DateTime _createdAt = DateTime.Now;

    public Guid Id { get; set; } = Guid.NewGuid();
    public string? Group { get; set; }
    public int? GroupOrder { get; set; }

    public string Name
    {
        get => _name;
        set => SetField(ref _name, value ?? string.Empty);
    }

    public string Target
    {
        get => _target;
        set => SetField(ref _target, value ?? string.Empty);
    }

    public string Icon
    {
        get => _icon;
        set => SetField(ref _icon, string.IsNullOrWhiteSpace(value) ? "↗" : value.Trim());
    }

    public DateTime CreatedAt
    {
        get => _createdAt;
        set => SetField(ref _createdAt, value);
    }

    public QuickShortcut Clone() => new()
    {
        Id = Id,
        Group = Group,
        GroupOrder = GroupOrder,
        Name = Name,
        Target = Target,
        Icon = Icon,
        CreatedAt = CreatedAt
    };

    public void CopyFrom(QuickShortcut other)
    {
        Group = other.Group;
        GroupOrder = other.GroupOrder;
        Name = other.Name;
        Target = other.Target;
        Icon = other.Icon;
    }
}
