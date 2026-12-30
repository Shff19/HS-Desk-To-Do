namespace DeskTodoWidget.Models;

public enum AlertLevel { Status, Silent, Popup, Alarm }

public sealed record FollowUp(DateTime At, string Reason, bool Notified = false);
public sealed record PendingAlert(bool Standard, bool FollowUp, bool Deferred, Guid Token);

public sealed class ReminderPreferences
{
    public bool UsePriority { get; set; }
    public AlertLevel LowAlert { get; set; } = AlertLevel.Status;
    public AlertLevel NormalAlert { get; set; } = AlertLevel.Silent;
    public AlertLevel HighAlert { get; set; } = AlertLevel.Popup;
    public AlertLevel UrgentAlert { get; set; } = AlertLevel.Alarm;
    public bool QuietDuringFocus { get; set; } = true;
    public bool UrgentBypass { get; set; } = true;
    public bool QuietOutsideWork { get; set; }
    public int WorkStart { get; set; } = 540;
    public int WorkEnd { get; set; } = 1080;
    public bool QuietDuringBreak { get; set; }
    public int BreakStart { get; set; } = 720;
    public int BreakEnd { get; set; } = 780;
    public bool MorningEnabled { get; set; }
    public int MorningMinute { get; set; } = 540;
    public bool WrapUpEnabled { get; set; }
    public int WrapUpMinute { get; set; } = 1050;

    public AlertLevel LevelFor(TodoPriority priority) => !UsePriority ? AlertLevel.Alarm : priority switch
    {
        TodoPriority.Low => LowAlert, TodoPriority.High => HighAlert,
        TodoPriority.Urgent => UrgentAlert, _ => NormalAlert
    };

    public bool IsQuiet(DateTime now, bool focusing)
    {
        var minute = now.Hour * 60 + now.Minute;
        bool Within(int start, int end) => start < end ? minute >= start && minute < end : minute >= start || minute < end;
        return QuietDuringFocus && focusing
            || QuietOutsideWork && !Within(WorkStart, WorkEnd)
            || QuietDuringBreak && Within(BreakStart, BreakEnd);
    }

    public bool Enabled { get; set; } = true;
    public bool Sound { get; set; }
    public bool Highlight { get; set; } = true;
    public bool Animation { get; set; }
    public int DueHour { get; set; } = 9;
    public int DueMinute { get; set; }
    public string SoundSource { get; set; } = "system:notification";
    public double Volume { get; set; } = 0.6;
    public int SoundSeconds { get; set; } = 20;
    public string AnimationKind { get; set; } = "panda";
    public string AnimationSource { get; set; } = "";
    public string Motion { get; set; } = "wave";
    public double AnimationScale { get; set; } = 1;
    public double AnimationSpeed { get; set; } = 1;
    public string HighlightColor { get; set; } = "#A51F3D";
    public void Normalize()
    {
        if (!Enum.IsDefined(LowAlert)) LowAlert = AlertLevel.Status;
        if (!Enum.IsDefined(NormalAlert)) NormalAlert = AlertLevel.Silent;
        if (!Enum.IsDefined(HighAlert)) HighAlert = AlertLevel.Popup;
        if (!Enum.IsDefined(UrgentAlert)) UrgentAlert = AlertLevel.Alarm;
        static int Clock(int value, int fallback) => value is >= 0 and < 1440 ? value : fallback;
        WorkStart = Clock(WorkStart, 540); WorkEnd = Clock(WorkEnd, 1080);
        BreakStart = Clock(BreakStart, 720); BreakEnd = Clock(BreakEnd, 780);
        MorningMinute = Clock(MorningMinute, 540); WrapUpMinute = Clock(WrapUpMinute, 1050);
        if (WorkStart == WorkEnd) QuietOutsideWork = false;
        if (BreakStart == BreakEnd) QuietDuringBreak = false;
        DueHour=Math.Clamp(DueHour,0,23);DueMinute=Math.Clamp(DueMinute,0,59);
        Volume=double.IsFinite(Volume)?Math.Clamp(Volume,0,1):0.6;
        SoundSeconds=Math.Clamp(SoundSeconds,3,120);
        AnimationScale=double.IsFinite(AnimationScale)?Math.Clamp(AnimationScale,0.6,1.4):1;
        AnimationSpeed=double.IsFinite(AnimationSpeed)?Math.Clamp(AnimationSpeed,0.5,2):1;
        SoundSource ??= "system:notification";AnimationKind ??= "panda";AnimationSource ??= "";Motion ??= "wave";HighlightColor ??= "#A51F3D";
    }
    public ReminderPreferences Clone() => (ReminderPreferences)MemberwiseClone();
}
