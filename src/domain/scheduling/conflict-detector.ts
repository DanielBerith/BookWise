import type { TimeRange } from "./time-range.js";

/** A confirmed booking that holds time on a resource; id 0 for an occurrence of a series still being planned. */
export interface BookedSlot {
  readonly bookingId: number;
  readonly range: TimeRange;
}

/**
 * A booking blocks its own time plus the resource's buffer before and after it, so with a 15-minute buffer a
 * booking ending at 11:00 leaves the resource free from 11:15. The new booking's buffer must not reach into an
 * existing one either.
 */
export const ConflictDetector = {
  conflicts(requested: TimeRange, booked: Iterable<BookedSlot>, bufferMinutes: number): BookedSlot[] {
    return [...booked]
      .filter((b) => b.range.widen(bufferMinutes).overlaps(requested))
      .sort((a, b) => a.range.start - b.range.start || a.bookingId - b.bookingId);
  },
};
