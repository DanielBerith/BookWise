import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { addMinutes, parseSiteTime } from "../../src/domain/scheduling/site-time.js";
import { at, Monday, startApp, Tuesday, type TestApp } from "./support/harness.js";

let t: TestApp;
let bookings: any[];
let conflicts: any[];
let series: any[];

beforeAll(async () => {
  t = await startApp({ seed: true });
  bookings = (await t.api.list("/api/bookings?pageSize=100")).items;
  conflicts = (await t.api.list("/api/conflicts?pageSize=100")).items;
  series = (await t.api.list("/api/series?pageSize=100")).items;
});

afterAll(async () => {
  await t.close();
});

function only<T>(items: T[], match: (item: T) => boolean): T {
  const found = items.filter(match);
  expect(found).toHaveLength(1);
  return found[0] as T;
}

describe("the sample data", () => {
  it("has three types, a free resource and an inactive one", async () => {
    const types = (await t.api.list("/api/resource-types")).items;
    const resources = (await t.api.list("/api/resources?pageSize=100")).items;

    expect(types.map((r: any) => [r.code, r.resourceCount])).toEqual([
      ["DESK", 2],
      ["ROOM", 4],
      ["VEHICLE", 1],
    ]);
    expect(resources).toHaveLength(7);
    expect(only(resources, (r: any) => r.code === "ROOM-OLD").isActive).toBe(false);
    const freeDesk = only(resources, (r: any) => r.code === "DESK-2");
    expect(bookings.some((b) => b.resourceId === freeDesk.id)).toBe(false);
  });

  it("has bookings back to back with the buffer between them", () => {
    const planning = only(bookings, (b) => b.title === "Weekly planning");
    const call = only(bookings, (b) => b.title === "Supplier call");
    expect(call.resourceId).toBe(planning.resourceId);
    expect(parseSiteTime(call.start)).toBe(addMinutes(parseSiteTime(planning.end), 15));
  });

  it("has requests turned down for an overlap and for the buffer", () => {
    const single = conflicts.filter((c) => c.title === "Budget review").sort((a, b) => a.start.localeCompare(b.start));
    expect(conflicts).toHaveLength(8);
    expect(single).toHaveLength(2);
    expect(single[0].message).toMatch(/^The time overlaps/);
    expect(single[1].message).toMatch(/^The time is within the 15-minute buffer/);
  });

  it("has past, cancelled, moved and locked bookings", () => {
    expect(only(bookings, (b) => b.title === "Project kick-off").end < at(Monday, "09:00")).toBe(true);
    const interview = only(bookings, (b) => b.title === "Interview");
    expect([interview.status, interview.cancellationReason]).toEqual(["Cancelled", "Candidate withdrew"]);
    expect(only(bookings, (b) => b.title === "One-to-one").start).toBe(at(Tuesday, "15:00"));
    const delivery = only(bookings, (b) => b.title === "Delivery run");
    expect(delivery.canChange).toBe(false);
    expect(delivery.resourceCode).toBe("VAN-1");
  });

  it("has series with clashes, skipped days and unavailable days", () => {
    const standUp = only(series, (s) => s.title === "Team stand-up");
    expect([standUp.booked, standUp.conflicts]).toEqual([7, 1]);
    const desk = only(series, (s) => s.title === "Desk days");
    expect([desk.frequency, desk.booked, desk.conflicts, desk.skipped]).toEqual(["Daily", 9, 1, 2]);
    const training = only(series, (s) => s.title === "Training block");
    expect([training.booked, training.unavailable]).toEqual([4, 4]);
    const retrospective = only(series, (s) => s.title === "Retrospective");
    expect(retrospective.status).toBe("Cancelled");
    expect(retrospective.occurrences.every((o: any) => o.bookingStatus === "Cancelled")).toBe(true);
  });

  it("has an all-or-nothing series that was turned down", () => {
    const coaching = conflicts.filter((c) => c.title === "Coaching");
    expect(coaching).toHaveLength(4);
    expect(coaching.every((c) => c.seriesId === null)).toBe(true);
    expect(series.some((s) => s.title === "Coaching")).toBe(false);
  });

  it("raised events for what it booked", () => {
    expect(t.events.received("BookingCreated").length).toBeGreaterThanOrEqual(30);
    expect(t.events.received("BookingConflictRejected")).toHaveLength(8);
  });
});
