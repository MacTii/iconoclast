namespace Iconoclast.App.ViewModels;

public static class TimeAgo
{
    public static string Format(TimeSpan ago) => ago switch
    {
        { TotalMinutes: < 1 } => "just now",
        { TotalHours: < 1 } => $"{(int)ago.TotalMinutes} min ago",
        { TotalDays: < 1 } => $"{(int)ago.TotalHours} h ago",
        { TotalDays: < 60 } => $"{(int)ago.TotalDays} d ago",
        { TotalDays: < 365 } => $"{(int)(ago.TotalDays / 30)} months ago",
        _ => "over a year ago"
    };
}
