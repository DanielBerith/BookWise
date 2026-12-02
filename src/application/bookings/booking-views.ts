import type { Booking, BookingStatus } from "../../domain/bookings/booking.js";
import type { SlotCheck } from "../../domain/bookings/slot-checker.js";
import { BusinessRuleError } from "../../domain/common/errors.js";
import type { BookedSlot } from "../../domain/scheduling/conflict-detector.js";
import { formatSiteTime, type SiteTime } from "../../domain/scheduling/site-time.js";
import type { TimeRange } from "../../domain/scheduling/time-range.js";

export interface BookingDto {
  id: number;
  resourceId: number;
  resourceCode: string;
  seriesId: number | null;
  date: string;
  start: string;
  end: string;
  title: string;
  attendees: number;
  notes: string | null;
  status: BookingStatus;
  bookedBy: string;
  createdAt: Date;
  cancellationCutoffHours: number;
  cancellationDeadline: string;
  canChange: boolean;
  cancelledBy: string | null;
  cancelledAt: Date | null;
  cancellationReason: string | null;
  allowedTransitions: BookingStatus[];
}

export function toBookingDto(booking: Booking, resourceCode: string, now: SiteTime): BookingDto {
  const canChange = booking.canChange(now);
  return {
    id: booking.id,
    resourceId: booking.resourceId,
    resourceCode,
    seriesId: booking.seriesId,
    date: booking.date,
    start: formatSiteTime(booking.start),
    end: formatSiteTime(booking.end),
    title: booking.title,
    attendees: booking.attendees,
    notes: booking.notes,
    status: booking.status,
    bookedBy: booking.bookedBy,
    createdAt: booking.createdAt,
    cancellationCutoffHours: booking.cancellationCutoffHours,
    cancellationDeadline: formatSiteTime(booking.cancellationDeadline),
    canChange,
    cancelledBy: booking.cancelledBy,
    cancelledAt: booking.cancelledAt,
    cancellationReason: booking.cancellationReason,
    allowedTransitions: canChange ? booking.allowedTransitions : [],
  };
}

export interface ConflictDto {
  bookingId: number;
  start: string;
  end: string;
}

export function toConflictDtos(conflicts: readonly BookedSlot[]): ConflictDto[] {
  return conflicts
    .filter((c) => c.bookingId > 0)
    .map((c) => ({ bookingId: c.bookingId, start: formatSiteTime(c.range.start), end: formatSiteTime(c.range.end) }));
}

export interface WindowDto {
  from: string;
  to: string;
  minutes: number;
}

export function toWindowDtos(windows: readonly TimeRange[]): WindowDto[] {
  return windows.map((w) => ({ from: formatSiteTime(w.start), to: formatSiteTime(w.end), minutes: w.minutes }));
}

export function slotsOf(bookings: readonly Booking[], excludeBookingId: number | null = null): BookedSlot[] {
  return bookings.filter((b) => b.id !== excludeBookingId).map((b) => ({ bookingId: b.id, range: b.range }));
}

export const BookingConflictCode = "booking_conflict";

export class BookingConflictError extends BusinessRuleError {
  constructor(check: SlotCheck, rejectionId: number) {
    super(BookingConflictCode, check.message ?? "The time clashes with other bookings.", {
      status: 409,
      title: "The time clashes with other bookings.",
      extensions: { rejectionId, conflicts: toConflictDtos(check.conflicts) },
    });
  }
}
