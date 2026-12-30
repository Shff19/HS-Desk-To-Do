using DeskTodoWidget.Models;

namespace DeskTodoWidget.Services;

internal static class ShortcutLayout
{
    public static readonly (string Key, string Label)[] Groups =
        [("apps", "软件"), ("folders", "文件夹"), ("web", "网页"), ("files", "其他文件")];

    public static string GroupOf(QuickShortcut item)
    {
        if (item.Group is "apps" or "folders" or "web" or "files") return item.Group;
        // Never resolve a shortcut or probe a network path while drawing the launcher.
        var target = item.Target.Trim().Trim('"');
        if (Uri.TryCreate(target, UriKind.Absolute, out var uri) && !uri.IsFile)
            return uri.Scheme is "http" or "https" ? "web" : "apps";
        if (!Path.IsPathRooted(target) && target.Contains('.') && !target.Contains('\\')) return "web";
        return Path.GetExtension(target).ToLowerInvariant() switch
        {
            ".url" or ".website" => "web",
            ".exe" or ".lnk" or ".cmd" or ".bat" or ".com" or ".msc" or ".appref-ms" => "apps",
            "" => "folders",
            _ => "files"
        };
    }

    public static IEnumerable<QuickShortcut> Ordered(IEnumerable<QuickShortcut> items)
        => items.OrderBy(item => item.GroupOrder ?? int.MaxValue)
            .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase);
}

public sealed partial class AppRuntime
{
    // A favorite has a toolbar position independent of its position in the grouped panel.
    internal void MoveShortcut(QuickShortcut item, string destination, QuickShortcut? anchor, bool after)
    {
        if (!State.Shortcuts.Contains(item) || item == anchor) return;
        if (destination == "favorites")
        {
            EnsureFavoritesInitialized();
            var ids = State.Settings.FavoriteShortcutIds;
            if (anchor is not null && !ids.Contains(anchor.Id)) return;
            ids.Remove(item.Id);
            ids.Insert(anchor is null ? ids.Count : ids.IndexOf(anchor.Id) + (after ? 1 : 0), item.Id);
        }
        else
        {
            if (!ShortcutLayout.Groups.Any(g => g.Key == destination)) return;
            var group = ShortcutLayout.Ordered(State.Shortcuts.Where(s => s != item && ShortcutLayout.GroupOf(s) == destination)).ToList();
            if (anchor is not null && !group.Contains(anchor)) return;
            group.Insert(anchor is null ? group.Count : group.IndexOf(anchor) + (after ? 1 : 0), item);
            if (ShortcutLayout.GroupOf(item) != destination) item.Group = destination;
            for (var i = 0; i < group.Count; i++) group[i].GroupOrder = i;
        }
        SaveAndRefresh();
    }
}
