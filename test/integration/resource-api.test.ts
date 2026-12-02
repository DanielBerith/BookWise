import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { created, fieldErrors, ok, problem, uniqueCode } from "./support/client.js";
import { at, hours, Monday, startApp, Tuesday, Wednesday, weekdays, type BookApi, type TestApp } from "./support/harness.js";

let t: TestApp;
let api: BookApi;

beforeEach(async () => {
  t = await startApp();
  api = t.api;
});

afterEach(async () => {
  await t.close();
});

describe("resource types", () => {
  it("can be created, renamed and listed with their number of resources", async () => {
    const code = uniqueCode("TYPE");
    const type = created(await t.client.post("/api/resource-types", { code: code.toLowerCase(), name: "Parking space" }));
    await api.resourceOf(type.id);

    const renamed = ok(await t.client.put(`/api/resource-types/${type.id}`, { name: "Parking bay" }));
    const listed = await api.list(`/api/resource-types?search=${code}`);

    expect(type.code).toBe(code);
    expect(renamed.name).toBe("Parking bay");
    expect(listed.items).toHaveLength(1);
    expect(listed.items[0].resourceCount).toBe(1);
    expect(ok(await t.client.get(`/api/resource-types/${type.id}`)).resourceCount).toBe(1);
  });

  it("have unique codes", async () => {
    const type = await api.type();
    const body = problem(await t.client.post("/api/resource-types", { code: type.code, name: "Again" }), 409);
    expect(body.detail).toBe(`Resource type code ${type.code} is already in use.`);
  });

  it("are not found when unknown", async () => {
    expect(problem(await t.client.get("/api/resource-types/99999"), 404).detail).toBe("Resource type 99999 was not found.");
  });
});

