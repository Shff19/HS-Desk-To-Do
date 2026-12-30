using System.Runtime.InteropServices;
using Microsoft.Toolkit.Uwp.Notifications;

namespace DeskTodoWidget.Services;

/// <summary>
/// Shows reminder toasts in Windows Notification Center for this unpackaged app.
/// A failed toast falls back to the tray balloon; task data never leaves the machine.
/// </summary>
internal static class DesktopNotifications
{
    private static bool _listening;
    private static Action<string>? _handler;
    private static string? _pending;

    public static void Listen(Action<string> handler)
    {
        _handler = handler;
        if (!_listening)
        {
            _listening = true;
            ToastNotificationManagerCompat.OnActivated += activated => Deliver(activated.Argument);
        }

        if (_pending is null)
        {
            return;
        }

        var pending = _pending;
        _pending = null;
        handler(pending);
    }

    internal static ToastContentBuilder BuildToast(string title, Guid id, Guid token, bool silent)
    {
        var toast = new ToastContentBuilder();
        if (silent) toast.AddAudio(new ToastAudio { Silent = true });
        toast.AddArgument("event", token.ToString("D"))
            .AddArgument("id", id.ToString("D"))
            .AddText("待办提醒")
            .AddText(title.Length > 120 ? title[..120] : title);
        foreach (var (label, action) in new[] { ("完成", "complete"), ("1 小时后", "hour"), ("明天早上", "morning") })
            toast.AddButton(new ToastButton().SetContent(label).AddArgument("action", action));
        return toast;
    }

    public static bool TryShow(IReadOnlyList<(string Title, Guid Id, Guid Token)> tasks, bool silent)
    {
        if (tasks.Count == 0)
        {
            return false;
        }

        try
        {
            foreach (var task in tasks.Take(3))
            {
                BuildToast(task.Title, task.Id, task.Token, silent).Show();
            }
            return true;
        }
        catch (Exception exception) when (exception is InvalidOperationException or COMException or EntryPointNotFoundException or FileNotFoundException or TypeLoadException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    private static void Deliver(string argument)
    {
        if (_handler is null)
        {
            _pending = argument;
            return;
        }

        _handler(argument);
    }
}
