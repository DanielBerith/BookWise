import { afterEach, beforeEach, describe, expect, it } from "vitest";
import type { BookingCancelled, BookingConflictRejected, BookingCreated } from "../../src/domain/bookings/booking-events.js";
import { addDays } from "../../src/domain/common/dates.js";
import { created, fieldErrors, ok, problem } from "./support/client.js";
import { at, hours, Monday, NextMonday, Saturday, startApp, Tuesday, Wednesday, weekdays, type BookApi, type TestApp } from "./support/harness.js";

let t: TestApp;
let api: BookApi;

beforeEach(async () => {
  t = await startApp();
  api = t.api;
});

afterEach(async () => {
  await t.close();
});

describe("booking a series", () => {
  it("books the free weeks and reports a clash", async () => {
    const resource = await api.resource();
    const workshop = await api.as("user8").book(resource.id, NextMonday, "09:30", "10:30");

    const response = await api.postSeries(api.seriesRequest(resource.id, "Weekly", Tuesday, addDays(Monday, 22)));
    const tuesdays = created(response);

    expect(response.location).toBe(`/api/series/${tuesdays.id}`);
    expect(tuesdays).toMatchObject({
      description: "Every week on Tuesday from 2026-03-17 to 2026-04-07",
      booked: 4,
      conflicts: 0,
      status: "Active",
      daysOfWeek: ["Tuesday"],
      startTime: "09:00",
      endTime: "10:00",
      allowedTransitions: ["Cancelled"],
      resourceCode: resource.code,
    });

    const mondays = await api.series(api.seriesRequest(resource.id, "Weekly", NextMonday, addDays(NextMonday, 14)));
    expect(mondays.booked).toBe(2);
    expect(mondays.conflicts).toBe(1);
    expect(mondays.occurrences[0]).toMatchObject({
      date: NextMonday,
      start: at(NextMonday, "09:00"),
      outcome: "Conflict",
      code: "booking_conflict",
      conflictingBookingIds: [workshop.id],
      bookingId: null,
      bookingStatus: null,
    });
    expect(mondays.occurrences.slice(1).map((o: any) => o.bookingStatus)).toEqual(["Confirmed", "Confirmed"]);
  });

  it("links its bookings and clashes back to it", async () => {
    const resource = await api.resource();
    await api.book(resource.id, addDays(Wednesday, 7), "09:00", "10:00");

    const series = await api.series(api.seriesRequest(resource.id, "Weekly", Wednesday, addDays(Wednesday, 14)));

    const bookings = (await api.list(`/api/bookings?seriesId=${series.id}`)).items;
    const conflicts = (await api.list(`/api/conflicts?seriesId=${series.id}`)).items;
    expect(bookings.map((b: any) => b.date)).toEqual([Wednesday, addDays(Wednesday, 14)]);
    expect(bookings.every((b: any) => b.seriesId === series.id)).toBe(true);
    expect(conflicts.map((c: any) => c.date)).toEqual([addDays(Wednesday, 7)]);
    expect(t.events.received<BookingCreated>("BookingCreated").filter((e) => e.seriesId === series.id)).toHaveLength(2);
    expect(t.events.received<BookingConflictRejected>("BookingConflictRejected").map((e) => e.rejectionId)).toContain(conflicts[0].id);
  });

  it("skips the days a daily series falls on while the resource is closed", async () => {
    const resource = await api.resource();
    const series = await api.series(api.seriesRequest(resource.id, "Daily", Wednesday, addDays(Wednesday, 6), { start: "12:00", end: "13:00" }));

    expect(series.booked).toBe(5);
    expect(series.skipped).toBe(2);
    expect(series.occurrences.map((o: any) => o.outcome)).toEqual(["Booked", "Booked", "Booked", "Skipped", "Skipped", "Booked", "Booked"]);
    expect(series.occurrences[3].code).toBe("closed");
  });

  it("reports occurrences outside the hours of their day as unavailable", async () => {
    const resource = await api.resource({ hours: [...weekdays(), ...hours("09:00", "13:00", "Saturday")] });
    const series = await api.series(
      api.seriesRequest(resource.id, "Weekly", Monday, addDays(Monday, 13), { start: "12:00", end: "14:00", days: ["Monday", "Saturday"] }),
    );

    expect(series.booked).toBe(2);
    expect(series.unavailable).toBe(2);
    const saturday = series.occurrences.find((o: any) => o.date === Saturday);
    expect(saturday.outcome).toBe("Unavailable");
    expect(saturday.message).toBe(`Resource ${resource.code} is open 09:00–13:00 on Saturdays.`);
  });

  it("books nothing for all or nothing when a week clashes", async () => {
    const resource = await api.resource();
    const blocker = await api.book(resource.id, addDays(Tuesday, 7), "09:00", "10:00");

    const body = problem(await api.as("user3").postSeries(api.seriesRequest(resource.id, "Weekly", Tuesday, addDays(Tuesday, 14), { mode: "AllOrNothing" })), 409);

    expect(body.title).toBe("The series was not booked.");
    expect(body.code).toBe("series_conflict");
    expect(body.detail).toBe("1 occurrence(s) of the series cannot be booked, so nothing was booked.");
    expect(body.series.free).toBe(2);
    expect(body.series.conflicts).toBe(1);
    expect(body.series.occurrences[1].conflictingBookingIds).toEqual([blocker.id]);

    expect((await api.list(`/api/bookings?resourceId=${resource.id}`)).items.map((b: any) => b.id)).toEqual([blocker.id]);
    const rejections = (await api.list(`/api/conflicts?resourceId=${resource.id}`)).items;
    expect(rejections).toHaveLength(1);
    expect(rejections[0].seriesId).toBeNull();
    expect(rejections[0].requestedBy).toBe("user3");
  });

  it("refuses unavailable occurrences for all or nothing too", async () => {
    const resource = await api.resource({ hours: [...weekdays(), ...hours("09:00", "13:00", "Saturday")] });
    const request = api.seriesRequest(resource.id, "Weekly", Monday, Saturday, { start: "12:00", end: "14:00", days: ["Monday", "Saturday"], mode: "AllOrNothing" });

    const body = problem(await api.postSeries(request), 422);

    expect(body.code).toBe("series_unavailable");
    expect(body.series.unavailable).toBe(1);
    expect((await api.list(`/api/bookings?resourceId=${resource.id}`)).items).toEqual([]);
  });

  it("is not created when nothing is free", async () => {
    const resource = await api.resource();
    await api.book(resource.id, Tuesday, "08:00", "18:00");

    const body = problem(await api.postSeries(api.seriesRequest(resource.id, "Daily", Tuesday, Tuesday)), 409);

    expect(body.detail).toBe("None of the occurrences of the series can be booked.");
    expect((await api.list(`/api/series?resourceId=${resource.id}`)).items).toEqual([]);
  });

  it("can be previewed without booking or recording anything", async () => {
    const resource = await api.resource();
    const blocker = await api.book(resource.id, Wednesday, "09:00", "10:00");

    const preview = ok(await t.client.post("/api/series/preview", api.seriesRequest(resource.id, "Daily", Wednesday, addDays(Wednesday, 4))));

    expect(preview).toMatchObject({ resourceId: resource.id, resourceCode: resource.code, free: 2, conflicts: 1, unavailable: 0, skipped: 2 });
    expect(preview.description).toBe("Every day from 2026-03-18 to 2026-03-22");
    expect(preview.occurrences[0].conflictingBookingIds).toEqual([blocker.id]);
    expect((await api.list(`/api/bookings?resourceId=${resource.id}`)).items).toHaveLength(1);
    expect((await api.list(`/api/conflicts?resourceId=${resource.id}`)).items).toEqual([]);
  });

  it("fails as a whole for rules that apply to every occurrence", async () => {
    const resource = await api.resource({ capacity: 4 });

    const tooMany = await api.postSeries({ ...api.seriesRequest(resource.id, "Weekly", Tuesday, addDays(Tuesday, 7)), attendees: 5 });
    const started = await api.postSeries(api.seriesRequest(resource.id, "Weekly", addDays(Monday, -7), Tuesday));
    const tooLong = await api.postSeries(api.seriesRequest(resource.id, "Weekly", Tuesday, addDays(Tuesday, 365)));

    expect(problem(tooMany, 422).code).toBe("over_capacity");
    expect(problem(started, 422).code).toBe("in_past");
    expect(problem(tooLong, 422).code).toBe("too_far_ahead");
  });

  it("cannot give a daily series days of the week", async () => {
    const resource = await api.resource();
    const body = problem(await api.postSeries(api.seriesRequest(resource.id, "Daily", Tuesday, Wednesday, { days: ["Tuesday"] })), 400);
    expect(fieldErrors(body, "daysOfWeek")).toEqual(["Can only be given for a weekly series."]);
  });

  it("returns weekly days in week order", async () => {
    const resource = await api.resource();
    const series = await api.series(api.seriesRequest(resource.id, "Weekly", Tuesday, addDays(Tuesday, 13), { days: ["Friday", "Tuesday"] }));
    expect(series.daysOfWeek).toEqual(["Tuesday", "Friday"]);
    expect(series.booked).toBe(4);
  });
});

