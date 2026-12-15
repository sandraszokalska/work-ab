namespace Rezerwo.Api.Rooms;

/// <summary>
/// Finance week of an office: from local Monday 06:00 (inclusive) to the next local
/// Monday 06:00 (exclusive), in the office's own time zone, returned as UTC instants.
/// </summary>
/// <remarks>
/// <c>Rezerwo.Finance.Weeks.FinanceWeek</c> is not used here: <c>LocalDay</c> returns a local
/// <see cref="DateOnly"/> (not a UTC instant) and <c>Bounds</c> takes only a date, so it
/// cannot tell Monday 05:59 local (previous week) from Monday 06:00 local (current week),
/// and it returns local times with <see cref="DateTimeKind.Unspecified"/>.
/// </remarks>
public static class FinanceWeekWindow
{
    private static readonly TimeSpan WeekStartTime = TimeSpan.FromHours(6);

    public static (DateTimeOffset Start, DateTimeOffset End) ForOffice(
        DateTimeOffset now,
        TimeZoneInfo zone
    )
    {
        var local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        var day = (local - WeekStartTime).Date;
        var offset = (7 + (int)day.DayOfWeek - (int)DayOfWeek.Monday) % 7;
        var start = DateTime.SpecifyKind(day.AddDays(-offset) + WeekStartTime, DateTimeKind.Unspecified);
        var end = start.AddDays(7);
        return (ToUtc(start, zone), ToUtc(end, zone));
    }

    private static DateTimeOffset ToUtc(DateTime local, TimeZoneInfo zone) =>
        new(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero);
}
