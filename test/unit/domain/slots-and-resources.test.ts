import { describe, expect, it } from "vitest";
import type { BookingConflictRejected } from "../../../src/domain/bookings/booking-events.js";
import { ConflictRejection } from "../../../src/domain/bookings/conflict-rejection.js";
import { SlotChecker, type SlotCheck } from "../../../src/domain/bookings/slot-checker.js";
import { addDays } from "../../../src/domain/common/dates.js";
import { Resource } from "../../../src/domain/resources/resource.js";
import { ResourceType } from "../../../src/domain/resources/resource-type.js";
import type { BookedSlot } from "../../../src/domain/scheduling/conflict-detector.js";
import { dayOfWeek } from "../../../src/domain/scheduling/site-time.js";
import { TimeRange } from "../../../src/domain/scheduling/time-range.js";
import { at, codeOf, days, details, messageOf, Monday, Now, range, room, Saturday, slot, Stamp, Tuesday, Wednesday, weekdays } from "../support/test-data.js";

function check(time: TimeRange, attendees = 1, ...booked: BookedSlot[]): SlotCheck {
  return SlotChecker.check(room({ capacity: 8, buffer: 15 }), time, attendees, booked, Now);
}

describe("SlotChecker", () => {
  it("finds a time within the hours and clear of bookings free", () => {
    const free = check(range(Tuesday, "09:00", "10:00"));
    expect(free.isFree).toBe(true);
    expect(free.problem).toBe("None");
    expect(free.code).toBeNull();
    expect(free.message).toBeNull();
    expect(free.conflicts).toEqual([]);
  });

  it.each([
    ["09:10", "10:00"],
    ["09:00", "09:50"],
  ])("keeps bookings %s–%s on the grid", (start, end) => {
    expect(check(range(Tuesday, start, end)).code).toBe("not_on_grid");
    expect(check(range(Tuesday, start, end)).message).toBe("Bookings start and end on a quarter of an hour.");
  });

  it("refuses a booking that runs into the next day", () => {
    const late = check(new TimeRange(at(Tuesday, "23:00"), at(Wednesday, "01:00")));
    expect(late.problem).toBe("SpansDays");
    expect(late.code).toBe("spans_days");
  });

  it("keeps a booking ending at midnight on its own day", () => {
    expect(check(new TimeRange(at(Tuesday, "23:00"), at(Wednesday, "00:00"))).problem).toBe("OutsideOpeningHours");
  });

  it("refuses a time that has started", () => {
    const started = check(range(Monday, "08:45", "09:30"));
    expect(started.code).toBe("in_past");
    expect(started.message).toBe("The time 2026-03-16 08:45–09:30 has already started.");
  });

  it("still books a time starting now", () => {
    expect(check(range(Monday, "09:00", "10:00")).isFree).toBe(true);
  });

  it("books at most a year ahead", () => {
    const lastDay = addDays(Monday, SlotChecker.maxDaysAhead);
    expect(dayOfWeek(lastDay)).toBe("Tuesday");
    expect(check(range(lastDay, "09:00", "10:00")).isFree).toBe(true);
    const tooFar = check(range(addDays(Monday, SlotChecker.maxDaysAhead + 3), "09:00", "10:00"));
    expect(tooFar.code).toBe("too_far_ahead");
    expect(tooFar.message).toBe("Bookings can be made at most 365 days ahead.");
  });

  it("refuses more people than the resource holds", () => {
    const crowded = check(range(Tuesday, "09:00", "10:00"), 9);
    expect(crowded.code).toBe("over_capacity");
    expect(crowded.message).toBe("Resource ROOM-A holds 8; 9 were requested.");
    expect(check(range(Tuesday, "09:00", "10:00"), 8).isFree).toBe(true);
  });

  it("refuses a closed day", () => {
    const closed = check(range(Saturday, "09:00", "10:00"));
    expect(closed.code).toBe("closed");
    expect(closed.message).toBe("Resource ROOM-A is closed on Saturdays.");
  });

  it.each([
    ["07:45", "09:00"],
    ["17:30", "18:15"],
  ])("keeps %s–%s within the opening hours", (start, end) => {
    const outside = check(range(Tuesday, start, end));
    expect(outside.code).toBe("outside_opening_hours");
    expect(outside.message).toBe("Resource ROOM-A is open 08:00–18:00 on Tuesdays.");
  });

  it("lets a booking fill the whole opening hours", () => {
    expect(check(range(Tuesday, "08:00", "18:00")).isFree).toBe(true);
  });

  it("names the booking an overlap overlaps", () => {
    const clash = check(range(Tuesday, "09:30", "10:30"), 1, slot(7, Tuesday, "09:00", "10:00"), slot(8, Tuesday, "10:30", "11:30"));
    expect(clash.problem).toBe("Conflict");
    expect(clash.code).toBe("booking_conflict");
    expect(clash.conflicts.map((c) => c.bookingId)).toEqual([7, 8]);
    expect(clash.conflictingBookingIds).toEqual([7, 8]);
    expect(clash.message).toBe("The time overlaps booking 7 (2026-03-17 09:00–10:00).");
  });

  it("says when only the buffer is in the way", () => {
    expect(check(range(Tuesday, "10:00", "11:00"), 1, slot(7, Tuesday, "09:00", "10:00")).message).toBe(
      "The time is within the 15-minute buffer kept around booking 7 (2026-03-17 09:00–10:00).",
    );
  });

  it("names a clash with an occurrence of the same series as such", () => {
    const clash = check(range(Tuesday, "09:30", "10:00"), 1, slot(0, Tuesday, "09:00", "10:00"));
    expect(clash.message).toBe("The time overlaps another occurrence of the series (2026-03-17 09:00–10:00).");
    expect(clash.conflictingBookingIds).toEqual([]);
  });

  it("checks the rules before the clashes", () => {
    const crowded = check(range(Tuesday, "09:00", "10:00"), 20, slot(7, Tuesday, "09:00", "10:00"));
    expect(crowded.problem).toBe("OverCapacity");
    expect(crowded.conflicts).toEqual([]);
  });

  it("throws for broken rules but leaves clashes to the caller", () => {
    const closed = check(range(Saturday, "09:00", "10:00"));
    const clash = check(range(Tuesday, "09:00", "10:00"), 1, slot(7, Tuesday, "09:00", "10:00"));
    expect(codeOf(() => SlotChecker.ensureNoRuleBroken(closed))).toBe("closed");
    expect(() => SlotChecker.ensureNoRuleBroken(clash)).not.toThrow();
    expect(() => SlotChecker.ensureNoRuleBroken(check(range(Tuesday, "11:00", "12:00")))).not.toThrow();
  });
});

