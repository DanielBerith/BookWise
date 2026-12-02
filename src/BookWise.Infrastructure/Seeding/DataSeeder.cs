using BookWise.Application.Abstractions;
using BookWise.Application.Bookings;
using BookWise.Application.Common;
using BookWise.Application.Resources;
using BookWise.Application.ResourceTypes;
using BookWise.Application.Series;
using BookWise.Domain.Scheduling;
using BookWise.Domain.Series;
using BookWise.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BookWise.Infrastructure.Seeding;

/// <summary>
/// Loads sample data into an empty database. The bookings are made as of <see cref="HistoryDays"/> days ago at
/// 07:00, so that every case is present today: a past booking, back-to-back bookings separated by the buffer,
/// requests turned down for an overlap and for the buffer alone, a booking cancelled before its cut-off, a moved
/// booking, a booking whose cut-off has passed, a weekly series with a clash, a daily series that skips
/// weekends and has a clash, a series with occurrences outside the opening hours, a cancelled series, an
/// all-or-nothing series that was turned down, a free resource and an inactive one.
/// </summary>
public sealed class DataSeeder(AppDbContext db, TimeProvider timeProvider)
{
    public const int HistoryDays = 14;

    private static readonly TimeOnly SeedTime = new(7, 0);

    private readonly Dictionary<string, int> _types = [];
    private readonly Dictionary<string, int> _resources = [];
    private TimeProvider _past = TimeProvider.System;

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        if (await db.ResourceTypes.AnyAsync(cancellationToken))
        {
            return;
        }

        var today = timeProvider.Today();
        _past = new FixedTimeProvider(new DateTimeOffset(today.AddDays(-HistoryDays).ToDateTime(SeedTime), TimeSpan.Zero));
        await SeedResourcesAsync(cancellationToken);

        var nextWorkday = Workday(today.AddDays(1));
        var dayAfter = Workday(nextWorkday.AddDays(1));
        var nextMonday = Weekday(today.AddDays(1), DayOfWeek.Monday);

        // History, and two bookings back to back with the 15-minute buffer of ROOM-A between them.
        await BookAsync("user1", "ROOM-A", Workday(today.AddDays(-10)), "10:00", "11:00", "Project kick-off", 6, cancellationToken);
        await BookAsync("user1", "ROOM-A", nextWorkday, "09:00", "10:00", "Weekly planning", 5, cancellationToken);
        await BookAsync("user2", "ROOM-A", nextWorkday, "10:15", "11:00", "Supplier call", 2, cancellationToken);

        // Turned down: one overlaps, the other only touches the buffer.
        await TryBookAsync("user3", "ROOM-A", nextWorkday, "09:30", "10:30", "Budget review", cancellationToken);
        await TryBookAsync("user3", "ROOM-A", nextWorkday, "11:00", "12:00", "Budget review", cancellationToken);

        var interview = await BookAsync("user2", "ROOM-A", dayAfter, "14:00", "15:00", "Interview", 3, cancellationToken);
        await Bookings("user2").CancelAsync(interview, new CancelBookingRequest("Candidate withdrew"), cancellationToken);

        var oneToOne = await BookAsync("user4", "ROOM-B", nextWorkday, "14:00", "15:00", "One-to-one", 2, cancellationToken);
        await Bookings("user4").ChangeAsync(oneToOne, new ChangeBookingRequest(nextWorkday, Time("15:00"), Time("16:00"), "One-to-one", 2), cancellationToken);

        // Its 48-hour cut-off has passed, so it can no longer be cancelled or changed.
        await BookAsync("user5", "VAN-1", today.AddDays(1), "06:00", "09:00", "Delivery run", 2, cancellationToken);

        // Bookings the series below clash with.
        await BookAsync("user8", "ROOM-B", nextMonday.AddDays(14), "09:30", "10:30", "Workshop", 4, cancellationToken);
        await BookAsync("user6", "DESK-1", nextMonday.AddDays(2), "13:00", "17:00", "Desk afternoon", 1, cancellationToken);

        await SeriesAsync("user1", "ROOM-B", "Team stand-up", "09:00", "10:00", RecurrenceFrequency.Weekly, nextMonday, nextMonday.AddDays(49), null, cancellationToken);
        await SeriesAsync("user7", "DESK-1", "Desk days", "09:00", "17:00", RecurrenceFrequency.Daily, nextMonday, nextMonday.AddDays(11), null, cancellationToken);
        await SeriesAsync("user9", "ROOM-C", "Training block", "12:00", "14:00", RecurrenceFrequency.Weekly, nextMonday, nextMonday.AddDays(27), [DayOfWeek.Monday, DayOfWeek.Saturday], cancellationToken);
        var retrospective = await SeriesAsync("user2", "ROOM-A", "Retrospective", "16:00", "17:00", RecurrenceFrequency.Weekly, nextMonday.AddDays(4), nextMonday.AddDays(25), null, cancellationToken);
        await new SeriesService(db, new SeedUser("user2"), _past).CancelAsync(retrospective, new CancelSeriesRequest("Moved online"), cancellationToken);