describe("resources", () => {
  it("are created with their week in order", async () => {
    const type = await api.type();
    const resource = await api.resourceOf(type.id, { capacity: 12, buffer: 10, cutoff: 4, hours: [...hours("09:00", "13:00", "Saturday"), ...weekdays()] });

    expect(resource.resourceTypeCode).toBe(type.code);
    expect(resource.capacity).toBe(12);
    expect(resource.bufferMinutes).toBe(10);
    expect(resource.cancellationCutoffHours).toBe(4);
    expect(resource.isActive).toBe(true);
    expect(resource.openingHours[0].day).toBe("Monday");
    expect(resource.openingHours.at(-1)).toEqual({ day: "Saturday", opens: "09:00", closes: "13:00" });
  });

  it("have unique codes and a type that exists", async () => {
    const resource = await api.resource();
    problem(await api.postResource(resource.resourceTypeId, { code: resource.code }), 409);
    expect(problem(await api.postResource(99_999), 404).detail).toBe("Resource type 99999 was not found.");
  });

  it("refuse opening hours with a day twice", async () => {
    const type = await api.type();
    const body = problem(await api.postResource(type.id, { hours: [...hours("08:00", "12:00", "Monday"), ...hours("13:00", "17:00", "Monday")] }), 422);
    expect(body.code).toBe("duplicate_opening_day");
    expect(body.detail).toBe("Monday has more than one set of opening hours.");
  });

  it("report invalid fields by name", async () => {
    const type = await api.type();
    const body = problem(await api.postResource(type.id, { capacity: 0, buffer: 7, hours: hours("09:00", "08:00", "Monday") }), 400);
    expect(fieldErrors(body, "capacity")).toEqual(["Must be between 1 and 500."]);
    expect(fieldErrors(body, "bufferMinutes")).toEqual(["Must be a multiple of 5."]);
    expect(fieldErrors(body, "openingHours[0].closes")).toEqual(["Must be after openingHours[0].opens."]);
  });

  it("can be filtered by type, activity, capacity and search", async () => {
    const type = await api.type();
    const small = await api.resourceOf(type.id, { capacity: 2 });
    const large = await api.resourceOf(type.id, { capacity: 20 });
    ok(await t.client.post(`/api/resources/${small.id}/deactivate`));

    expect((await api.list(`/api/resources?resourceTypeId=${type.id}`)).totalCount).toBe(2);
    expect((await api.list(`/api/resources?resourceTypeId=${type.id}&isActive=true`)).items.map((r: any) => r.id)).toEqual([large.id]);
    expect((await api.list(`/api/resources?resourceTypeId=${type.id}&minCapacity=10`)).items.map((r: any) => r.id)).toEqual([large.id]);
    expect((await api.list(`/api/resources?search=${small.code}`)).items.map((r: any) => r.id)).toEqual([small.id]);
  });

  it("cannot drop their capacity below an upcoming booking", async () => {
    const resource = await api.resource({ capacity: 8 });
    await api.book(resource.id, Tuesday, "10:00", "11:00", 6);
    const details = { name: "Resource", resourceTypeId: resource.resourceTypeId, bufferMinutes: 15, cancellationCutoffHours: 24 };

    const tooSmall = problem(await t.client.put(`/api/resources/${resource.id}`, { ...details, capacity: 5 }), 422);
    const updated = ok(
      await t.client.put(`/api/resources/${resource.id}`, { ...details, name: "Smaller room", capacity: 6, location: "Floor 2", bufferMinutes: 30, cancellationCutoffHours: 12 }),
    );

    expect(tooSmall.code).toBe("capacity_below_bookings");
    expect(updated.capacity).toBe(6);
    expect(updated.location).toBe("Floor 2");
    expect(updated.bufferMinutes).toBe(30);
  });

  it("keep the cut-off of existing bookings when theirs changes", async () => {
    const resource = await api.resource({ cutoff: 2 });
    const booking = await api.book(resource.id, Tuesday, "10:00", "11:00");
    ok(
      await t.client.put(`/api/resources/${resource.id}`, {
        name: "Resource",
        resourceTypeId: resource.resourceTypeId,
        capacity: 8,
        bufferMinutes: 15,
        cancellationCutoffHours: 48,
      }),
    );
    expect((await api.booking(booking.id)).cancellationCutoffHours).toBe(2);
  });

  it("only take opening hours that fit the upcoming bookings", async () => {
    const resource = await api.resource();
    await api.book(resource.id, Tuesday, "17:00", "18:00");

    const refused = problem(await t.client.put(`/api/resources/${resource.id}/opening-hours`, { openingHours: weekdays("08:00", "17:00") }), 422);
    const accepted = ok(await t.client.put(`/api/resources/${resource.id}/opening-hours`, { openingHours: weekdays("07:00", "20:00") }));

    expect(refused.code).toBe("bookings_outside_new_hours");
    expect(refused.detail).toContain("2026-03-17 17:00–18:00");
    expect(accepted.openingHours[0].opens).toBe("07:00");
  });

  it("cannot be deactivated with upcoming bookings", async () => {
    const resource = await api.resource();
    const booking = await api.book(resource.id, Wednesday, "10:00", "11:00");

    const refused = problem(await t.client.post(`/api/resources/${resource.id}/deactivate`), 422);
    ok(await api.cancel(booking.id));
    const deactivated = ok(await t.client.post(`/api/resources/${resource.id}/deactivate`));

    expect(refused.code).toBe("resource_has_upcoming_bookings");
    expect(deactivated.isActive).toBe(false);
  });

  it("cannot be booked while inactive", async () => {
    const resource = await api.resource();
    ok(await t.client.post(`/api/resources/${resource.id}/deactivate`));

    expect(problem(await api.postBooking(resource.id, Tuesday, "10:00", "11:00"), 422).code).toBe("resource_inactive");
    expect(problem(await t.client.post(`/api/resources/${resource.id}/deactivate`), 422).code).toBe("resource_already_inactive");
    ok(await t.client.post(`/api/resources/${resource.id}/activate`));
    expect(problem(await t.client.post(`/api/resources/${resource.id}/activate`), 422).code).toBe("resource_already_active");
    created(await api.postBooking(resource.id, Tuesday, "10:00", "11:00"));
  });

  it("are not found when unknown", async () => {
    expect(problem(await t.client.get("/api/resources/99999"), 404).detail).toBe("Resource 99999 was not found.");
  });
});