describe("ConflictRejection", () => {
  it("records the request and the bookings in the way", () => {
    const clash = SlotChecker.check(
      room(),
      range(Tuesday, "09:30", "11:00"),
      1,
      [slot(4, Tuesday, "09:00", "10:00"), slot(2, Tuesday, "10:30", "12:00"), slot(0, Tuesday, "10:00", "10:30")],
      Now,
    );
    const rejection = ConflictRejection.create(1, clash, " Budget review ", "user3", Stamp);
    expect(rejection.start).toBe(at(Tuesday, "09:30"));
    expect(rejection.end).toBe(at(Tuesday, "11:00"));
    expect(rejection.date).toBe(Tuesday);
    expect(rejection.title).toBe("Budget review");
    expect(rejection.requestedBy).toBe("user3");
    expect(rejection.conflictingBookingIds).toEqual([2, 4]);
    expect(rejection.message).toBe(clash.message);
    expect(rejection.seriesId).toBeNull();
  });

  it("raises an event with the conflicting bookings", () => {
    const clash = SlotChecker.check(room(), range(Tuesday, "09:30", "10:30"), 1, [slot(4, Tuesday, "09:00", "10:00")], Now);
    const rejection = ConflictRejection.create(1, clash, "Budget review", "user3", Stamp);
    rejection.assignId(9);
    const events = rejection.dequeueEvents() as BookingConflictRejected[];
    expect(events).toHaveLength(1);
    expect(events[0]).toMatchObject({ type: "BookingConflictRejected", rejectionId: 9, resourceId: 1, requestedBy: "user3", conflictingBookingIds: [4] });
  });

  it("records only a clash as a conflict", () => {
    const closed = SlotChecker.check(room(), range(Saturday, "09:00", "10:00"), 1, [], Now);
    expect(() => ConflictRejection.create(1, closed, "Weekend", "user3", Stamp)).toThrow(RangeError);
  });
});