describe("a series after booking", () => {
  it("keeps the bookings past their cut-off when cancelled", async () => {
    const resource = await api.resource({ cutoff: 24 });
    const series = await api.series(api.seriesRequest(resource.id, "Daily", Tuesday, addDays(Tuesday, 2), { start: "08:00", end: "09:00" }));
    const bookings = (await api.list(`/api/bookings?seriesId=${series.id}`)).items;

    const result = ok(await api.as("user2").client.post(`/api/series/${series.id}/cancel`, { reason: "Team moved" }));

    expect(result.keptBookingIds).toEqual([bookings[0].id]);
    expect(result.cancelledBookingIds).toEqual([bookings[1].id, bookings[2].id]);
    expect(result.series).toMatchObject({ status: "Cancelled", cancelledBy: "user2", cancellationReason: "Team moved", allowedTransitions: [] });
    expect(result.series.occurrences.map((o: any) => o.bookingStatus)).toEqual(["Confirmed", "Cancelled", "Cancelled"]);
    expect(t.events.received<BookingCancelled>("BookingCancelled").filter((e) => e.seriesId === series.id)).toHaveLength(2);
    expect((await api.booking(bookings[1].id)).cancellationReason).toBe("Team moved");
  });

  it("can be cancelled only once", async () => {
    const resource = await api.resource();
    const series = await api.series(api.seriesRequest(resource.id, "Weekly", Wednesday, addDays(Wednesday, 7)));
    ok(await t.client.post(`/api/series/${series.id}/cancel`));

    const body = problem(await t.client.post(`/api/series/${series.id}/cancel`), 409);
    expect(body.code).toBe("invalid_status_transition");
    expect(body.detail).toBe("Series cannot move from Cancelled to Cancelled.");
  });

  it("keeps a moved occurrence linked to its date", async () => {
    const resource = await api.resource();
    const series = await api.series(api.seriesRequest(resource.id, "Weekly", Wednesday, addDays(Wednesday, 7)));
    const second = series.occurrences[1].bookingId;

    ok(await api.putBooking(second, addDays(Wednesday, 8), "15:00", "16:00", undefined, "Stand-up"));
    const reloaded = ok(await t.client.get(`/api/series/${series.id}`));

    expect(reloaded.occurrences[1].bookingId).toBe(second);
    expect(reloaded.occurrences[1].date).toBe(addDays(Wednesday, 7));
    expect((await api.booking(second)).date).toBe(addDays(Wednesday, 8));
  });

  it("can be listed by resource, status and booker", async () => {
    const resource = await api.resource();
    const kept = await api.series(api.seriesRequest(resource.id, "Weekly", Wednesday, addDays(Wednesday, 7)));
    const cancelled = await api.as("user4").series(api.seriesRequest(resource.id, "Weekly", Tuesday, addDays(Tuesday, 7)));
    ok(await t.client.post(`/api/series/${cancelled.id}/cancel`));
    const ids = async (url: string) => (await api.list(url)).items.map((s: any) => s.id);

    expect(await ids(`/api/series?resourceId=${resource.id}`)).toEqual([cancelled.id, kept.id]);
    expect(await ids(`/api/series?resourceId=${resource.id}&status=Active`)).toEqual([kept.id]);
    expect(await ids(`/api/series?bookedBy=user4`)).toEqual([cancelled.id]);
  });

  it("is not found when unknown", async () => {
    expect(problem(await t.client.get("/api/series/99999"), 404).detail).toBe("Series 99999 was not found.");
    expect(problem(await t.client.post("/api/series/99999/cancel"), 404).detail).toBe("Series 99999 was not found.");
  });
});
