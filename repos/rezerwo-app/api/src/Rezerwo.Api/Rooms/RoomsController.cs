using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rezerwo.Api.Infrastructure;
using Rezerwo.Finance.Weeks;

namespace Rezerwo.Api.Rooms;

[ApiController, Route("rooms")]
public class RoomsController(Db db, TimeProvider time, ILogger<RoomsController> logger)
    : ControllerBase
{
    [HttpGet]
    public async Task<IEnumerable<Room>> List(
        [FromQuery] int? officeId,
        [FromQuery] string? equipment
    )
    {
        await using var c = db.Open();
        var rows = (
            await c.QueryAsync<RoomRow>(
                "SELECT r.id,r.office_id,r.name,r.capacity,r.hourly_rate_minor,r.equipment,"
                    + "r.is_active,o.time_zone FROM rooms r JOIN offices o ON o.id=r.office_id "
                    + "WHERE (@officeId IS NULL OR r.office_id=@officeId) AND r.is_active=1",
                new { officeId }
            )
        ).ToList();
        var counts = await WeeklyBookingCounts(c, rows.Select(r => (r.office_id, r.time_zone)).Distinct());
        return rows.Select(r => new
            {
                r,
                Equipment = JsonSerializer.Deserialize<string[]>(r.equipment ?? "[]")
                    ?? Array.Empty<string>(),
            })
            .Where(r =>
                equipment is null
                || r.Equipment.Contains(equipment, StringComparer.OrdinalIgnoreCase)
            )
            .Select(r => new Room(
                r.r.id,
                r.r.office_id,
                r.r.name,
                r.r.capacity,
                r.r.hourly_rate_minor,
                r.Equipment.Length > 0 ? r.Equipment : null,
                r.r.is_active != 0,
                counts.GetValueOrDefault(r.r.id)
            ));
    }

    // Confirmed bookings per room whose start falls in the office's current finance week.
    private async Task<Dictionary<int, int>> WeeklyBookingCounts(
        System.Data.Common.DbConnection c,
        IEnumerable<(int OfficeId, string TimeZone)> offices
    )
    {
        var now = time.GetUtcNow();
        var counts = new Dictionary<int, int>();
        foreach (var office in offices)
        {
            var (start, end) = FinanceWeekWindow.ForOffice(now, OfficeZone(office.OfficeId, office.TimeZone));
            var officeCounts = await c.QueryAsync<(int room_id, int n)>(
                "SELECT b.room_id,COUNT(*) FROM bookings b JOIN rooms r ON r.id=b.room_id "
                    + "WHERE r.office_id=@office AND b.status='confirmed' "
                    + "AND b.starts_at_utc >= @start AND b.starts_at_utc < @end GROUP BY b.room_id",
                new
                {
                    office = office.OfficeId,
                    start = start.UtcDateTime,
                    end = end.UtcDateTime,
                }
            );
            foreach (var (roomId, n) in officeCounts)
                counts[roomId] = n;
        }
        return counts;
    }

    // An unresolvable office zone must not fail the room list: fall back to a UTC week.
    // TryFindSystemTimeZoneById covers unknown ids and, on Linux, ids naming a tzdata
    // directory (e.g. "Europe"), where FindSystemTimeZoneById throws SecurityException.
    private TimeZoneInfo OfficeZone(int officeId, string zoneId)
    {
        if (TimeZoneInfo.TryFindSystemTimeZoneById(zoneId, out var zone))
            return zone;
        logger.LogWarning(
            "Office {OfficeId} has invalid time zone {TimeZone}; weekly booking count uses a UTC week",
            officeId,
            zoneId
        );
        return TimeZoneInfo.Utc;
    }

    [HttpGet("{id:int}/availability")]
    public async Task<IActionResult> Availability(int id, [FromQuery] DateOnly date)
    {
        await using var c = db.Open();
        var zoneId = await c.ExecuteScalarAsync<string>(
            "SELECT o.time_zone FROM rooms r JOIN offices o ON o.id=r.office_id WHERE r.id=@id",
            new { id }
        );
        if (zoneId is null)
            return new NotFoundResult();
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        var localStart = new DateTimeOffset(
            date.ToDateTime(TimeOnly.MinValue),
            zone.GetUtcOffset(date.ToDateTime(TimeOnly.MinValue))
        ).ToUniversalTime();
        var day = FinanceWeek.LocalDay(localStart, zone);
        var localEnd = FinanceWeek.FollowingMidnightUtc(day, zone);
        var rows = await c.QueryAsync<object>(
            "SELECT starts_at_utc startsAtUtc,ends_at_utc endsAtUtc FROM bookings "
                + "WHERE room_id=@id AND status='confirmed' AND starts_at_utc < @end "
                + "AND ends_at_utc > @start ORDER BY starts_at_utc",
            new
            {
                id,
                start = localStart.UtcDateTime,
                end = localEnd.UtcDateTime,
            }
        );
        return Ok(rows);
    }
}

file sealed record RoomRow(
    int id,
    int office_id,
    string name,
    int capacity,
    int hourly_rate_minor,
    string? equipment,
    int is_active,
    string time_zone
);
