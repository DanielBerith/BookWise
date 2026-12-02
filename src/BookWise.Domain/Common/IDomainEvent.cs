namespace BookWise.Domain.Common;

public interface IDomainEvent
{
    DateTimeOffset OccurredAt { get; }
}