        try
        {
            var request = SeriesRequest("ROOM-B", "Coaching", "09:30", "10:00", RecurrenceFrequency.Weekly, nextMonday, nextMonday.AddDays(21), null) with { ConflictMode = SeriesConflictMode.AllOrNothing };
            await new SeriesService(db, new SeedUser("user3"), _past).CreateAsync(request, cancellationToken);
        }
        catch (SeriesNotBookedException)
        {
            // Clashes with the stand-up series; the clashes are recorded.
        }
    }

    private async Task SeedResourcesAsync(CancellationToken cancellationToken)
    {
        var types = new ResourceTypeService(db, _past);
        foreach (var (code, name) in new[] { ("ROOM", "Meeting room"), ("DESK", "Hot desk"), ("VEHICLE", "Pool vehicle") })
        {
            _types[code] = (await types.CreateAsync(new CreateResourceTypeRequest(code, name), cancellationToken)).Id;
        }

        var weekdays = Hours(DayOfWeek.Monday, DayOfWeek.Friday, "08:00", "18:00");
        var resources = new ResourceService(db, _past);
        foreach (var (code, name, type, capacity, location, buffer, cutoff, hours) in new (string, string, string, int, string?, int, int, IReadOnlyList<OpeningHoursRequest>)[]
        {
            ("ROOM-A", "Meeting room A", "ROOM", 8, "Floor 1", 15, 24, weekdays),
            ("ROOM-B", "Meeting room B", "ROOM", 4, "Floor 1", 0, 2, weekdays),
            ("ROOM-C", "Training room", "ROOM", 20, "Floor 2", 30, 48, [.. Hours(DayOfWeek.Monday, DayOfWeek.Friday, "07:30", "20:00"), new(DayOfWeek.Saturday, Time("09:00"), Time("13:00"))]),
            ("ROOM-OLD", "Old meeting room", "ROOM", 6, "Floor 3", 0, 24, weekdays),
            ("DESK-1", "Hot desk 1", "DESK", 1, "Floor 2", 0, 0, Hours(DayOfWeek.Monday, DayOfWeek.Friday, "07:00", "19:00")),
            ("DESK-2", "Hot desk 2", "DESK", 1, "Floor 2", 0, 0, Hours(DayOfWeek.Monday, DayOfWeek.Friday, "07:00", "19:00")),
            ("VAN-1", "Pool van 1", "VEHICLE", 3, "Car park", 30, 48, Hours(DayOfWeek.Monday, DayOfWeek.Sunday, "06:00", "22:00")),
        })
        {
            var request = new CreateResourceRequest(code, name, _types[type], capacity, location, buffer, cutoff, hours);
            _resources[code] = (await resources.CreateAsync(request, cancellationToken)).Id;
        }

        await resources.DeactivateAsync(_resources["ROOM-OLD"], cancellationToken);
    }

    private async Task<int> BookAsync(string actor, string resource, DateOnly date, string start, string end, string title, int attendees, CancellationToken cancellationToken)
    {
        var request = new CreateBookingRequest(_resources[resource], date, Time(start), Time(end), title, attendees);
        return (await Bookings(actor).CreateAsync(request, cancellationToken)).Id;
    }

    private async Task TryBookAsync(string actor, string resource, DateOnly date, string start, string end, string title, CancellationToken cancellationToken)
    {
        try
        {
            await BookAsync(actor, resource, date, start, end, title, 1, cancellationToken);
        }
        catch (BookingConflictException)
        {
            // Turned down on purpose; the request is recorded as a conflict.
        }
    }

    private async Task<int> SeriesAsync(
        string actor,
        string resource,
        string title,
        string start,
        string end,
        RecurrenceFrequency frequency,
        DateOnly firstDate,
        DateOnly until,
        IReadOnlyList<DayOfWeek>? days,
        CancellationToken cancellationToken)
    {
        var request = SeriesRequest(resource, title, start, end, frequency, firstDate, until, days);
        return (await new SeriesService(db, new SeedUser(actor), _past).CreateAsync(request, cancellationToken)).Id;
    }

    private CreateSeriesRequest SeriesRequest(string resource, string title, string start, string end, RecurrenceFrequency frequency, DateOnly firstDate, DateOnly until, IReadOnlyList<DayOfWeek>? days) =>
        new(_resources[resource], title, Time(start), Time(end), frequency, firstDate, until, DaysOfWeek: days);

    private BookingService Bookings(string actor) => new(db, new SeedUser(actor), _past);

    private static OpeningHoursRequest[] Hours(DayOfWeek first, DayOfWeek last, string opens, string closes)
    {
        var days = Enum.GetValues<DayOfWeek>()
            .Where(d => WeeklyHours.DayIndex(d) >= WeeklyHours.DayIndex(first) && WeeklyHours.DayIndex(d) <= WeeklyHours.DayIndex(last));
        return days.Select(d => new OpeningHoursRequest(d, Time(opens), Time(closes))).ToArray();
    }

    private static TimeOnly Time(string value) => TimeOnly.ParseExact(value, "HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The date itself on a weekday, otherwise the Monday after.</summary>
    private static DateOnly Workday(DateOnly date) => date.DayOfWeek switch
    {
        DayOfWeek.Saturday => date.AddDays(2),
        DayOfWeek.Sunday => date.AddDays(1),
        _ => date,
    };

    /// <summary>The first date on or after <paramref name="from"/> that falls on <paramref name="day"/>.</summary>
    private static DateOnly Weekday(DateOnly from, DayOfWeek day) => from.AddDays(((int)day - (int)from.DayOfWeek + 7) % 7);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class SeedUser(string name) : ICurrentUser
    {
        public string Name { get; } = name;
    }
}
