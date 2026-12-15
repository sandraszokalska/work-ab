using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Rezerwo.Api.Infrastructure;

namespace Rezerwo.Api.Tests;

// Finance week: local Monday 06:00 (inclusive) to the next local Monday 06:00 (exclusive),
// per office time zone. For a clock on Wednesday 2026-11-25:
//   Warsaw (CET, UTC+1):  2026-11-23T05:00Z .. 2026-11-30T05:00Z
//   Lisbon (WET, UTC+0):  2026-11-23T06:00Z .. 2026-11-30T06:00Z
[TestFixture]
public sealed class WeeklyRoomCountTests
{
    private static readonly DateTimeOffset Wednesday = DateTimeOffset.Parse("2026-11-25T12:00:00Z");

    private const int Wisla = 1, Odra = 2, Warta = 3, Narew = 4, Pilica = 5, Bzura = 6;
    private const int Tejo = 7, Douro = 8, Sado = 9;

    [Test]
    public async Task Rooms_list_counts_confirmed_bookings_in_each_office_finance_week()
    {
        using var app = await StartAsync(Wednesday);
        using var client = Client(app);

        var counts = await Counts(client, "/rooms");

        Assert.That(
            counts,
            Is.EquivalentTo(
                new Dictionary<int, int>
                {
                    [Wisla] = 2,
                    [Odra] = 0,
                    [Warta] = 1,
                    [Narew] = 0,
                    [Pilica] = 0,
                    [Tejo] = 1,
                    [Douro] = 1,
                    [Sado] = 0,
                }
            )
        );
    }

    [Test]
    public async Task Office_filter_still_applies_and_keeps_zero_count_rooms()
    {
        using var app = await StartAsync(Wednesday);
        using var client = Client(app);

        var counts = await Counts(client, "/rooms?officeId=2");

        Assert.That(
            counts,
            Is.EquivalentTo(new Dictionary<int, int> { [Tejo] = 1, [Douro] = 1, [Sado] = 0 })
        );
    }

    [Test]
    public async Task Equipment_filter_is_case_insensitive_and_carries_counts()
    {
        using var app = await StartAsync(Wednesday);
        using var client = Client(app);

        var counts = await Counts(client, "/rooms?equipment=TABLICA");

        Assert.That(
            counts,
            Is.EquivalentTo(
                new Dictionary<int, int>
                {
                    [Wisla] = 2,
                    [Odra] = 0,
                    [Warta] = 1,
                    [Douro] = 1,
                }
            )
        );
    }

    [Test]
    public async Task Monday_before_06_local_still_belongs_to_the_previous_week_per_office()
    {
        // 2026-11-30T04:59:59Z = Monday 05:59:59 in Warsaw and 04:59:59 in Lisbon.
        using var app = await StartAsync(DateTimeOffset.Parse("2026-11-30T04:59:59Z"));
        using var client = Client(app);

        var before = await Counts(client, "/rooms");
        Assert.That(before[Wisla], Is.EqualTo(2));
        Assert.That(before[Warta], Is.EqualTo(1));
        Assert.That(before[Tejo], Is.EqualTo(1));
        Assert.That(before[Douro], Is.EqualTo(1));

        // Warsaw reaches Monday 06:00 local at 05:00Z; Lisbon is still at 05:00 local.
        app.Clock.AdjustTime(DateTimeOffset.Parse("2026-11-30T05:00:00Z"));
        var warsawRolled = await Counts(client, "/rooms");
        Assert.That(warsawRolled[Wisla], Is.EqualTo(1), "booking at Warsaw's new week start");
        Assert.That(warsawRolled[Warta], Is.EqualTo(0));
        Assert.That(warsawRolled[Tejo], Is.EqualTo(1));
        Assert.That(warsawRolled[Douro], Is.EqualTo(1));

        // Lisbon reaches Monday 06:00 local at 06:00Z.
        app.Clock.AdjustTime(DateTimeOffset.Parse("2026-11-30T06:00:00Z"));
        var lisbonRolled = await Counts(client, "/rooms");
        Assert.That(lisbonRolled[Wisla], Is.EqualTo(1));
        Assert.That(lisbonRolled[Tejo], Is.EqualTo(1), "booking at Lisbon's new week start");
        Assert.That(lisbonRolled[Douro], Is.EqualTo(0));
    }

