import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { addDays } from "../../src/domain/common/dates.js";
import type { BookingCancelled, BookingConflictRejected, BookingCreated } from "../../src/domain/bookings/booking-events.js";
import { created, fieldErrors, ok, problem } from "./support/client.js";
import { at, startApp, Tuesday, Wednesday, type BookApi, type TestApp } from "./support/harness.js";

let t: TestApp;
let api: BookApi;

beforeEach(async () => {
  t = await startApp();
  api = t.api;
});

afterEach(async () => {
  await t.close();
});

describe("making a booking", () => {
  it("confirms it with its cancellation deadline", async () => {
    const resource = await api.resource({ cutoff: 24 });
    const response = await api.postBooking(resource.id, Wednesday, "10:00", "11:30", 5, "Quarterly review");
    const booking = created(response);

    expect(response.location).toBe(`/api/bookings/${booking.id}`);
    expect(booking).toMatchObject({
      status: "Confirmed",
      resourceCode: resource.code,
      date: Wednesday,
      start: at(Wednesday, "10:00"),
      end: at(Wednesday, "11:30"),
      title: "Quarterly review",
      attendees: 5,
      bookedBy: "user1",
      cancellationCutoffHours: 24,
      cancellationDeadline: at(Tuesday, "10:00"),
      canChange: true,
      allowedTransitions: ["Cancelled"],
      seriesId: null,
    });
  });

  it("raises an event", async () => {
    const resource = await api.resource();
    const booking = await api.book(resource.id, Wednesday, "10:00", "11:00");
    const raised = t.events.received<BookingCreated>("BookingCreated").filter((e) => e.bookingId === booking.id);
    expect(raised).toHaveLength(1);
    expect(raised[0]).toMatchObject({ resourceId: resource.id, start: at(Wednesday, "10:00"), seriesId: null, bookedBy: "user1" });
  });

  it("lets the next booking start once the buffer has passed", async () => {
    const resource = await api.resource({ buffer: 15 });
    await api.book(resource.id, Tuesday, "09:00", "10:00");
    created(await api.postBooking(resource.id, Tuesday, "10:15", "11:00"));
    created(await api.postBooking(resource.id, Tuesday, "08:00", "08:45"));
  });

  it("turns down and records a booking inside the buffer", async () => {
    const resource = await api.resource({ buffer: 15 });
    const first = await api.book(resource.id, Tuesday, "09:00", "10:00");

    const body = problem(await api.as("user2").postBooking(resource.id, Tuesday, "10:00", "11:00", undefined, "Too close"), 409);

    expect(body.title).toBe("The time clashes with other bookings.");
    expect(body.code).toBe("booking_conflict");
    expect(body.detail).toBe(`The time is within the 15-minute buffer kept around booking ${first.id} (2026-03-17 09:00–10:00).`);
    expect(body.conflicts).toEqual([{ bookingId: first.id, start: at(Tuesday, "09:00"), end: at(Tuesday, "10:00") }]);

    const rejection = ok(await t.client.get(`/api/conflicts/${body.rejectionId}`));
    expect(rejection).toMatchObject({
      title: "Too close",
      requestedBy: "user2",
      conflictingBookingIds: [first.id],
      start: at(Tuesday, "10:00"),
      resourceCode: resource.code,
      seriesId: null,
    });
  });

  it("raises an event for a turned-down request and none for a booking", async () => {
    const resource = await api.resource();
    const first = await api.book(resource.id, Tuesday, "09:00", "10:00");

    const body = problem(await api.postBooking(resource.id, Tuesday, "09:30", "10:30"), 409);

    const rejected = t.events.received<BookingConflictRejected>("BookingConflictRejected").filter((e) => e.rejectionId === body.rejectionId);
    expect(rejected).toHaveLength(1);
    expect(rejected[0]).toMatchObject({ conflictingBookingIds: [first.id], start: at(Tuesday, "09:30") });
    expect(t.events.received<BookingCreated>("BookingCreated").some((e) => e.start === at(Tuesday, "09:30"))).toBe(false);
  });

  it("lists every booking an overlap is in the way of", async () => {
    const resource = await api.resource({ buffer: 0 });
    const first = await api.book(resource.id, Tuesday, "09:00", "10:00");
    const second = await api.book(resource.id, Tuesday, "11:00", "12:00");

    const body = problem(await api.postBooking(resource.id, Tuesday, "09:30", "11:30"), 409);

    expect(body.detail).toBe(`The time overlaps booking ${first.id} (2026-03-17 09:00–10:00).`);
    expect(body.conflicts.map((c: any) => c.bookingId)).toEqual([first.id, second.id]);
  });

  it.each([
    ["2026-03-21", "09:00", "10:00", 1, "closed"],
    ["2026-03-17", "07:30", "09:00", 1, "outside_opening_hours"],
    ["2026-03-17", "09:00", "10:00", 9, "over_capacity"],
    ["2026-03-16", "08:00", "09:00", 1, "in_past"],
    ["2027-03-17", "09:00", "10:00", 1, "too_far_ahead"],
  ])("reports a broken rule on %s %s–%s for %i with code %s and records nothing", async (date, start, end, attendees, code) => {
    const resource = await api.resource({ capacity: 8 });
    expect(problem(await api.postBooking(resource.id, date, start, end, attendees), 422).code).toBe(code);
    expect((await api.list(`/api/conflicts?resourceId=${resource.id}`)).items).toEqual([]);
  });

  it("treats times off the quarter hour as invalid input", async () => {
    const resource = await api.resource();
    const body = problem(await api.postBooking(resource.id, Tuesday, "09:05", "10:00"), 400);
    expect(fieldErrors(body, "startTime")).toEqual(["Must be on a quarter of an hour (:00, :15, :30 or :45)."]);
  });

  it("does not find an unknown resource", async () => {
    expect(problem(await api.postBooking(99_999, Tuesday, "09:00", "10:00"), 404).detail).toBe("Resource 99999 was not found.");
  });
});

