import { describe, expect, it } from "vitest";
import type { Booking } from "../../../src/domain/bookings/booking.js";
import { addDays, type DateOnly } from "../../../src/domain/common/dates.js";
import { InvalidStatusTransitionError } from "../../../src/domain/common/errors.js";
import type { Resource } from "../../../src/domain/resources/resource.js";
import type { BookedSlot } from "../../../src/domain/scheduling/conflict-detector.js";
import type { DayOfWeek } from "../../../src/domain/scheduling/site-time.js";
import { BookingSeries } from "../../../src/domain/series/booking-series.js";
import { RecurrenceRule, type Frequency } from "../../../src/domain/series/recurrence-rule.js";
import { SeriesPlanner, type OccurrencePlan } from "../../../src/domain/series/series-planner.js";
import { at, codeOf, days, everyDay, Monday, Now, range, room, Saturday, slot, Stamp, Tuesday, Wednesday, weekdays } from "../support/test-data.js";

function rule(frequency: Frequency, interval: number, first: DateOnly, until: DateOnly, chosen: DayOfWeek[] | null = null): RecurrenceRule {
  return new RecurrenceRule(frequency, interval, first, until, chosen);
}

describe("RecurrenceRule", () => {
  it("falls on every day up to and including the end for a daily series", () => {
    const daily = rule("Daily", 1, Monday, addDays(Monday, 3));
    expect(daily.dates()).toEqual([Monday, Tuesday, Wednesday, addDays(Monday, 3)]);
    expect(daily.days).toEqual([]);
  });

  it("can skip days", () => {
    expect(rule("Daily", 3, Monday, addDays(Monday, 10)).dates()).toEqual([Monday, addDays(Monday, 3), addDays(Monday, 6), addDays(Monday, 9)]);
  });

  it("falls on the weekday of its first date by default for a weekly series", () => {
    const weekly = rule("Weekly", 1, Wednesday, addDays(Wednesday, 21));
    expect(weekly.days).toEqual(["Wednesday"]);
    expect(weekly.dates()).toEqual([Wednesday, addDays(Wednesday, 7), addDays(Wednesday, 14), addDays(Wednesday, 21)]);
  });

  it("can fall on several days of the week", () => {
    const weekly = rule("Weekly", 1, Monday, addDays(Monday, 13), ["Thursday", "Monday"]);
    expect(weekly.days).toEqual(["Monday", "Thursday"]);
    expect(weekly.dates()).toEqual([Monday, addDays(Monday, 3), addDays(Monday, 7), addDays(Monday, 10)]);
  });

  it("leaves out days before the first date in its week", () => {
    expect(rule("Weekly", 1, Wednesday, addDays(Wednesday, 7), ["Monday", "Friday"]).dates()).toEqual([addDays(Monday, 4), addDays(Monday, 7)]);
  });

  it("can run every other week", () => {
    expect(rule("Weekly", 2, Monday, addDays(Monday, 35)).dates()).toEqual([Monday, addDays(Monday, 14), addDays(Monday, 28)]);
  });

  it("puts Sunday last in the week", () => {
    expect(rule("Weekly", 1, Monday, addDays(Monday, 6), ["Sunday", "Monday"]).dates()).toEqual([Monday, addDays(Monday, 6)]);
  });

  it("has one occurrence for a series of one day", () => {
    expect(rule("Daily", 1, Monday, Monday).dates()).toHaveLength(1);
  });

  it("cannot end before it starts", () => {
    expect(codeOf(() => rule("Daily", 1, Tuesday, Monday))).toBe("invalid_series_end");
  });

  it("runs for at most a year", () => {
    expect(codeOf(() => rule("Weekly", 1, Monday, addDays(Monday, 366)))).toBe("series_too_long");
    expect(rule("Weekly", 1, Monday, addDays(Monday, 365)).dates()).toHaveLength(53);
  });

  it.each([0, 13])("refuses an interval of %i", (interval) => {
    expect(codeOf(() => rule("Daily", interval, Monday, Tuesday))).toBe("out_of_range");
  });

  it("takes days of the week only for a weekly series", () => {
    expect(codeOf(() => rule("Daily", 1, Monday, Tuesday, ["Monday"]))).toBe("days_not_allowed");
  });

  it("takes each day of the week once", () => {
    expect(codeOf(() => rule("Weekly", 1, Monday, Tuesday, ["Monday", "Monday"]))).toBe("duplicate_days");
  });

  it("refuses an unknown frequency", () => {
    expect(codeOf(() => rule("Monthly" as Frequency, 1, Monday, Tuesday))).toBe("invalid_frequency");
  });

  it("can be described", () => {
    expect(rule("Daily", 1, Monday, addDays(Monday, 4)).describe()).toBe("Every day from 2026-03-16 to 2026-03-20");
    expect(rule("Daily", 2, Monday, addDays(Monday, 4)).describe()).toBe("Every 2 days from 2026-03-16 to 2026-03-20");
    expect(rule("Weekly", 1, Monday, addDays(Monday, 4)).describe()).toBe("Every week on Monday from 2026-03-16 to 2026-03-20");
    expect(rule("Weekly", 2, Monday, addDays(Monday, 39), ["Friday", "Monday"]).describe()).toBe(
      "Every 2 weeks on Monday, Friday from 2026-03-16 to 2026-04-24",
    );
  });
});