describe("Resource", () => {
  it("starts active with its week in order", () => {
    const resource = Resource.create(" room-a ", details(), days("09:00", "17:00", "Friday", "Monday"), Stamp);
    expect(resource.code).toBe("ROOM-A");
    expect(resource.isActive).toBe(true);
    expect(resource.openingHours.map((h) => h.day)).toEqual(["Monday", "Friday"]);
    expect(resource.bufferMinutes).toBe(15);
    expect(resource.cancellationCutoffHours).toBe(24);
  });

  it.each([0, 501])("refuses a capacity of %i", (capacity) => {
    expect(codeOf(() => room({ capacity }))).toBe("out_of_range");
  });

  it.each([-5, 125])("refuses a buffer of %i minutes", (buffer) => {
    expect(codeOf(() => room({ buffer }))).toBe("out_of_range");
  });

  it("keeps the buffer to multiples of five minutes", () => {
    expect(codeOf(() => room({ buffer: 12 }))).toBe("invalid_buffer");
  });

  it("allows a cut-off of at most a week", () => {
    expect(codeOf(() => room({ cutoff: 169 }))).toBe("out_of_range");
    expect(room({ cutoff: 168 }).cancellationCutoffHours).toBe(168);
  });

  it("is closed on days without hours", () => {
    const resource = room();
    expect(resource.openOn(Monday)?.toString()).toBe(range(Monday, "08:00", "18:00").toString());
    expect(resource.openOn(Saturday)).toBeNull();
  });

  it("cannot drop its capacity below an upcoming booking", () => {
    const resource = room({ capacity: 8 });
    expect(messageOf(() => resource.update(details({ capacity: 5 }), 6))).toBe(
      "Resource ROOM-A has an upcoming booking for 6 people, so its capacity cannot drop to 5.",
    );
    resource.update(details({ capacity: 6, buffer: 30, name: "Room A" }), 6);
    expect(resource.capacity).toBe(6);
    expect(resource.bufferMinutes).toBe(30);
    expect(resource.name).toBe("Room A");
  });

  it("needs new opening hours to fit every upcoming booking", () => {
    const resource = room();
    const bookings = [range(Tuesday, "17:00", "18:00"), range(Wednesday, "08:00", "09:00")];
    const change = () => resource.setOpeningHours(weekdays("09:00", "17:00"), bookings);
    expect(codeOf(change)).toBe("bookings_outside_new_hours");
    expect(messageOf(change)).toBe("2 upcoming booking(s) would fall outside the new opening hours, the first on 2026-03-17 17:00–18:00.");
    expect(resource.openingHours[0]?.opens).toBe("08:00");
  });

  it("keeps a day open while a booking falls on it", () => {
    const resource = room();
    expect(codeOf(() => resource.setOpeningHours(days("08:00", "18:00", "Monday"), [range(Tuesday, "10:00", "11:00")]))).toBe(
      "bookings_outside_new_hours",
    );
  });

  it("replaces its opening hours when they fit every booking", () => {
    const resource = room();
    resource.setOpeningHours([...weekdays("07:00", "20:00"), ...days("09:00", "13:00", "Saturday")], [range(Tuesday, "17:00", "18:00")]);
    expect(resource.openingHours).toHaveLength(6);
    expect(resource.openOn(Saturday)?.toString()).toBe(range(Saturday, "09:00", "13:00").toString());
  });

  it("cannot be deactivated with upcoming bookings", () => {
    const resource = room();
    expect(messageOf(() => resource.deactivate(2))).toBe("Resource ROOM-A has 2 upcoming booking(s); cancel them before deactivating it.");
    expect(resource.isActive).toBe(true);
  });

  it("can be deactivated and activated once each", () => {
    const resource = room();
    resource.deactivate(0);
    expect(codeOf(() => resource.deactivate(0))).toBe("resource_already_inactive");
    expect(codeOf(() => resource.ensureActive())).toBe("resource_inactive");
    resource.activate();
    expect(codeOf(() => resource.activate())).toBe("resource_already_active");
    expect(() => resource.ensureActive()).not.toThrow();
  });

  it("checks that the attendees fit", () => {
    const resource = room({ capacity: 4 });
    expect(codeOf(() => resource.ensureFits(5))).toBe("over_capacity");
    expect(codeOf(() => resource.ensureFits(0))).toBe("out_of_range");
    expect(() => resource.ensureFits(4)).not.toThrow();
  });
});

describe("ResourceType", () => {
  it("has an upper-case code and a name that can change", () => {
    const type = ResourceType.create("room", " Meeting room ", Stamp);
    expect(type.name).toBe("Meeting room");
    type.rename("Meeting rooms");
    expect(type.code).toBe("ROOM");
    expect(type.name).toBe("Meeting rooms");
    expect(codeOf(() => ResourceType.create("ROOM 1", "Room", Stamp))).toBe("invalid_code");
  });
});
