import { expect } from "vitest";
import { Booking } from "../../../src/domain/bookings/booking.js";
import { addDays, type DateOnly } from "../../../src/domain/common/dates.js";
import { BusinessRuleError } from "../../../src/domain/common/errors.js";
import { Resource, type ResourceDetails } from "../../../src/domain/resources/resource.js";
import type { BookedSlot } from "../../../src/domain/scheduling/conflict-detector.js";
import { DaysOfWeek, siteTime, type DayOfWeek, type SiteTime } from "../../../src/domain/scheduling/site-time.js";
import { TimeRange } from "../../../src/domain/scheduling/time-range.js";
import type { OpeningHours } from "../../../src/domain/scheduling/weekly-hours.js";

/** The clock stands at Monday 16 March 2026, 09:00 site time. */
export const Monday: DateOnly = "2026-03-16";
export const Tuesday = addDays(Monday, 1);
export const Wednesday = addDays(Monday, 2);
export const Saturday = addDays(Monday, 5);
export const Now: SiteTime = siteTime(Monday, "09:00");
export const Stamp = new Date(Now);

export function at(date: DateOnly, time: string): SiteTime {
  return siteTime(date, time);
}

export function range(date: DateOnly, start: string, end: string): TimeRange {
  return TimeRange.on(date, start, end);
}

export function days(opens: string, closes: string, ...list: DayOfWeek[]): OpeningHours[] {
  return list.map((day) => ({ day, opens, closes }));
}

export function weekdays(opens = "08:00", closes = "18:00"): OpeningHours[] {
  return days(opens, closes, "Monday", "Tuesday", "Wednesday", "Thursday", "Friday");
}

export function everyDay(opens: string, closes: string): OpeningHours[] {
  return days(opens, closes, ...DaysOfWeek);
}

export function details({ capacity = 8, buffer = 15, cutoff = 24, name = "Meeting room A" } = {}): ResourceDetails {
  return { name, resourceTypeId: 1, capacity, location: "Floor 1", bufferMinutes: buffer, cancellationCutoffHours: cutoff };
}

export interface RoomOptions {
  capacity?: number;
  buffer?: number;
  cutoff?: number;
  hours?: OpeningHours[];
  code?: string;
}

export function room({ capacity = 8, buffer = 15, cutoff = 24, hours = weekdays(), code = "ROOM-A" }: RoomOptions = {}): Resource {
  const resource = Resource.create(code, details({ capacity, buffer, cutoff }), hours, Stamp);
  resource.assignId(1);
  return resource;
}

export function book(resource: Resource, time: TimeRange, attendees = 1, title = "Meeting"): Booking {
  return Booking.create(resource, time, { title, attendees, notes: null }, "user1", Stamp);
}

export function slot(bookingId: number, date: DateOnly, start: string, end: string): BookedSlot {
  return { bookingId, range: range(date, start, end) };
}

export function codeOf(action: () => unknown): string {
  try {
    action();
  } catch (error) {
    expect(error).toBeInstanceOf(BusinessRuleError);
    return (error as BusinessRuleError).code;
  }
  throw new Error("Expected a business rule to be broken.");
}

export function messageOf(action: () => unknown): string {
  try {
    action();
  } catch (error) {
    expect(error).toBeInstanceOf(BusinessRuleError);
    return (error as BusinessRuleError).message;
  }
  throw new Error("Expected a business rule to be broken.");
}
