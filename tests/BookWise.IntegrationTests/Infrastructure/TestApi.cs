using System.Globalization;
using System.Net;
using BookWise.Application.Bookings;
using BookWise.Application.Common;
using BookWise.Application.Resources;
using BookWise.Application.ResourceTypes;
using BookWise.Application.Series;
using BookWise.Domain.Series;

namespace BookWise.IntegrationTests.Infrastructure;

/// <summary>Shortcuts for setting up resources, bookings and series through the HTTP API.</summary>
public sealed class TestApi(ApiFactory factory, string actor)
{
    public static readonly DateOnly Monday = new(2026, 3, 16);
    public static readonly DateOnly Tuesday = Monday.AddDays(1);
    public static readonly DateOnly Wednesday = Monday.AddDays(2);
    public static readonly DateOnly Saturday = Monday.AddDays(5);
    public static readonly DateOnly NextMonday = Monday.AddDays(7);

    public HttpClient Client { get; } = factory.ClientFor(actor);

    public TestApi As(string otherActor) => new(factory, otherActor);

    public static string UniqueCode(string prefix) => $"{prefix}{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

    public static TimeOnly T(string value) => TimeOnly.ParseExact(value, "HH:mm", CultureInfo.InvariantCulture);

    public static DateTime At(DateOnly date, string time) => date.ToDateTime(T(time));

    public static OpeningHoursRequest[] Hours(string opens, string closes, params DayOfWeek[] days) =>
        days.Select(d => new OpeningHoursRequest(d, T(opens), T(closes))).ToArray();

    public static OpeningHoursRequest[] Weekdays(string opens = "08:00", string closes = "18:00") =>
        Hours(opens, closes, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday);

    public async Task<ResourceTypeDto> CreateTypeAsync() =>
        await (await Client.PostJsonAsync("/api/resource-types", new CreateResourceTypeRequest(UniqueCode("T"), "Resource type"))).ReadAsync<ResourceTypeDto>(HttpStatusCode.Created);

    public Task<HttpResponseMessage> PostResourceAsync(int typeId, int capacity = 8, int buffer = 15, int cutoff = 24, OpeningHoursRequest[]? hours = null, string? code = null) =>
        Client.PostJsonAsync("/api/resources", new CreateResourceRequest(code ?? UniqueCode("R"), "Resource", typeId, capacity, "Floor 1", buffer, cutoff, hours ?? Weekdays()));

    public async Task<ResourceDto> CreateResourceAsync(int typeId, int capacity = 8, int buffer = 15, int cutoff = 24, OpeningHoursRequest[]? hours = null) =>
        await (await PostResourceAsync(typeId, capacity, buffer, cutoff, hours)).ReadAsync<ResourceDto>(HttpStatusCode.Created);

    /// <summary>A resource of a type of its own, open on weekdays from 08:00 to 18:00 unless said otherwise.</summary>
    public async Task<ResourceDto> NewResourceAsync(int capacity = 8, int buffer = 15, int cutoff = 24, OpeningHoursRequest[]? hours = null) =>
        await CreateResourceAsync((await CreateTypeAsync()).Id, capacity, buffer, cutoff, hours);

    public Task<ResourceDto> GetResourceAsync(int id) => Client.GetOkAsync<ResourceDto>($"/api/resources/{id}");

    public Task<HttpResponseMessage> PostBookingAsync(int resourceId, DateOnly date, string start, string end, int? attendees = null, string title = "Meeting") =>
        Client.PostJsonAsync("/api/bookings", new CreateBookingRequest(resourceId, date, T(start), T(end), title, attendees));

    public async Task<BookingDto> BookAsync(int resourceId, DateOnly date, string start, string end, int? attendees = null, string title = "Meeting") =>
        await (await PostBookingAsync(resourceId, date, start, end, attendees, title)).ReadAsync<BookingDto>(HttpStatusCode.Created);

    public Task<BookingDto> GetBookingAsync(int id) => Client.GetOkAsync<BookingDto>($"/api/bookings/{id}");

    public Task<HttpResponseMessage> PostCancelAsync(int bookingId, string? reason = null) =>
        Client.PostJsonAsync($"/api/bookings/{bookingId}/cancel", new CancelBookingRequest(reason));

    public Task<HttpResponseMessage> PutBookingAsync(int bookingId, DateOnly date, string start, string end, int? attendees = null, string title = "Meeting") =>
        Client.PutJsonAsync($"/api/bookings/{bookingId}", new ChangeBookingRequest(date, T(start), T(end), title, attendees));

    public static CreateSeriesRequest Series(
        int resourceId,
        RecurrenceFrequency frequency,
        DateOnly firstDate,
        DateOnly until,
        string start = "09:00",
        string end = "10:00",
        IReadOnlyList<DayOfWeek>? days = null,
        SeriesConflictMode? mode = null) =>
        new(resourceId, "Stand-up", T(start), T(end), frequency, firstDate, until, DaysOfWeek: days, ConflictMode: mode);

    public Task<HttpResponseMessage> PostSeriesAsync(CreateSeriesRequest request) => Client.PostJsonAsync("/api/series", request);

    public async Task<SeriesDto> CreateSeriesAsync(CreateSeriesRequest request) =>
        await (await PostSeriesAsync(request)).ReadAsync<SeriesDto>(HttpStatusCode.Created);

    public Task<SeriesDto> GetSeriesAsync(int id) => Client.GetOkAsync<SeriesDto>($"/api/series/{id}");

    public Task<PagedResult<T>> ListAsync<T>(string url) => Client.GetOkAsync<PagedResult<T>>(url);
}
