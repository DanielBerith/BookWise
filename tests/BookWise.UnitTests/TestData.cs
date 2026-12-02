using System.Globalization;
using System.Reflection;
using BookWise.Domain.Bookings;
using BookWise.Domain.Common;
using BookWise.Domain.Resources;
using BookWise.Domain.Scheduling;

namespace BookWise.UnitTests;

/// <summary>Builders for the domain tests. The clock stands at Monday 16 March 2026, 09:00 site time.</summary>
internal static class TestData
{
    public static readonly DateOnly Monday = new(2026, 3, 16);
    public static readonly DateOnly Tuesday = Monday.AddDays(1);
    public static readonly DateOnly Wednesday = Monday.AddDays(2);
    public static readonly DateOnly Saturday = Monday.AddDays(5);
    public static readonly DateTime Now = Monday.ToDateTime(new TimeOnly(9, 0));
    public static readonly DateTimeOffset Stamp = new(Now, TimeSpan.Zero);

    public static TimeOnly T(string value) => TimeOnly.ParseExact(value, "HH:mm", CultureInfo.InvariantCulture);

    public static DateTime At(DateOnly date, string time) => date.ToDateTime(T(time));

    public static TimeRange Range(DateOnly date, string start, string end) => TimeRange.On(date, T(start), T(end));

    public static OpeningHours[] Days(string opens, string closes, params DayOfWeek[] days) =>
        days.Select(d => new OpeningHours(d, T(opens), T(closes))).ToArray();

    public static OpeningHours[] Weekdays(string opens = "08:00", string closes = "18:00") =>
        Days(opens, closes, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday);

    public static OpeningHours[] EveryDay(string opens, string closes) => Days(opens, closes, Enum.GetValues<DayOfWeek>());

    public static ResourceDetails Details(int capacity = 8, int buffer = 15, int cutoff = 24, string name = "Meeting room A") =>
        new(name, 1, capacity, "Floor 1", buffer, cutoff);

    public static Resource Room(int capacity = 8, int buffer = 15, int cutoff = 24, IEnumerable<OpeningHours>? hours = null, string code = "ROOM-A") =>
        WithId(new Resource(code, Details(capacity, buffer, cutoff), hours ?? Weekdays(), Stamp), 1);

    public static Booking Book(Resource resource, TimeRange range, int attendees = 1, string title = "Meeting") =>
        new(resource, range, new BookingDetails(title, attendees, null), "user1", Stamp);

    public static BookedSlot Slot(int bookingId, DateOnly date, string start, string end) => new(bookingId, Range(date, start, end));

    public static string CodeOf(Action action) => Assert.Throws<BusinessRuleException>(action).Code;

    /// <summary>Gives an entity the id the database would, for tests that refer to it.</summary>
    public static T WithId<T>(T entity, int id)
        where T : Entity
    {
        typeof(Entity).GetProperty(nameof(Entity.Id), BindingFlags.Public | BindingFlags.Instance)!.SetValue(entity, id);
        return entity;
    }
}
