using System.Collections.Concurrent;
using BookWise.Application.Abstractions;
using BookWise.Domain.Bookings;
using BookWise.Domain.Common;

namespace BookWise.IntegrationTests.Infrastructure;

/// <summary>Stands in for the future event subscribers and remembers what was dispatched.</summary>
public sealed class RecordingEventHandler :
    IDomainEventHandler<BookingCreated>,
    IDomainEventHandler<BookingCancelled>,
    IDomainEventHandler<BookingConflictRejected>
{
    private readonly ConcurrentQueue<IDomainEvent> _events = new();

    public IReadOnlyList<T> Received<T>()
        where T : IDomainEvent =>
        _events.OfType<T>().ToList();

    public Task HandleAsync(BookingCreated domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    public Task HandleAsync(BookingCancelled domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    public Task HandleAsync(BookingConflictRejected domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    private Task Record(IDomainEvent domainEvent)
    {
        _events.Enqueue(domainEvent);
        return Task.CompletedTask;
    }
}
