import { SlotChecker } from "../bookings/slot-checker.js";
import { addDays, type DateOnly } from "../common/dates.js";
import type { Resource } from "../resources/resource.js";
import { FreeSlotFinder } from "./free-slot-finder.js";
import { dateAt, siteTime, type SiteTime, type TimeOfDay } from "./site-time.js";
import { TimeRange } from "./time-range.js";

export interface ResourceAvailability {
  readonly resource: Resource;
  readonly date: DateOnly;
  readonly open: TimeRange;
  readonly windows: readonly TimeRange[];
  readonly firstStart: SiteTime;
}

export const AvailabilityCalculator = {
  for(
    resource: Resource,
    date: DateOnly,
    booked: Iterable<TimeRange>,
    durationMinutes: number,
    attendees: number,
    now: SiteTime,
    from: TimeOfDay | null = null,
    to: TimeOfDay | null = null,
  ): ResourceAvailability | null {
    if (!resource.isActive || attendees > resource.capacity || date > addDays(dateAt(now), SlotChecker.maxDaysAhead)) {
      return null;
    }
    const open = resource.openOn(date);
    if (!open) {
      return null;
    }
    const start = from !== null ? Math.max(siteTime(date, from), open.start) : open.start;
    const end = to !== null ? Math.min(siteTime(date, to), open.end) : open.end;
    if (end <= start) {
      return null;
    }
    const windows = FreeSlotFinder.freeWindows(new TimeRange(start, end), booked, resource.bufferMinutes, durationMinutes, now);
    const first = windows[0];
    return first ? { resource, date, open, windows, firstStart: first.start } : null;
  },

  /** By the first free start, then the smallest capacity, then the code. */
  rank(availability: Iterable<ResourceAvailability>): ResourceAvailability[] {
    return [...availability].sort(
      (a, b) =>
        a.firstStart - b.firstStart ||
        a.resource.capacity - b.resource.capacity ||
        (a.resource.code < b.resource.code ? -1 : a.resource.code > b.resource.code ? 1 : 0),
    );
  },

  firstSlot(availability: ResourceAvailability, durationMinutes: number): TimeRange {
    return TimeRange.from(availability.firstStart, durationMinutes);
  },
};
