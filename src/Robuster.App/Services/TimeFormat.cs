namespace Robuster.App.Services;

public static class TimeFormat
{
    public static string TimeAgo(DateTimeOffset utc)
    {
        var delta = DateTimeOffset.UtcNow - utc;
        if (delta.TotalMinutes < 1) return Loc.Current == Loc.English ? "just now" : "только что";
        if (delta.TotalMinutes < 60) return Unit((int)delta.TotalMinutes, "мин", "min");
        if (delta.TotalHours < 24) return Unit((int)delta.TotalHours, "ч", "h");
        if (delta.TotalDays < 30) return Unit((int)delta.TotalDays, "дн", "d");
        return utc.ToLocalTime().ToString("dd.MM.yyyy");
    }

    public static string SizeLabel(long bytes) => bytes >= 1024 * 1024
        ? $"{bytes / (1024.0 * 1024.0):F1} MB"
        : $"{Math.Max(1, bytes / 1024)} KB";

    private static string Unit(int value, string ru, string en)
    {
        var suffix = Loc.Current == Loc.English ? en : ru;
        return Loc.Current == Loc.English ? $"{value} {suffix} ago" : $"{value} {suffix} назад";
    }
}
