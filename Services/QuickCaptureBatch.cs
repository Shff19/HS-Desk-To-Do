using DeskTodoWidget.Models;

namespace DeskTodoWidget.Services;

internal static class QuickCaptureBatch
{
    internal const int Limit = 100;
    internal const int MaxTextLength = 64 * 1024;

    public static string[] Lines(string text)
    {
        // Stop after the overflow sentinel, even for a very large pasted list.
        using var reader = new StringReader(text);
        var lines = new List<string>();
        while (lines.Count <= Limit && reader.ReadLine() is { } line)
            if (!string.IsNullOrWhiteSpace(line)) lines.Add(line.Trim());
        return lines.ToArray();
    }

    public static QuickCaptureResult Parse(string text, DateTime? due, string project, DateTime today,
        QuickField literal, QuickPlan plan, TodoPriority? priority)
    {
        if (plan == QuickPlan.Later)
            return new(text.Trim(), null, null, "", TodoPriority.Normal, QuickField.None);
        var parsed = QuickCaptureParser.Analyze(text, due, project, today, literal);
        return priority is { } forced ? parsed with { Priority = forced, Fields = parsed.Fields | QuickField.Priority } : parsed;
    }
}