describe("cancelling a booking", () => {
  it("frees the time and raises an event", async () => {
    const resource = await api.resource();
    const booking = await api.book(resource.id, Wednesday, "10:00", "11:00");

    const cancelled = ok(await api.as("user2").cancel(booking.id, "Plans changed"));
    created(await api.postBooking(resource.id, Wednesday, "10:00", "11:00"));

    expect(cancelled).toMatchObject({ status: "Cancelled", cancelledBy: "user2", cancellationReason: "Plans changed", canChange: false, allowedTransitions: [] });
    expect(cancelled.cancelledAt).toBe("2026-03-16T09:00:00.000Z");
    const raised = t.events.received<BookingCancelled>("BookingCancelled").filter((e) => e.bookingId === booking.id);
    expect(raised).toHaveLength(1);
    expect(raised[0]?.reason).toBe("Plans changed");
  });

  it("takes an optional reason", async () => {
    const resource = await api.resource();
    const booking = await api.book(resource.id, Wednesday, "10:00", "11:00");
    expect(ok(await api.cancel(booking.id)).cancellationReason).toBeNull();
  });

  it("cannot happen twice", async () => {
    const resource = await api.resource();
    const booking = await api.book(resource.id, Wednesday, "10:00", "11:00");
    ok(await api.cancel(booking.id));

    const body = problem(await api.cancel(booking.id), 409);
    expect(body.code).toBe("invalid_status_transition");
    expect(body.detail).toBe("Booking cannot move from Cancelled to Cancelled.");
  });

  it("cannot happen after the cut-off", async () => {
    const resource = await api.resource({ cutoff: 24 });
    const booking = await api.book(resource.id, Tuesday, "08:00", "09:00");

    const body = problem(await api.cancel(booking.id), 422);

    expect(booking.canChange).toBe(false);
    expect(booking.allowedTransitions).toEqual([]);
    expect(body.code).toBe("cancellation_cutoff_passed");
    expect(body.detail).toBe("This booking could be cancelled or changed until 24 hour(s) before it starts; the deadline was 2026-03-16 08:00.");
    expect((await api.booking(booking.id)).status).toBe("Confirmed");
  });

  it("can no longer happen once the clock passes the deadline", async () => {
    const resource = await api.resource({ cutoff: 24 });
    const booking = await api.book(resource.id, Wednesday, "10:00", "11:00");
    t.clock.set(new Date("2026-03-17T10:00:01Z"));
    expect((await api.booking(booking.id)).canChange).toBe(false);
    expect(problem(await api.cancel(booking.id), 422).code).toBe("cancellation_cutoff_passed");
  });
});