interface PlanOptions {
  start?: string;
  end?: string;
  attendees?: number;
  booked?: BookedSlot[];
  resource?: Resource;
}

function plan(recurrence: RecurrenceRule, { start = "09:00", end = "10:00", attendees = 1, booked = [], resource = room() }: PlanOptions = {}): OccurrencePlan[] {
  return SeriesPlanner.plan(resource, recurrence, start, end, attendees, booked, Now);
}

describe("SeriesPlanner", () => {
  it("plans every free occurrence for booking", () => {
    const plans = plan(rule("Weekly", 1, Tuesday, addDays(Tuesday, 14)));
    expect(plans.map((p) => p.outcome)).toEqual(["Booked", "Booked", "Booked"]);
    expect(plans.map((p) => p.code)).toEqual([null, null, null]);
    expect(plans[1]?.range.toString()).toBe(range(addDays(Tuesday, 7), "09:00", "10:00").toString());
  });

  it("skips days the resource is closed without counting them as problems", () => {
    const plans = plan(rule("Daily", 1, Tuesday, addDays(Tuesday, 6)));
    expect(plans.map((p) => p.outcome)).toEqual(["Booked", "Booked", "Booked", "Booked", "Skipped", "Skipped", "Booked"]);
    expect(plans[4]?.isProblem).toBe(false);
    expect(plans[4]?.code).toBe("closed");
  });

  it("reports a clash for the occurrence it affects", () => {
    const plans = plan(rule("Weekly", 1, Tuesday, addDays(Tuesday, 14)), { booked: [slot(12, addDays(Tuesday, 7), "09:30", "10:30")] });
    expect(plans.map((p) => p.outcome)).toEqual(["Booked", "Conflict", "Booked"]);
    expect(plans[1]?.isProblem).toBe(true);
    expect(plans[1]?.code).toBe("booking_conflict");
    expect(plans[1]?.check.conflictingBookingIds).toEqual([12]);
    expect(plans[1]?.message).toBe("The time overlaps booking 12 (2026-03-24 09:30–10:30).");
  });

  it("makes an occurrence unavailable on a day with shorter hours", () => {
    const resource = room({ hours: [...weekdays(), ...days("09:00", "13:00", "Saturday")] });
    const plans = plan(rule("Weekly", 1, Monday, Saturday, ["Monday", "Saturday"]), { start: "12:00", end: "14:00", resource });
    expect(plans.map((p) => p.outcome)).toEqual(["Booked", "Unavailable"]);
    expect(plans[1]?.code).toBe("outside_opening_hours");
    expect(plans[1]?.message).toBe("Resource ROOM-A is open 09:00–13:00 on Saturdays.");
  });

  it("makes an occurrence today whose time has passed unavailable", () => {
    const plans = plan(rule("Daily", 1, Monday, Tuesday), { start: "08:00", end: "09:00" });
    expect(plans.map((p) => p.outcome)).toEqual(["Unavailable", "Booked"]);
    expect(plans[0]?.code).toBe("in_past");
  });

  it("keeps occurrences of one series from clashing with each other", () => {
    const resource = room({ buffer: 120, hours: everyDay("00:00", "23:45") });
    const plans = plan(rule("Daily", 1, Tuesday, addDays(Tuesday, 3)), { start: "00:00", end: "23:45", resource });
    expect(plans.map((p) => p.outcome)).toEqual(["Booked", "Conflict", "Booked", "Conflict"]);
    expect(plans[1]?.message).toContain("another occurrence of the series");
  });

  it("fails the whole series for rules that are the same every time", () => {
    const weekly = rule("Weekly", 1, Tuesday, addDays(Tuesday, 14));
    expect(codeOf(() => plan(weekly, { attendees: 9 }))).toBe("over_capacity");
    expect(codeOf(() => plan(weekly, { start: "09:10", end: "10:00" }))).toBe("not_on_grid");
    expect(codeOf(() => plan(weekly, { start: "10:00", end: "09:00" }))).toBe("invalid_time_range");
  });

  it("cannot start in the past or end more than a year ahead", () => {
    expect(codeOf(() => plan(rule("Daily", 1, addDays(Monday, -1), Tuesday)))).toBe("in_past");
    expect(codeOf(() => plan(rule("Weekly", 1, Tuesday, addDays(Monday, 366))))).toBe("too_far_ahead");
  });

  it("cannot plan a series on an inactive resource", () => {
    const resource = room();
    resource.deactivate(0);
    expect(codeOf(() => plan(rule("Daily", 1, Tuesday, Wednesday), { resource }))).toBe("resource_inactive");
  });
});

