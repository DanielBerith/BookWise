import { describe, expect, it } from "vitest";
import { CancellationPolicy } from "../../../src/domain/bookings/cancellation-policy.js";
import { addDays } from "../../../src/domain/common/dates.js";
import { AvailabilityCalculator, type ResourceAvailability } from "../../../src/domain/scheduling/availability-calculator.js";
import { ConflictDetector } from "../../../src/domain/scheduling/conflict-detector.js";
import { FreeSlotFinder } from "../../../src/domain/scheduling/free-slot-finder.js";
import type { TimeRange } from "../../../src/domain/scheduling/time-range.js";
import { at, codeOf, messageOf, Monday, Now, range, room, Saturday, slot, Tuesday, Wednesday } from "../support/test-data.js";

function shown(ranges: readonly TimeRange[]): string[] {
  return ranges.map((r) => r.toString());
}

describe("ConflictDetector", () => {
  const morning = slot(1, Monday, "09:00", "10:00");

  it("lets a booking start once the buffer has passed", () => {
    expect(ConflictDetector.conflicts(range(Monday, "10:15", "11:00"), [morning], 15)).toEqual([]);
    expect(ConflictDetector.conflicts(range(Monday, "08:00", "08:45"), [morning], 15)).toEqual([]);
  });

  it("finds a booking inside the buffer after another", () => {
    expect(ConflictDetector.conflicts(range(Monday, "10:00", "11:00"), [morning], 15)).toEqual([morning]);
  });

  it("finds a booking whose own buffer would reach into another", () => {
    expect(ConflictDetector.conflicts(range(Monday, "08:00", "09:00"), [morning], 15)).toEqual([morning]);
  });

  it("allows bookings back to back without a buffer", () => {
    expect(ConflictDetector.conflicts(range(Monday, "10:00", "11:00"), [morning], 0)).toEqual([]);
    expect(ConflictDetector.conflicts(range(Monday, "08:00", "09:00"), [morning], 0)).toEqual([]);
  });

  it("always finds overlapping bookings", () => {
    expect(ConflictDetector.conflicts(range(Monday, "09:30", "09:45"), [morning], 0)).toEqual([morning]);
  });

  it("reports every clash in time order", () => {
    const later = slot(3, Monday, "11:00", "12:00");
    const earlier = slot(2, Monday, "08:00", "08:30");
    const conflicts = ConflictDetector.conflicts(range(Monday, "08:15", "11:30"), [later, morning, earlier], 0);
    expect(conflicts.map((c) => c.bookingId)).toEqual([2, 1, 3]);
  });

  it("ignores bookings on other days", () => {
    expect(ConflictDetector.conflicts(range(Tuesday, "09:00", "10:00"), [morning], 30)).toEqual([]);
  });

  it("lets a buffer reach across midnight", () => {
    const late = slot(4, Monday, "23:00", "23:45");
    expect(ConflictDetector.conflicts(range(Tuesday, "00:00", "01:00"), [late], 30)).toEqual([late]);
    expect(ConflictDetector.conflicts(range(Tuesday, "00:15", "01:00"), [late], 30)).toEqual([]);
  });
});