describe("changing a booking", () => {
  it("moves it to a free time and frees the old one", async () => {
    const resource = await api.resource();
    const booking = await api.book(resource.id, Wednesday, "10:00", "11:00");

    const moved = ok(await api.putBooking(booking.id, Wednesday, "14:00", "15:30", 4, "Moved"));
    created(await api.postBooking(resource.id, Wednesday, "10:00", "11:00"));

    expect(moved).toMatchObject({ start: at(Wednesday, "14:00"), end: at(Wednesday, "15:30"), title: "Moved", attendees: 4 });
  });

  it("lets a booking grow into its own time", async () => {
    const resource = await api.resource({ buffer: 30 });
    const booking = await api.book(resource.id, Wednesday, "10:00", "11:00");
    ok(await api.putBooking(booking.id, Wednesday, "09:30", "11:30"));
  });

  it("keeps the attendees when none are given", async () => {
    const resource = await api.resource();
    const booking = await api.book(resource.id, Wednesday, "10:00", "11:00", 5);
    expect(ok(await api.putBooking(booking.id, Wednesday, "10:00", "11:00", undefined, "Renamed")).attendees).toBe(5);
  });

  it("turns down and records a move into another booking", async () => {
    const resource = await api.resource();
    const other = await api.book(resource.id, Wednesday, "14:00", "15:00");
    const booking = await api.book(resource.id, Wednesday, "10:00", "11:00");

    const body = problem(await api.putBooking(booking.id, Wednesday, "14:30", "15:30", undefined, "Clashing move"), 409);

    expect(body.conflicts.map((c: any) => c.bookingId)).toEqual([other.id]);
    expect((await api.booking(booking.id)).start).toBe(at(Wednesday, "10:00"));
    expect((await api.list(`/api/conflicts?resourceId=${resource.id}`)).items.map((r: any) => r.title)).toContain("Clashing move");
  });

  it("cannot happen after the cut-off", async () => {
    const resource = await api.resource({ cutoff: 24 });
    const booking = await api.book(resource.id, Tuesday, "08:00", "09:00");
    expect(problem(await api.putBooking(booking.id, Wednesday, "10:00", "11:00"), 422).code).toBe("cancellation_cutoff_passed");
  });

  it("cannot happen once cancelled", async () => {
    const resource = await api.resource();
    const booking = await api.book(resource.id, Wednesday, "10:00", "11:00");
    ok(await api.cancel(booking.id));
    expect(problem(await api.putBooking(booking.id, Wednesday, "12:00", "13:00"), 422).code).toBe("booking_not_confirmed");
  });
});

describe("listing", () => {
  it("filters and pages bookings", async () => {
    const type = await api.type();
    const resource = await api.resourceOf(type.id);
    const other = await api.resourceOf(type.id);
    const early = await api.book(resource.id, Tuesday, "09:00", "10:00", undefined, "Design review");
    const late = await api.as("user2").book(resource.id, addDays(Wednesday, 1), "09:00", "10:00");
    const cancelled = await api.book(resource.id, Wednesday, "09:00", "10:00");
    const elsewhere = await api.book(other.id, Wednesday, "09:00", "10:00");
    ok(await api.cancel(cancelled.id));
    const ids = async (url: string) => (await api.list(url)).items.map((b: any) => b.id);

    expect(await ids(`/api/bookings?resourceId=${resource.id}`)).toEqual([early.id, cancelled.id, late.id]);
    expect(await ids(`/api/bookings?resourceTypeId=${type.id}&status=Confirmed`)).toEqual([early.id, elsewhere.id, late.id]);
    expect(await ids(`/api/bookings?resourceId=${resource.id}&bookedBy=USER2`)).toEqual([late.id]);
    expect((await ids(`/api/bookings?resourceTypeId=${type.id}&from=2026-03-18&to=2026-03-18`)).sort()).toEqual([cancelled.id, elsewhere.id].sort());
    expect(await ids(`/api/bookings?resourceId=${resource.id}&search=design`)).toEqual([early.id]);

    const paged = await api.list(`/api/bookings?resourceId=${resource.id}&page=2&pageSize=2`);
    expect(paged.items.map((b: any) => b.id)).toEqual([late.id]);
    expect(paged.totalPages).toBe(2);
    expect(paged.hasPreviousPage).toBe(true);
    expect(paged.hasNextPage).toBe(false);
  });

  it("lists turned-down requests by resource and requester, newest first", async () => {
    const resource = await api.resource();
    await api.book(resource.id, Tuesday, "09:00", "10:00");
    problem(await api.as("user5").postBooking(resource.id, Tuesday, "09:00", "09:30"), 409);
    problem(await api.as("user6").postBooking(resource.id, Tuesday, "09:30", "10:00"), 409);

    expect((await api.list(`/api/conflicts?resourceId=${resource.id}`)).items.map((r: any) => r.requestedBy)).toEqual(["user6", "user5"]);
    const byUser = (await api.list(`/api/conflicts?resourceId=${resource.id}&requestedBy=user5`)).items;
    expect(byUser.map((r: any) => r.start)).toEqual([at(Tuesday, "09:00")]);
    expect((await api.list(`/api/conflicts?resourceId=${resource.id}&from=2026-03-18`)).items).toEqual([]);
  });

  it("does not find an unknown turned-down request", async () => {
    expect(problem(await t.client.get("/api/conflicts/99999"), 404).detail).toBe("Conflict rejection 99999 was not found.");
  });
});