    [TestCase("Not/AZone")]
    [TestCase("Europe")] // tzdata directory on Linux: SecurityException, not TimeZoneNotFound
    [TestCase("Etc")]
    [TestCase("")]
    public async Task Office_with_invalid_time_zone_falls_back_to_utc_week_without_failing_the_list(
        string zone
    )
    {
        const int Broken = 10;
        using var app = await StartAsync(Wednesday);
        await using (var c = app.Services.GetRequiredService<Db>().Open())
        {
            await c.ExecuteAsync(
                "INSERT INTO offices(id,code,name,time_zone,opens_at,closes_at) "
                    + "VALUES(3,'BAD','Broken',@zone,'08:00','20:00');"
                    + "INSERT INTO rooms(id,office_id,name,capacity,hourly_rate_minor,equipment,is_active) "
                    + "VALUES(10,3,'Nowhere',4,4000,'[]',1)",
                new { zone }
            );
            // UTC week: 2026-11-23T06:00Z .. 2026-11-30T06:00Z (Warsaw would be 05:00Z .. 05:00Z).
            await Insert(c, Broken, "2026-11-23T05:00:00Z", "confirmed"); // Warsaw yes, UTC no
            await Insert(c, Broken, "2026-11-26T10:00:00Z", "confirmed"); // both
            await Insert(c, Broken, "2026-11-30T05:30:00Z", "confirmed"); // Warsaw no, UTC yes
            await Insert(c, Broken, "2026-11-30T05:45:00Z", "confirmed"); // Warsaw no, UTC yes
            await Insert(c, Broken, "2026-11-30T06:00:00Z", "confirmed"); // UTC end boundary, no
            await Insert(c, Broken, "2026-11-27T10:00:00Z", "cancelled");
        }
        using var client = Client(app);

        using var response = await client.GetAsync("/rooms");
        Assert.That((int)response.StatusCode, Is.EqualTo(200));
        var counts = await Counts(client, "/rooms");

        Assert.That(
            counts,
            Is.EquivalentTo(
                new Dictionary<int, int>
                {
                    [Wisla] = 2,
                    [Odra] = 0,
                    [Warta] = 1,
                    [Narew] = 0,
                    [Pilica] = 0,
                    [Tejo] = 1,
                    [Douro] = 1,
                    [Sado] = 0,
                    [Broken] = 3,
                }
            )
        );
    }

    [Test]
    public async Task Only_rooms_list_exposes_weekly_booking_count()
    {
        using var app = await StartAsync(Wednesday);
        using var client = Client(app);

        foreach (
            var path in new[]
            {
                "/offices",
                $"/rooms/{Wisla}/availability?date=2026-11-25",
                "/bookings?mine=true",
            }
        )
        {
            using var response = await client.GetAsync(path);
            Assert.That((int)response.StatusCode, Is.EqualTo(200), path);
            Assert.That(
                await response.Content.ReadAsStringAsync(),
                Does.Not.Contain("weekly_booking_count"),
                path
            );
        }

        var rooms = await client.GetStringAsync("/rooms");
        using var json = JsonDocument.Parse(rooms);
        foreach (var room in json.RootElement.EnumerateArray())
            Assert.That(
                room.GetProperty("weekly_booking_count").ValueKind,
                Is.EqualTo(JsonValueKind.Number)
            );
    }

    private static async Task<ApiFactory> StartAsync(DateTimeOffset now)
    {
        var app = new ApiFactory();
        app.Clock.AdjustTime(now);
        using (app.CreateClient()) { } // runs migrations and seed
        await using var c = app.Services.GetRequiredService<Db>().Open();
        await c.ExecuteAsync("DELETE FROM bookings");

        // Warsaw: week 2026-11-23T05:00Z .. 2026-11-30T05:00Z
        await Insert(c, Wisla, "2026-11-23T05:00:00Z", "confirmed"); // start boundary, counted
        await Insert(c, Wisla, "2026-11-25T09:00:00Z", "confirmed"); // inside, counted
        await Insert(c, Wisla, "2026-11-30T05:00:00Z", "confirmed"); // end boundary, not counted
        await Insert(c, Odra, "2026-11-23T04:30:00Z", "confirmed", hours: 2); // overlaps from before
        await Insert(c, Odra, "2026-11-24T09:00:00Z", "cancelled");
        await Insert(c, Warta, "2026-11-26T10:00:00Z", "confirmed");
        await Insert(c, Bzura, "2026-11-25T09:00:00Z", "confirmed"); // inactive room, not listed

        // Lisbon: week 2026-11-23T06:00Z .. 2026-11-30T06:00Z
        await Insert(c, Tejo, "2026-11-23T05:00:00Z", "confirmed"); // Warsaw start, before Lisbon week
        await Insert(c, Tejo, "2026-11-23T06:00:00Z", "confirmed"); // start boundary, counted
        await Insert(c, Tejo, "2026-11-30T06:00:00Z", "confirmed"); // end boundary, not counted
        await Insert(c, Douro, "2026-11-30T05:30:00Z", "confirmed"); // after Warsaw end, in Lisbon week
        await Insert(c, Sado, "2026-11-24T10:00:00Z", "cancelled");
        return app;
    }

    private static Task Insert(
        System.Data.Common.DbConnection c,
        int room,
        string startUtc,
        string status,
        int hours = 1
    )
    {
        var start = DateTimeOffset.Parse(startUtc).UtcDateTime;
        return c.ExecuteAsync(
            "INSERT INTO bookings(room_id,organizer_id,cost_center_id,title,attendees_count,"
                + "starts_at_utc,ends_at_utc,status,cost_minor,created_at_utc,cancelled_at_utc) "
                + "VALUES(@room,1,1,'Week count',1,@start,@end,@status,1000,@created,@cancelled)",
            new
            {
                room,
                start,
                end = start.AddHours(hours),
                status,
                created = start.AddDays(-2),
                cancelled = status == "cancelled" ? start.AddHours(-3) : (DateTime?)null,
            }
        );
    }

    private static HttpClient Client(ApiFactory app)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "1");
        return client;
    }

    private static async Task<Dictionary<int, int>> Counts(HttpClient client, string path)
    {
        using var json = JsonDocument.Parse(await client.GetStringAsync(path));
        return json.RootElement.EnumerateArray()
            .ToDictionary(
                room => room.GetProperty("id").GetInt32(),
                room => room.GetProperty("weekly_booking_count").GetInt32()
            );
    }
}
