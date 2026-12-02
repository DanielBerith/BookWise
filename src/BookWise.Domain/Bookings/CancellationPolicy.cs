using System.Globalization;
using BookWise.Domain.Common;

namespace BookWise.Domain.Bookings;

/// <summary>
/// A booking can be cancelled or changed until its resource's cut-off before it starts: with a 24-hour
/// cut-off, a booking starting on Tuesday at 10:00 can be cancelled until Monday at 10:00.
/// </summary>
public static class CancellationPolicy
{
    public static DateTime Deadline(DateTime start, int cutoffHours) => start.AddHours(-cutoffHours);

    public static bool CanChange(DateTime start, int cutoffHours, DateTime now) => now <= Deadline(start, cutoffHours);

    public static void EnsureCanChange(DateTime start, int cutoffHours, DateTime now)
    {
        if (CanChange(start, cutoffHours, now))
        {
            return;
        }

        var rule = cutoffHours == 0
            ? "until it starts"
            : $"until {cutoffHours} hour(s) before it starts";
        throw new BusinessRuleException(
            "cancellation_cutoff_passed",
            string.Create(CultureInfo.InvariantCulture, $"This booking could be cancelled or changed {rule}; the deadline was {Deadline(start, cutoffHours):yyyy-MM-dd HH:mm}."));
    }
}
