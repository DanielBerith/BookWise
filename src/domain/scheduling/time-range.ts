import type { DateOnly } from "../common/dates.js";
import { addMinutes, dateAt, describeSiteTime, minutesBetween, siteTime, timeAt, type SiteTime, type TimeOfDay } from "./site-time.js";

/** A period from start up to, but not including, end. */
export class TimeRange {
  readonly start: SiteTime;
  readonly end: SiteTime;

  constructor(start: SiteTime, end: SiteTime) {
    if (end <= start) {
      throw new RangeError("The end must be after the start.");
    }
    this.start = start;
    this.end = end;
  }

  static on(date: DateOnly, start: TimeOfDay, end: TimeOfDay): TimeRange {
    return new TimeRange(siteTime(date, start), siteTime(date, end));
  }

  static from(start: SiteTime, minutes: number): TimeRange {
    return new TimeRange(start, addMinutes(start, minutes));
  }

  get minutes(): number {
    return minutesBetween(this.start, this.end);
  }

  get date(): DateOnly {
    return dateAt(this.start);
  }

  overlaps(other: TimeRange): boolean {
    return this.start < other.end && other.start < this.end;
  }

  contains(other: TimeRange): boolean {
    return this.start <= other.start && other.end <= this.end;
  }

  equals(other: TimeRange): boolean {
    return this.start === other.start && this.end === other.end;
  }

  widen(minutes: number): TimeRange {
    return new TimeRange(addMinutes(this.start, -minutes), addMinutes(this.end, minutes));
  }

  toString(): string {
    return `${describeSiteTime(this.start)}–${timeAt(this.end)}`;
  }
}
