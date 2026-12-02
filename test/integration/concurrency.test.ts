import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { addMinutes, parseSiteTime } from "../../src/domain/scheduling/site-time.js";
import { at, startApp, Tuesday, Wednesday, type TestApp } from "./support/harness.js";

let t: TestApp;

beforeEach(async () => {
  t = await startApp();
});

afterEach(async () => {
  await t.close();
});

describe("requests at the same time", () => {
  it("book a time only once", async () => {
    const resource = await t.api.resource();
    const responses = await Promise.all(
      Array.from({ length: 8 }, (_, i) => t.api.as(`user${i + 1}`).postBooking(resource.id, Tuesday, "10:00", "11:00")),
    );

    expect(responses.filter((r) => r.status === 201)).toHaveLength(1);
    expect(responses.filter((r) => r.status === 409)).toHaveLength(7);
    expect((await t.api.list(`/api/bookings?resourceId=${resource.id}`)).totalCount).toBe(1);
    expect((await t.api.list(`/api/conflicts?resourceId=${resource.id}`)).totalCount).toBe(7);
  });

  it("are kept apart when they only clash through the buffer", async () => {
    const resource = await t.api.resource({ buffer: 30 });
    const times = [
      ["09:00", "10:00"],
      ["10:15", "11:00"],
      ["11:00", "12:00"],
      ["12:30", "13:00"],
    ] as const;

    const responses = await Promise.all(times.map(([start, end]) => t.api.postBooking(resource.id, Wednesday, start, end)));

    const bookings = (await t.api.list(`/api/bookings?resourceId=${resource.id}`)).items;
    for (let i = 1; i < bookings.length; i++) {
      expect(parseSiteTime(bookings[i].start)).toBeGreaterThanOrEqual(addMinutes(parseSiteTime(bookings[i - 1].end), 30));
    }
    expect(responses.filter((r) => r.status === 201)).toHaveLength(bookings.length);
    expect(bookings.map((b: any) => b.start)).toContain(at(Wednesday, "12:30"));
  });

  it("on different resources do not hold each other up", async () => {
    const resources = await Promise.all(Array.from({ length: 4 }, () => t.api.resource()));
    const responses = await Promise.all(resources.map((r) => t.api.postBooking(r.id, Tuesday, "10:00", "11:00")));
    expect(responses.map((r) => r.status)).toEqual([201, 201, 201, 201]);
  });

  it("let only one of two cancellations of a booking through", async () => {
    const resource = await t.api.resource();
    const booking = await t.api.book(resource.id, Wednesday, "10:00", "11:00");
    const responses = await Promise.all([t.api.cancel(booking.id, "First"), t.api.cancel(booking.id, "Second")]);

    expect(responses.map((r) => r.status).sort()).toEqual([200, 409]);
    expect((await t.api.booking(booking.id)).status).toBe("Cancelled");
  });
});