describe("FreeSlotFinder", () => {
  const open = range(Tuesday, "08:00", "18:00");

  it("offers an empty day from opening to closing", () => {
    expect(shown(FreeSlotFinder.freeWindows(open, [], 15, 60, Now))).toEqual(shown([open]));
  });

  it("splits the day around bookings and their buffer", () => {
    const windows = FreeSlotFinder.freeWindows(open, [range(Tuesday, "10:00", "11:00")], 15, 30, Now);
    expect(shown(windows)).toEqual(shown([range(Tuesday, "08:00", "09:45"), range(Tuesday, "11:15", "18:00")]));
  });

  it("rounds the windows inwards when the buffer is off the grid", () => {
    const windows = FreeSlotFinder.freeWindows(open, [range(Tuesday, "10:00", "11:00")], 10, 30, Now);
    expect(shown(windows)).toEqual(shown([range(Tuesday, "08:00", "09:45"), range(Tuesday, "11:15", "18:00")]));
  });

  it("leaves out gaps shorter than the duration", () => {
    const booked = [range(Tuesday, "09:00", "10:00"), range(Tuesday, "10:45", "12:00")];
    const windows = FreeSlotFinder.freeWindows(open, booked, 0, 60, Now);
    expect(shown(windows)).toEqual(shown([range(Tuesday, "08:00", "09:00"), range(Tuesday, "12:00", "18:00")]));
  });

  it("keeps a gap exactly as long as the duration", () => {
    const booked = [range(Tuesday, "09:00", "10:00"), range(Tuesday, "11:00", "12:00")];
    expect(shown(FreeSlotFinder.freeWindows(open, booked, 0, 60, Now))).toContain(range(Tuesday, "10:00", "11:00").toString());
  });

  it("offers nothing before the current time", () => {
    const windows = FreeSlotFinder.freeWindows(range(Monday, "08:00", "18:00"), [], 0, 60, at(Monday, "09:05"));
    expect(shown(windows)).toEqual(shown([range(Monday, "09:15", "18:00")]));
  });

  it("has no windows on a day that has passed", () => {
    expect(FreeSlotFinder.freeWindows(range(addDays(Monday, -7), "08:00", "18:00"), [], 0, 15, Now)).toEqual([]);
  });

  it("counts the buffer of a booking that ends at opening time", () => {
    const windows = FreeSlotFinder.freeWindows(open, [range(Tuesday, "07:00", "08:00")], 30, 60, Now);
    expect(windows[0]?.start).toBe(at(Tuesday, "08:30"));
  });

  it("leaves nothing when a booking fills the day", () => {
    expect(FreeSlotFinder.freeWindows(open, [range(Tuesday, "08:00", "18:00")], 0, 15, Now)).toEqual([]);
  });

  it("ignores bookings outside the open period", () => {
    expect(shown(FreeSlotFinder.freeWindows(open, [range(Wednesday, "09:00", "10:00")], 15, 60, Now))).toEqual(shown([open]));
  });

  it("merges overlapping and touching ranges in order", () => {
    const merged = FreeSlotFinder.merge([
      range(Tuesday, "13:00", "14:00"),
      range(Tuesday, "09:00", "10:00"),
      range(Tuesday, "09:30", "11:00"),
      range(Tuesday, "11:00", "11:30"),
    ]);
    expect(shown(merged)).toEqual(shown([range(Tuesday, "09:00", "11:30"), range(Tuesday, "13:00", "14:00")]));
  });

  it("absorbs a range inside another", () => {
    const merged = FreeSlotFinder.merge([range(Tuesday, "09:00", "12:00"), range(Tuesday, "10:00", "11:00")]);
    expect(shown(merged)).toEqual(shown([range(Tuesday, "09:00", "12:00")]));
  });
});

