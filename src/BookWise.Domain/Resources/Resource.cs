using BookWise.Domain.Common;
using BookWise.Domain.Scheduling;

namespace BookWise.Domain.Resources;

/// <summary>The details of a resource that can change after it is created.</summary>
public sealed record ResourceDetails(
    string Name,
    int ResourceTypeId,
    int Capacity,
    string? Location,
    int BufferMinutes,
    int CancellationCutoffHours);

/// <summary>
/// Something that can be booked: a room, a desk, a vehicle. It has a capacity, weekly opening hours, a buffer
/// kept free between bookings and a cut-off after which bookings can no longer be cancelled or changed.
/// </summary>
public sealed class Resource : AggregateRoot
{
    public const string EntityName = "Resource";
    public const int CodeMaxLength = 20;
    public const int NameMaxLength = 100;
    public const int LocationMaxLength = 100;
    public const int MaxCapacity = 500;
    public const int MaxBufferMinutes = 120;
    public const int BufferStepMinutes = 5;
    public const int MaxCancellationCutoffHours = 168;

    private Resource()
    {
    }

    public Resource(string code, ResourceDetails details, IEnumerable<OpeningHours> openingHours, DateTimeOffset now)
    {
        Code = Guard.Code(code, "Code", CodeMaxLength);
        Apply(details);
        OpeningHours = WeeklyHours.Validate(openingHours);
        IsActive = true;
        CreatedAt = now;
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public int ResourceTypeId { get; private set; }

    /// <summary>How many people a booking can be for.</summary>
    public int Capacity { get; private set; }

    public string? Location { get; private set; }

    /// <summary>Minutes kept free before and after every booking, for cleaning or handover.</summary>
    public int BufferMinutes { get; private set; }

    /// <summary>Hours before the start after which a booking can no longer be cancelled or changed.</summary>
    public int CancellationCutoffHours { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>
    /// Counts the bookings made or moved on this resource. Saving it with the booking makes two requests that
    /// book the same resource at once collide on the resource's version, so the second one checks again.
    /// </summary>
    public int ScheduleRevision { get; private set; }

    public IReadOnlyList<OpeningHours> OpeningHours { get; private set; } = [];

    /// <summary>The period the resource is open on a date, or null when it is closed that day.</summary>
    public TimeRange? OpenOn(DateOnly date) => WeeklyHours.On(OpeningHours, date)?.On(date);

    /// <summary>
    /// Changes the details. The capacity cannot drop below the largest upcoming booking.
    /// </summary>
    public void Update(ResourceDetails details, int largestUpcomingBooking)
    {
        if (details.Capacity < largestUpcomingBooking)
        {
            throw new BusinessRuleException(
                "capacity_below_bookings",
                $"Resource {Code} has an upcoming booking for {largestUpcomingBooking} people, so its capacity cannot drop to {details.Capacity}.");
        }

        Apply(details);
    }

    /// <summary>Replaces the opening hours. Every upcoming booking must still fall within the new hours.</summary>
    public void SetOpeningHours(IEnumerable<OpeningHours> openingHours, IEnumerable<TimeRange> upcomingBookings)
    {
        var week = WeeklyHours.Validate(openingHours);
        var outside = upcomingBookings
            .Where(b => WeeklyHours.On(week, b.Date)?.On(b.Date).Contains(b) != true)
            .OrderBy(b => b.Start)
            .ToList();
        if (outside.Count > 0)
        {
            throw new BusinessRuleException(
                "bookings_outside_new_hours",
                $"{outside.Count} upcoming booking(s) would fall outside the new opening hours, the first on {outside[0]}.");
        }

        OpeningHours = week;
    }

    public void Deactivate(int upcomingBookings)
    {
        if (!IsActive)
        {
            throw new BusinessRuleException("resource_already_inactive", $"Resource {Code} is already inactive.");
        }

        if (upcomingBookings > 0)
        {
            throw new BusinessRuleException(
                "resource_has_upcoming_bookings",
                $"Resource {Code} has {upcomingBookings} upcoming booking(s); cancel them before deactivating it.");
        }

        IsActive = false;
    }

    public void Activate()
    {
        if (IsActive)
        {
            throw new BusinessRuleException("resource_already_active", $"Resource {Code} is already active.");
        }

        IsActive = true;
    }

    public void EnsureActive()
    {
        if (!IsActive)
        {
            throw new BusinessRuleException("resource_inactive", $"Resource {Code} is inactive and cannot be booked.");
        }
    }

    /// <summary>Marks the schedule as changed; called whenever a booking is made or moved.</summary>
    public void TouchSchedule() => ScheduleRevision++;

    private void Apply(ResourceDetails details)
    {
        Name = Guard.Text(details.Name, "Name", NameMaxLength);
        ResourceTypeId = details.ResourceTypeId;
        Capacity = Guard.Range(details.Capacity, "Capacity", 1, MaxCapacity);
        Location = Guard.OptionalText(details.Location, "Location", LocationMaxLength);
        BufferMinutes = Guard.Range(details.BufferMinutes, "Buffer", 0, MaxBufferMinutes);
        if (BufferMinutes % BufferStepMinutes != 0)
        {
            throw new BusinessRuleException("invalid_buffer", $"The buffer must be a multiple of {BufferStepMinutes} minutes.");
        }

        CancellationCutoffHours = Guard.Range(details.CancellationCutoffHours, "Cancellation cut-off", 0, MaxCancellationCutoffHours);
    }
}
