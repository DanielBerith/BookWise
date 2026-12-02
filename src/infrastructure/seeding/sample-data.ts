import { BookingConflictError } from "../../application/bookings/booking-views.js";
import { SystemActor, type Clock } from "../../application/common/ports.js";
import { SeriesNotBookedError } from "../../application/series/series-service.js";
import type { Services } from "../../application/services.js";
import { addDays, dateOf, type DateOnly } from "../../domain/common/dates.js";
import { dayIndex, dayOfWeek, DaysOfWeek, siteTime, type DayOfWeek } from "../../domain/scheduling/site-time.js";
import { FixedClock } from "../time/clocks.js";

export const HistoryDays = 14;

function workday(date: DateOnly): DateOnly {
  const day = dayOfWeek(date);
  return day === "Saturday" ? addDays(date, 2) : day === "Sunday" ? addDays(date, 1) : date;
}

function next(from: DateOnly, day: DayOfWeek): DateOnly {
  return addDays(from, (dayIndex(day) - dayIndex(dayOfWeek(from)) + 7) % 7);
}

function hours(first: DayOfWeek, last: DayOfWeek, opens: string, closes: string) {
  return DaysOfWeek.slice(dayIndex(first), dayIndex(last) + 1).map((day) => ({ day, opens, closes }));
}

/** Adds one example of every case, entered as of 14 days ago. Returns false if data exists. */
export async function seedSampleData(servicesAt: (clock: Clock) => Services, clock: Clock): Promise<boolean> {
  if (servicesAt(clock).resourceTypes.list({}).totalCount > 0) {
    return false;
  }
  const today = dateOf(clock.now());
  const past = servicesAt(new FixedClock(new Date(siteTime(addDays(today, -HistoryDays), "07:00"))));

  const types = new Map<string, number>();
  for (const [code, name] of [
    ["ROOM", "Meeting room"],
    ["DESK", "Hot desk"],
    ["VEHICLE", "Pool vehicle"],
  ] as const) {
    types.set(code, (await past.resourceTypes.create(SystemActor, { code, name })).id);
  }

  const weekdays = hours("Monday", "Friday", "08:00", "18:00");
  const resources = new Map<string, number>();
  for (const [code, name, type, capacity, location, bufferMinutes, cancellationCutoffHours, openingHours] of [
    ["ROOM-A", "Meeting room A", "ROOM", 8, "Floor 1", 15, 24, weekdays],
    ["ROOM-B", "Meeting room B", "ROOM", 4, "Floor 1", 0, 2, weekdays],
    ["ROOM-C", "Training room", "ROOM", 20, "Floor 2", 30, 48, [...hours("Monday", "Friday", "07:30", "20:00"), { day: "Saturday", opens: "09:00", closes: "13:00" }]],
    ["ROOM-OLD", "Old meeting room", "ROOM", 6, "Floor 3", 0, 24, weekdays],
    ["DESK-1", "Hot desk 1", "DESK", 1, "Floor 2", 0, 0, hours("Monday", "Friday", "07:00", "19:00")],
    ["DESK-2", "Hot desk 2", "DESK", 1, "Floor 2", 0, 0, hours("Monday", "Friday", "07:00", "19:00")],
    ["VAN-1", "Pool van 1", "VEHICLE", 3, "Car park", 30, 48, hours("Monday", "Sunday", "06:00", "22:00")],
  ] as const) {
    const request = { code, name, resourceTypeId: types.get(type), capacity, location, bufferMinutes, cancellationCutoffHours, openingHours };
    resources.set(code, (await past.resources.create(SystemActor, request)).id);
  }
  await past.resources.deactivate(SystemActor, resources.get("ROOM-OLD") ?? 0);

  const book = async (actor: string, resource: string, date: DateOnly, startTime: string, endTime: string, title: string, attendees: number) =>
    (await past.bookings.create(actor, { resourceId: resources.get(resource), date, startTime, endTime, title, attendees })).id;
  const tryBook = async (actor: string, resource: string, date: DateOnly, startTime: string, endTime: string, title: string) => {
    try {
      await book(actor, resource, date, startTime, endTime, title, 1);
    } catch (error) {
      // Turned down on purpose; the request is recorded as a conflict.
      if (!(error instanceof BookingConflictError)) {
        throw error;
      }
    }
  };
  const series = (actor: string, resource: string, title: string, startTime: string, endTime: string, frequency: string, firstDate: DateOnly, until: DateOnly, extra: object = {}) =>
    past.series.create(actor, { resourceId: resources.get(resource), title, startTime, endTime, frequency, firstDate, until, ...extra });

  const nextWorkday = workday(addDays(today, 1));
  const dayAfter = workday(addDays(nextWorkday, 1));
  const nextMonday = next(addDays(today, 1), "Monday");

  // History, and two bookings back to back with the 15-minute buffer of ROOM-A between them.
  await book("user1", "ROOM-A", workday(addDays(today, -10)), "10:00", "11:00", "Project kick-off", 6);
  await book("user1", "ROOM-A", nextWorkday, "09:00", "10:00", "Weekly planning", 5);
  await book("user2", "ROOM-A", nextWorkday, "10:15", "11:00", "Supplier call", 2);

  // Turned down: one overlaps, the other only touches the buffer.
  await tryBook("user3", "ROOM-A", nextWorkday, "09:30", "10:30", "Budget review");
  await tryBook("user3", "ROOM-A", nextWorkday, "11:00", "12:00", "Budget review");

  const interview = await book("user2", "ROOM-A", dayAfter, "14:00", "15:00", "Interview", 3);
  await past.bookings.cancel("user2", interview, { reason: "Candidate withdrew" });

  const oneToOne = await book("user4", "ROOM-B", nextWorkday, "14:00", "15:00", "One-to-one", 2);
  await past.bookings.change("user4", oneToOne, { date: nextWorkday, startTime: "15:00", endTime: "16:00", title: "One-to-one", attendees: 2 });

  // Its 48-hour cut-off has passed, so it can no longer be cancelled or changed.
  await book("user5", "VAN-1", addDays(today, 1), "06:00", "09:00", "Delivery run", 2);

  await book("user8", "ROOM-B", addDays(nextMonday, 14), "09:30", "10:30", "Workshop", 4);
  await book("user6", "DESK-1", addDays(nextMonday, 2), "13:00", "17:00", "Desk afternoon", 1);

  await series("user1", "ROOM-B", "Team stand-up", "09:00", "10:00", "Weekly", nextMonday, addDays(nextMonday, 49));
  await series("user7", "DESK-1", "Desk days", "09:00", "17:00", "Daily", nextMonday, addDays(nextMonday, 11));
  await series("user9", "ROOM-C", "Training block", "12:00", "14:00", "Weekly", nextMonday, addDays(nextMonday, 27), { daysOfWeek: ["Monday", "Saturday"] });
  const retrospective = await series("user2", "ROOM-A", "Retrospective", "16:00", "17:00", "Weekly", addDays(nextMonday, 4), addDays(nextMonday, 25));
  await past.series.cancel("user2", retrospective.id, { reason: "Moved online" });

  try {
    await series("user3", "ROOM-B", "Coaching", "09:30", "10:00", "Weekly", nextMonday, addDays(nextMonday, 21), { conflictMode: "AllOrNothing" });
  } catch (error) {
    // Clashes with the stand-up series; the clashes are recorded.
    if (!(error instanceof SeriesNotBookedError)) {
      throw error;
    }
  }
  return true;
}