describe("BookingSeries", () => {
  const threeTuesdays = rule("Weekly", 1, Tuesday, addDays(Tuesday, 14));

  interface Created {
    series: BookingSeries;
    bookings: Booking[];
  }

  function create({ recurrence = threeTuesdays, booked = [] as BookedSlot[], cutoff = 24, start = "09:00", end = "10:00", id = 1 } = {}): Created {
    const resource = room({ cutoff });
    const plans = SeriesPlanner.plan(resource, recurrence, start, end, 2, booked, Now);
    const series = BookingSeries.create(resource, recurrence, start, end, { title: "Stand-up", attendees: 2, notes: null }, plans, "user1", Stamp);
    series.assignId(id);
    const bookings = series.bookOccurrences(resource, plans, Stamp);
    bookings.forEach((b, i) => b.assignId(i + 1));
    return { series, bookings };
  }

  it("books each free occurrence", () => {
    const { series, bookings } = create({ booked: [slot(9, addDays(Tuesday, 7), "09:00", "10:00")] });
    expect(series.status).toBe("Active");
    expect(bookings.map((b) => b.date)).toEqual([Tuesday, addDays(Tuesday, 14)]);
    expect(bookings.every((b) => b.occurrenceDate === b.date && b.seriesId === 1 && b.title === "Stand-up")).toBe(true);
    expect(series.countOf("Booked")).toBe(2);
    expect(series.countOf("Conflict")).toBe(1);
  });

  it("keeps the outcome of every occurrence", () => {
    const { series } = create({ booked: [slot(9, addDays(Tuesday, 7), "09:00", "10:00")] });
    expect(series.occurrences).toHaveLength(3);
    expect(series.occurrences[1]).toEqual({
      date: addDays(Tuesday, 7),
      outcome: "Conflict",
      code: "booking_conflict",
      message: "The time overlaps booking 9 (2026-03-24 09:00–10:00).",
    });
    expect(series.occurrences[0]?.code).toBeNull();
  });

  it("keeps its rule", () => {
    const recurrence = rule("Weekly", 2, Monday, addDays(Monday, 28), ["Wednesday", "Monday"]);
    const { series } = create({ recurrence, start: "10:00", end: "11:00" });
    expect(series.rule.frequency).toBe("Weekly");
    expect(series.rule.interval).toBe(2);
    expect(series.rule.days).toEqual(["Monday", "Wednesday"]);
    expect(series.rule.describe()).toBe(recurrence.describe());
    expect(series.rangeOn(Wednesday).toString()).toBe(range(Wednesday, "10:00", "11:00").toString());
  });

  it("is not created when nothing is free", () => {
    const booked = threeTuesdays.dates().map((d, i) => slot(i + 1, d, "08:00", "12:00"));
    expect(codeOf(() => create({ booked }))).toBe("no_free_occurrences");
  });

  it("books its occurrences only once it has been saved", () => {
    const resource = room();
    const plans = SeriesPlanner.plan(resource, threeTuesdays, "09:00", "10:00", 2, [], Now);
    const series = BookingSeries.create(resource, threeTuesdays, "09:00", "10:00", { title: "Stand-up", attendees: 2, notes: null }, plans, "user1", Stamp);
    expect(() => series.bookOccurrences(resource, plans, Stamp)).toThrow("Save the series before booking its occurrences.");
  });

  it("cancels the bookings that are still open to change", () => {
    const { series, bookings } = create({ cutoff: 24 });
    const result = series.cancel(bookings, "user2", "No longer needed", at(addDays(Tuesday, 6), "08:00"), Stamp);
    expect(series.status).toBe("Cancelled");
    expect(series.cancelledBy).toBe("user2");
    expect(series.cancellationReason).toBe("No longer needed");
    expect(result.cancelled).toEqual([bookings[1], bookings[2]]);
    expect(result.kept).toEqual([]);
    expect(bookings[0]?.status).toBe("Confirmed");
    expect(result.cancelled.every((b) => b.cancellationReason === "No longer needed")).toBe(true);
  });

  it("keeps and reports bookings past their cut-off", () => {
    const { series, bookings } = create({ cutoff: 24 });
    const result = series.cancel(bookings, "user2", null, at(addDays(Tuesday, 7), "07:00"), Stamp);
    expect(result.kept).toEqual([bookings[1]]);
    expect(result.cancelled).toEqual([bookings[2]]);
    expect(bookings[2]?.cancellationReason).toBe("Series cancelled");
    expect(bookings[1]?.status).toBe("Confirmed");
  });

  it("leaves alone bookings that already ended or were cancelled", () => {
    const { series, bookings } = create({ cutoff: 0 });
    bookings[2]?.cancel("user1", null, Now, Stamp);
    const result = series.cancel(bookings, "user2", null, at(Tuesday, "11:00"), Stamp);
    expect(result.cancelled).toEqual([bookings[1]]);
    expect(result.kept).toEqual([]);
    expect(bookings[0]?.status).toBe("Confirmed");
  });

  it("can be cancelled only once", () => {
    const { series, bookings } = create();
    series.cancel(bookings, "user2", null, Now, Stamp);
    expect(() => series.cancel(bookings, "user2", null, Now, Stamp)).toThrow(InvalidStatusTransitionError);
    expect(series.allowedTransitions).toEqual([]);
  });

  it("does not touch bookings of other series", () => {
    const { series } = create({ id: 5 });
    const { bookings: others } = create({ id: 6 });
    const result = series.cancel(others, "user2", null, Now, Stamp);
    expect(result.cancelled).toEqual([]);
    expect(others.every((b) => b.status === "Confirmed")).toBe(true);
  });
});