describe("AvailabilityCalculator", () => {
  function available(found: ResourceAvailability | null): ResourceAvailability {
    expect(found).not.toBeNull();
    return found as ResourceAvailability;
  }

  it("offers the opening hours on a free day", () => {
    const availability = available(AvailabilityCalculator.for(room(), Tuesday, [], 60, 1, Now));
    expect(availability.open.toString()).toBe(range(Tuesday, "08:00", "18:00").toString());
    expect(shown(availability.windows)).toEqual(shown([range(Tuesday, "08:00", "18:00")]));
    expect(availability.firstStart).toBe(at(Tuesday, "08:00"));
  });

  it("can be narrowed to part of the day", () => {
    const availability = available(AvailabilityCalculator.for(room(), Tuesday, [range(Tuesday, "13:00", "14:00")], 60, 1, Now, "12:00", "16:00"));
    expect(shown(availability.windows)).toEqual(shown([range(Tuesday, "14:15", "16:00")]));
  });

  it("keeps to the opening hours when narrowed beyond them", () => {
    const availability = available(AvailabilityCalculator.for(room(), Tuesday, [], 60, 1, Now, "06:00", "20:00"));
    expect(shown(availability.windows)).toEqual(shown([range(Tuesday, "08:00", "18:00")]));
  });

  it("offers nothing when the resource cannot take the booking", () => {
    const inactive = room();
    inactive.deactivate(0);
    expect(AvailabilityCalculator.for(room(), Saturday, [], 60, 1, Now)).toBeNull();
    expect(AvailabilityCalculator.for(inactive, Tuesday, [], 60, 1, Now)).toBeNull();
    expect(AvailabilityCalculator.for(room({ capacity: 4 }), Tuesday, [], 60, 5, Now)).toBeNull();
    expect(AvailabilityCalculator.for(room(), addDays(Monday, 400), [], 60, 1, Now)).toBeNull();
    expect(AvailabilityCalculator.for(room(), Tuesday, [], 60, 1, Now, "19:00", "20:00")).toBeNull();
    expect(AvailabilityCalculator.for(room(), Tuesday, [range(Tuesday, "08:00", "18:00")], 60, 1, Now)).toBeNull();
  });

  it("ranks resources by first start, then smallest capacity, then code", () => {
    const late = available(AvailabilityCalculator.for(room({ code: "ROOM-A" }), Tuesday, [range(Tuesday, "08:00", "09:00")], 60, 1, Now));
    const bigEarly = available(AvailabilityCalculator.for(room({ capacity: 20, code: "ROOM-B" }), Tuesday, [], 60, 1, Now));
    const smallEarly = available(AvailabilityCalculator.for(room({ capacity: 4, code: "ROOM-D" }), Tuesday, [], 60, 1, Now));
    const smallEarlyToo = available(AvailabilityCalculator.for(room({ capacity: 4, code: "ROOM-C" }), Tuesday, [], 60, 1, Now));
    const ranked = AvailabilityCalculator.rank([late, bigEarly, smallEarly, smallEarlyToo]);
    expect(ranked.map((r) => r.resource.code)).toEqual(["ROOM-C", "ROOM-D", "ROOM-B", "ROOM-A"]);
  });

  it("starts the first slot at the first free start", () => {
    const availability = available(AvailabilityCalculator.for(room(), Monday, [], 90, 1, at(Monday, "09:20")));
    expect(AvailabilityCalculator.firstSlot(availability, 90).toString()).toBe(range(Monday, "09:30", "11:00").toString());
  });
});

describe("CancellationPolicy", () => {
  const start = at(Tuesday, "10:00");

  it("puts the deadline the cut-off before the start", () => {
    expect(CancellationPolicy.deadline(start, 24)).toBe(at(Monday, "10:00"));
    expect(CancellationPolicy.deadline(start, 2)).toBe(at(Tuesday, "08:00"));
    expect(CancellationPolicy.deadline(start, 0)).toBe(start);
  });

  it("allows changes up to and including the deadline", () => {
    expect(CancellationPolicy.canChange(start, 24, at(Monday, "09:59"))).toBe(true);
    expect(CancellationPolicy.canChange(start, 24, at(Monday, "10:00"))).toBe(true);
    expect(CancellationPolicy.canChange(start, 24, at(Monday, "10:00") + 1000)).toBe(false);
  });

  it("allows changes until the start without a cut-off", () => {
    expect(CancellationPolicy.canChange(start, 0, start)).toBe(true);
    expect(CancellationPolicy.canChange(start, 0, start + 60_000)).toBe(false);
  });

  it("names the deadline that was missed", () => {
    const missed = () => CancellationPolicy.ensureCanChange(start, 48, Now);
    expect(codeOf(missed)).toBe("cancellation_cutoff_passed");
    expect(messageOf(missed)).toBe(
      "This booking could be cancelled or changed until 48 hour(s) before it starts; the deadline was 2026-03-15 10:00.",
    );
  });

  it("says so when the start was missed without a cut-off", () => {
    expect(messageOf(() => CancellationPolicy.ensureCanChange(at(Monday, "08:00"), 0, Now))).toBe(
      "This booking could be cancelled or changed until it starts; the deadline was 2026-03-16 08:00.",
    );
  });
});
