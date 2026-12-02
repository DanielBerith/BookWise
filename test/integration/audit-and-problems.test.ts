import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { addDays } from "../../src/domain/common/dates.js";
import { created, ok, problem, uniqueCode } from "./support/client.js";
import { hours, Saturday, startApp, Tuesday, Wednesday, type TestApp } from "./support/harness.js";

let t: TestApp;

beforeEach(async () => {
  t = await startApp();
});

afterEach(async () => {
  await t.close();
});

async function audit(query: string): Promise<any[]> {
  return (await t.client.getOk(`/api/audit?${query}&pageSize=100`)).items;
}

describe("the audit trail", () => {
  it("follows a booking from creation to cancellation", async () => {
    const resource = await t.api.resource();
    const booking = await t.api.book(resource.id, Wednesday, "10:00", "11:00");
    ok(await t.api.putBooking(booking.id, Wednesday, "14:00", "15:00"));
    ok(await t.api.as("user2").cancel(booking.id, "No longer needed"));

    const entries = await audit(`entityType=Booking&entityId=${booking.id}`);

    expect(entries.map((e) => [e.summary, e.actor])).toEqual([
      ["Status changed from Confirmed to Cancelled", "user2"],
      ["Changed start, end", "user1"],
      ["Booking created", "user1"],
    ]);
    expect(entries[0].changes.cancellationReason).toEqual({ from: null, to: "No longer needed" });
    expect(entries[1].changes.start).toEqual({ from: "2026-03-18T10:00:00", to: "2026-03-18T14:00:00" });
    expect(entries[2].changes).toMatchObject({ resourceId: resource.id, status: "Confirmed", bookedBy: "user1", cancellationCutoffHours: 24 });
  });

  it("adds no entry for the resource when it is booked", async () => {
    const resource = await t.api.resource();
    await t.api.book(resource.id, Wednesday, "10:00", "11:00");
    await t.api.book(resource.id, Wednesday, "12:00", "13:00");
    expect((await audit(`entityType=Resource&entityId=${resource.id}`)).map((e) => e.summary)).toEqual(["Resource created"]);
  });

  it("records the old and new week when opening hours change", async () => {
    const resource = await t.api.resource();
    ok(await t.client.put(`/api/resources/${resource.id}/opening-hours`, { openingHours: hours("09:00", "17:00", "Monday") }));

    const [change] = await audit(`entityType=Resource&entityId=${resource.id}`);

    expect(change.summary).toBe("Changed openingHours");
    expect(change.changes.openingHours.from).toHaveLength(5);
    expect(change.changes.openingHours.to).toEqual([{ day: "Monday", opens: "09:00", closes: "17:00" }]);
  });

  it("summarises deactivating and activating a resource", async () => {
    const resource = await t.api.resource();
    ok(await t.client.post(`/api/resources/${resource.id}/deactivate`));
    ok(await t.client.post(`/api/resources/${resource.id}/activate`));
    expect((await audit(`entityType=Resource&entityId=${resource.id}`)).map((e) => e.summary)).toEqual([
      "Resource activated",
      "Resource deactivated",
      "Resource created",
    ]);
  });

  it("records series and turned-down requests as the caller", async () => {
    const resource = await t.api.resource();
    await t.api.book(resource.id, addDays(Wednesday, 7), "09:00", "10:00");
    const user4 = t.api.as("user4");
    const series = await user4.series(user4.seriesRequest(resource.id, "Weekly", Wednesday, addDays(Wednesday, 14)));
    ok(await user4.client.post(`/api/series/${series.id}/cancel`, { reason: "Not needed" }));

    const history = await audit(`entityType=BookingSeries&entityId=${series.id}`);
    const rejections = await audit("entityType=ConflictRejection&actor=user4");

    expect(history.map((e) => e.summary)).toEqual(["Status changed from Active to Cancelled", "BookingSeries created"]);
    expect(history[1].changes.occurrences).toHaveLength(3);
    expect(rejections.map((e) => e.summary)).toEqual(["ConflictRejection created"]);
  });

  it("records the resource type when it is renamed", async () => {
    const type = await t.api.type();
    ok(await t.client.as("user3").put(`/api/resource-types/${type.id}`, { name: "Renamed" }));
    const [entry] = await audit(`entityType=ResourceType&entityId=${type.id}`);
    expect([entry.summary, entry.actor]).toEqual(["Changed name", "user3"]);
    expect(entry.changes.name).toEqual({ from: "Resource type", to: "Renamed" });
  });

  it("leaves no entries for refused requests", async () => {
    const resource = await t.api.resource();
    const count = async () => (await t.client.getOk("/api/audit?pageSize=1")).totalCount;
    const before = await count();

    problem(await t.api.postBooking(resource.id, Saturday, "09:00", "10:00"), 422);
    problem(await t.api.postResource(resource.resourceTypeId, { code: resource.code }), 409);
    problem(await t.client.post(`/api/resources/${resource.id}/activate`), 422);

    expect(await count()).toBe(before);
  });

  it("records anonymous when no actor is given", async () => {
    const type = created(await t.client.as(" ").post("/api/resource-types", { code: uniqueCode("T"), name: "Resource type" }));
    expect((await audit(`entityType=ResourceType&entityId=${type.id}`)).map((e) => e.actor)).toEqual(["anonymous"]);
  });
});

describe("problem details", () => {
  it("answer 404 for unknown records and routes", async () => {
    expect(problem(await t.client.get("/api/bookings/424242"), 404)).toMatchObject({
      status: 404,
      title: "Not found.",
      detail: "Booking 424242 was not found.",
    });
    expect(problem(await t.client.get("/api/does-not-exist"), 404).detail).toBe("No endpoint answers GET /api/does-not-exist.");
    problem(await t.client.get("/api/bookings/abc"), 404);
  });

  it("answer 400 with field errors for invalid input", async () => {
    const body = problem(await t.client.get(`/api/bookings?search=${"x".repeat(101)}`), 400);
    expect(body).toMatchObject({ status: 400, title: "One or more validation errors occurred." });
    expect(body.errors).toEqual({ search: ["Must be at most 100 characters."] });
  });

  it("answer 400 for unreadable bodies and unknown query values", async () => {
    expect(problem(await t.client.raw("POST", "/api/bookings", "{ not json"), 400).title).toBe("The request could not be read.");
    expect(problem(await t.client.get("/api/bookings?status=Lost"), 400).errors).toEqual({ status: ["Must be one of: Confirmed, Cancelled."] });
  });

  it("answer 422 with a code for broken business rules", async () => {
    const resource = await t.api.resource();
    expect(problem(await t.api.postBooking(resource.id, Saturday, "09:00", "10:00"), 422)).toMatchObject({
      status: 422,
      title: "A business rule was broken.",
      code: "closed",
    });
  });

  it("answer 409 with the conflicts for clashes", async () => {
    const resource = await t.api.resource();
    await t.api.book(resource.id, Tuesday, "09:00", "10:00");
    const body = problem(await t.api.postBooking(resource.id, Tuesday, "09:00", "10:00"), 409);
    expect(body).toMatchObject({ status: 409, title: "The time clashes with other bookings.", code: "booking_conflict" });
    expect(body.rejectionId).toBeGreaterThan(0);
    expect(body.conflicts).toHaveLength(1);
  });

  it("answer 409 without a code for duplicates", async () => {
    const type = await t.api.type();
    const body = problem(await t.client.post("/api/resource-types", { code: type.code, name: "Again" }), 409);
    expect(body.title).toBe("Conflict.");
    expect(body.code).toBeUndefined();
  });
});
