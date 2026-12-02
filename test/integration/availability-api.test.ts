import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { addDays } from "../../src/domain/common/dates.js";
import { fieldErrors, ok, problem } from "./support/client.js";
import { at, Monday, startApp, Tuesday, Wednesday, weekdays, type BookApi, type TestApp } from "./support/harness.js";

let t: TestApp;
let api: BookApi;

beforeEach(async () => {
  t = await startApp();
  api = t.api;
});

afterEach(async () => {
  await t.close();
});

describe("the free slot search", () => {
  it("lists resources with room, earliest first", async () => {
    const type = await api.type();
    const busy = await api.resourceOf(type.id, { capacity: 8, buffer: 15 });
    const large = await api.resourceOf(type.id, { capacity: 20, buffer: 0 });
    await api.resourceOf(type.id, { capacity: 2 });
    const inactive = await api.resourceOf(type.id, { capacity: 8 });
    ok(await t.client.post(`/api/resources/${inactive.id}/deactivate`));
    await api.book(busy.id, Tuesday, "08:00", "10:00");
    await api.book(busy.id, Tuesday, "12:00", "13:00");

    const result = ok(await t.client.get(`/api/availability?resourceTypeId=${type.id}&date=${Tuesday}&durationMinutes=60&attendees=4`));

    expect(result).toMatchObject({ resourceTypeId: type.id, resourceTypeCode: type.code, date: Tuesday, durationMinutes: 60, attendees: 4 });
    expect(result.resources.map((r: any) => r.resourceId)).toEqual([large.id, busy.id]);
    expect(result.resources[0]).toMatchObject({ code: large.code, capacity: 20, opens: "08:00", closes: "18:00", firstStart: at(Tuesday, "08:00") });
    expect(result.resources[1].windows).toEqual([
      { from: at(Tuesday, "10:15"), to: at(Tuesday, "11:45"), latestStart: at(Tuesday, "10:45"), minutes: 90 },
      { from: at(Tuesday, "13:15"), to: at(Tuesday, "18:00"), latestStart: at(Tuesday, "17:00"), minutes: 285 },
    ]);
  });

  it("does not offer gaps shorter than the duration", async () => {
    const resource = await api.resource({ buffer: 0 });
    await api.book(resource.id, Tuesday, "08:00", "12:00");
    await api.book(resource.id, Tuesday, "12:30", "18:00");
    const result = ok(await t.client.get(`/api/availability?resourceTypeId=${resource.resourceTypeId}&date=${Tuesday}&durationMinutes=60`));
    expect(result.resources).toEqual([]);
  });

  it("only offers times still to come today", async () => {
    const resource = await api.resource();
    const result = ok(await t.client.get(`/api/availability?resourceTypeId=${resource.resourceTypeId}&date=${Monday}&durationMinutes=30`));
    expect(result.resources.map((r: any) => r.firstStart)).toEqual([at(Monday, "09:00")]);
  });

  it("can be limited to part of the day", async () => {
    const resource = await api.resource();
    await api.book(resource.id, Tuesday, "13:00", "14:00");
    const result = ok(await t.client.get(`/api/availability?resourceTypeId=${resource.resourceTypeId}&date=${Tuesday}&durationMinutes=60&from=12:00&to=16:00`));
    expect(result.resources[0].windows.map((w: any) => [w.from, w.to])).toEqual([[at(Tuesday, "14:15"), at(Tuesday, "16:00")]]);
  });

  it("finds nothing on a closed day", async () => {
    const resource = await api.resource();
    const result = ok(await t.client.get(`/api/availability?resourceTypeId=${resource.resourceTypeId}&date=2026-03-21&durationMinutes=60`));
    expect(result.resources).toEqual([]);
  });

  it("does not find an unknown type, and refuses odd durations", async () => {
    expect(problem(await t.client.get(`/api/availability?resourceTypeId=99999&date=${Tuesday}&durationMinutes=60`), 404).detail).toBe(
      "Resource type 99999 was not found.",
    );
    const body = problem(await t.client.get(`/api/availability?resourceTypeId=1&date=${Tuesday}&durationMinutes=50`), 400);
    expect(fieldErrors(body, "durationMinutes")).toEqual(["Must be a multiple of 15."]);
  });
});

describe("the next slot search", () => {
  it("finds the first day with room", async () => {
    const type = await api.type();
    const desk = await api.resourceOf(type.id, { capacity: 1, buffer: 0, hours: weekdays("07:00", "19:00") });
    await api.book(desk.id, Monday, "09:00", "19:00");
    await api.book(desk.id, Tuesday, "07:00", "19:00");

    const next = ok(await t.client.get(`/api/availability/next?resourceTypeId=${type.id}&durationMinutes=480`));

    expect(next).toEqual({
      found: true,
      resourceId: desk.id,
      resourceCode: desk.code,
      start: at(Wednesday, "07:00"),
      end: at(Wednesday, "15:00"),
      searchedFrom: Monday,
      searchedUntil: addDays(Monday, 13),
    });
  });

  it("prefers the smallest resource that fits", async () => {
    const type = await api.type();
    await api.resourceOf(type.id, { capacity: 20 });
    const small = await api.resourceOf(type.id, { capacity: 6 });
    const next = ok(await t.client.get(`/api/availability/next?resourceTypeId=${type.id}&durationMinutes=60&attendees=4&fromDate=${Wednesday}`));
    expect(next.resourceId).toBe(small.id);
    expect(next.start).toBe(at(Wednesday, "08:00"));
  });

  it("stops after the given days", async () => {
    const resource = await api.resource();
    await api.book(resource.id, Tuesday, "08:00", "18:00");
    const next = ok(await t.client.get(`/api/availability/next?resourceTypeId=${resource.resourceTypeId}&durationMinutes=60&fromDate=${Tuesday}&days=1`));
    expect(next).toMatchObject({ found: false, resourceId: null, start: null, end: null, searchedFrom: Tuesday, searchedUntil: Tuesday });
  });

  it("searches from today when the start date has passed", async () => {
    const resource = await api.resource();
    const next = ok(await t.client.get(`/api/availability/next?resourceTypeId=${resource.resourceTypeId}&durationMinutes=60&fromDate=2026-03-01`));
    expect(next.searchedFrom).toBe(Monday);
    expect(next.start).toBe(at(Monday, "09:00"));
  });

  it("finds nothing for a type without active resources", async () => {
    const type = await api.type();
    const next = ok(await t.client.get(`/api/availability/next?resourceTypeId=${type.id}&durationMinutes=60`));
    expect(next.found).toBe(false);
  });
});