describe("the schedule", () => {
  it("shows bookings with their buffer and the free windows", async () => {
    const resource = await api.resource({ buffer: 15 });
    const first = await api.book(resource.id, Tuesday, "09:00", "10:00");
    const second = await api.book(resource.id, Tuesday, "13:00", "14:30", 3, "Workshop");

    const schedule = ok(await t.client.get(`/api/resources/${resource.id}/schedule?date=${Tuesday}`));

    expect(schedule.isOpen).toBe(true);
    expect(schedule.opens).toBe("08:00");
    expect(schedule.closes).toBe("18:00");
    expect(schedule.bookings.map((b: any) => b.bookingId)).toEqual([first.id, second.id]);
    expect(schedule.bookings[0].blockedFrom).toBe(at(Tuesday, "08:45"));
    expect(schedule.bookings[1].blockedUntil).toBe(at(Tuesday, "14:45"));
    expect(schedule.bookings[1].title).toBe("Workshop");
    expect(schedule.freeWindows.map((w: any) => [w.from, w.to])).toEqual([
      [at(Tuesday, "08:00"), at(Tuesday, "08:45")],
      [at(Tuesday, "10:15"), at(Tuesday, "12:45")],
      [at(Tuesday, "14:45"), at(Tuesday, "18:00")],
    ]);
  });

  it("is empty on a closed day", async () => {
    const resource = await api.resource();
    const schedule = ok(await t.client.get(`/api/resources/${resource.id}/schedule?date=2026-03-21`));
    expect(schedule.isOpen).toBe(false);
    expect(schedule.opens).toBeNull();
    expect(schedule.freeWindows).toEqual([]);
  });

  it("starts today at the current time", async () => {
    const resource = await api.resource();
    const schedule = ok(await t.client.get(`/api/resources/${resource.id}/schedule`));
    expect(schedule.date).toBe(Monday);
    expect(schedule.freeWindows).toEqual([{ from: at(Monday, "09:00"), to: at(Monday, "18:00"), minutes: 540 }]);
  });
});

describe("the slot check", () => {
  it("says whether a time could be booked without booking it", async () => {
    const resource = await api.resource({ buffer: 15 });
    const booking = await api.book(resource.id, Tuesday, "09:00", "10:00");
    const check = (query: string) => t.client.getOk(`/api/resources/${resource.id}/check?date=${Tuesday}&${query}`);

    const clash = await check("startTime=10:00&endTime=11:00");
    const free = await check("startTime=10:15&endTime=11:00");
    const itself = await check(`startTime=09:00&endTime=10:30&excludeBookingId=${booking.id}`);
    const closed = ok(await t.client.get(`/api/resources/${resource.id}/check?date=2026-03-21&startTime=09:00&endTime=10:00`));

    expect(clash.isFree).toBe(false);
    expect(clash.code).toBe("booking_conflict");
    expect(clash.conflicts).toEqual([{ bookingId: booking.id, start: at(Tuesday, "09:00"), end: at(Tuesday, "10:00") }]);
    expect(free.isFree).toBe(true);
    expect(itself.isFree).toBe(true);
    expect(closed.code).toBe("closed");
    expect((await api.list(`/api/conflicts?resourceId=${resource.id}`)).items).toEqual([]);
  });

  it("refuses an inactive resource", async () => {
    const resource = await api.resource();
    ok(await t.client.post(`/api/resources/${resource.id}/deactivate`));
    expect(problem(await t.client.get(`/api/resources/${resource.id}/check?date=${Tuesday}&startTime=09:00&endTime=10:00`), 422).code).toBe(
      "resource_inactive",
    );
  });
});
