import { describe, expect, it } from "vitest";
import { AvailabilityService } from "../../../src/application/availability/availability-service.js";
import { BookingService } from "../../../src/application/bookings/booking-service.js";
import { ConflictService } from "../../../src/application/bookings/conflict-service.js";
import { RequestValidationError, type FieldErrors } from "../../../src/application/common/errors.js";
import { GridMessage } from "../../../src/application/common/validation.js";
import type { AppUnitOfWork } from "../../../src/application/repositories.js";
import { ResourceService } from "../../../src/application/resources/resource-service.js";
import { ResourceTypeService } from "../../../src/application/resources/resource-type-service.js";
import { SeriesService } from "../../../src/application/series/series-service.js";
import { Tuesday, Wednesday } from "../support/test-data.js";

/** Requests are checked before the unit of work is touched, so reaching it means the request passed. */
class Passed extends Error {}

const uow: AppUnitOfWork = {
  write: () => Promise.reject(new Passed()),
  read: () => {
    throw new Passed();
  },
};

const bookings = new BookingService(uow);
const resources = new ResourceService(uow);
const types = new ResourceTypeService(uow);
const series = new SeriesService(uow);
const availability = new AvailabilityService(uow);
const conflicts = new ConflictService(uow);

async function errorsOf(action: () => unknown): Promise<FieldErrors> {
  try {
    await action();
  } catch (error) {
    if (error instanceof RequestValidationError) {
      return error.errors;
    }
    if (error instanceof Passed) {
      return {};
    }
    throw error;
  }
  return {};
}

const booking = { resourceId: 1, date: Tuesday, startTime: "09:00", endTime: "10:00", title: "Meeting" };
const hours = [{ day: "Monday", opens: "08:00", closes: "18:00" }];
const standUp = { resourceId: 1, title: "Stand-up", startTime: "09:00", endTime: "09:30", frequency: "Weekly", firstDate: Tuesday, until: Wednesday };

describe("booking requests", () => {
  it("need a resource, a date, times and a title", async () => {
    expect(await errorsOf(() => bookings.create("user1", {}))).toEqual({
      resourceId: ["Required."],
      date: ["Required."],
      startTime: ["Required."],
      endTime: ["Required."],
      title: ["Required."],
    });
  });

  it("keep times on the quarter hour with the end after the start", async () => {
    expect((await errorsOf(() => bookings.create("user1", { ...booking, startTime: "09:10" })))["startTime"]).toEqual([GridMessage]);
    expect((await errorsOf(() => bookings.create("user1", { ...booking, startTime: "10:00", endTime: "09:00" })))["endTime"]).toEqual([
      "Must be after startTime.",
    ]);
  });

  it("read times of day written with or without seconds", async () => {
    expect(await errorsOf(() => bookings.create("user1", { ...booking, startTime: "09:00:00", endTime: "10:00:00" }))).toEqual({});
    expect((await errorsOf(() => bookings.create("user1", { ...booking, startTime: "9:00" })))["startTime"]).toEqual([
      "Must be a time of day in the form HH:mm.",
    ]);
    expect((await errorsOf(() => bookings.create("user1", { ...booking, endTime: 10 })))["endTime"]).toEqual(["Must be a time of day."]);
  });

  it("pass when valid", async () => {
    expect(await errorsOf(() => bookings.create("user1", { ...booking, attendees: 4, notes: "Notes" }))).toEqual({});
    expect(await errorsOf(() => bookings.change("user1", 1, { date: Tuesday, startTime: "09:00", endTime: "10:00", title: "Meeting" }))).toEqual({});
  });

  it("limit attendees, title and notes", async () => {
    const errors = await errorsOf(() => bookings.create("user1", { ...booking, title: "a".repeat(151), attendees: 0, notes: "b".repeat(501) }));
    expect(errors["title"]).toEqual(["Must be at most 150 characters."]);
    expect(errors["attendees"]).toEqual(["Must be between 1 and 500."]);
    expect(errors["notes"]).toEqual(["Must be at most 500 characters."]);
  });

  it("need reasonable dates", async () => {
    expect((await errorsOf(() => bookings.create("user1", { ...booking, date: "1999-12-31" })))["date"]).toEqual([
      "Must be between 2000-01-01 and 2100-12-31.",
    ]);
  });

  it("take an optional but limited cancellation reason", async () => {
    expect(await errorsOf(() => bookings.cancel("user1", 1, undefined))).toEqual({});
    expect(await errorsOf(() => bookings.cancel("user1", 1, { reason: "x".repeat(501) }))).toEqual({ reason: ["Must be at most 500 characters."] });
  });

  it("check the list filters", async () => {
    const errors = await errorsOf(() => bookings.list({ resourceId: "0", from: Wednesday, to: Tuesday, pageSize: "101", status: "Pending" }));
    expect(errors).toEqual({
      resourceId: ["Must be a positive number."],
      to: ["Must be on or after from."],
      pageSize: ["Must be between 1 and 100."],
      status: ["Must be one of: Confirmed, Cancelled."],
    });
    expect(await errorsOf(() => bookings.list({ status: "cancelled", search: "plan" }))).toEqual({});
  });
});

describe("resource requests", () => {
  it("are checked field by field", async () => {
    const errors = await errorsOf(() => resources.create("user1", { code: "ROOM A", capacity: 0, bufferMinutes: 12, cancellationCutoffHours: 200 }));
    expect(errors).toEqual({
      code: ["Can only contain letters, digits and dashes."],
      name: ["Required."],
      resourceTypeId: ["Required."],
      capacity: ["Must be between 1 and 500."],
      bufferMinutes: ["Must be a multiple of 5."],
      cancellationCutoffHours: ["Must be between 0 and 168."],
      openingHours: ["Required."],
    });
  });

  it("pass with the defaults", async () => {
    expect(await errorsOf(() => resources.create("user1", { code: "ROOM-A", name: "Room A", resourceTypeId: 1, capacity: 8, openingHours: hours }))).toEqual({});
  });

  it("must give every field when updating", async () => {
    expect(await errorsOf(() => resources.update("user1", 1, { name: "Room A", resourceTypeId: 1, capacity: 8 }))).toEqual({
      bufferMinutes: ["Required."],
      cancellationCutoffHours: ["Required."],
    });
  });

  it("check each opening hours item by its position", async () => {
    const errors = await errorsOf(() =>
      resources.setOpeningHours("user1", 1, {
        openingHours: [
          { day: "Monday", opens: "08:00", closes: "18:00" },
          { opens: "08:10", closes: "08:00" },
          { day: "Funday", closes: "12:00" },
        ],
      }),
    );
    expect(errors["openingHours[1].day"]).toEqual(["Required."]);
    expect(errors["openingHours[1].opens"]).toEqual([GridMessage]);
    expect(errors["openingHours[1].closes"]).toEqual(["Must be after openingHours[1].opens."]);
    expect(errors["openingHours[2].day"]).toEqual(["Must be one of: Monday, Tuesday, Wednesday, Thursday, Friday, Saturday, Sunday."]);
    expect(errors["openingHours[2].opens"]).toEqual(["Required."]);
    expect(Object.keys(errors).some((k) => k.startsWith("openingHours[0]"))).toBe(false);
  });

  it("have at most seven opening hours items, and at least one", async () => {
    const eight = Array.from({ length: 8 }, () => hours[0]);
    expect(await errorsOf(() => resources.setOpeningHours("user1", 1, { openingHours: eight }))).toEqual({
      openingHours: ["Can have at most 7 items, one per day."],
    });
    expect(await errorsOf(() => resources.setOpeningHours("user1", 1, { openingHours: [] }))).toEqual({ openingHours: ["Required."] });
    expect(await errorsOf(() => resources.setOpeningHours("user1", 1, { openingHours: "Monday" }))).toEqual({ openingHours: ["Must be a list."] });
  });

  it("need a date and times for a slot check", async () => {
    expect(await errorsOf(() => resources.check(1, { startTime: "10:00", endTime: "09:00" }))).toEqual({
      date: ["Required."],
      endTime: ["Must be after startTime."],
    });
    expect(await errorsOf(() => resources.check(1, { date: Tuesday, startTime: "09:10", endTime: "09:50", excludeBookingId: "4" }))).toEqual({});
  });

  it("check the list filters", async () => {
    expect(await errorsOf(() => resources.list({ resourceTypeId: "x", isActive: "maybe", minCapacity: "501" }))).toEqual({
      resourceTypeId: ["Must be a number."],
      isActive: ["Must be true or false."],
      minCapacity: ["Must be between 1 and 500."],
    });
    expect(await errorsOf(() => resources.schedule(1, { date: "tomorrow" }))).toEqual({ date: ["Must be a date in the form yyyy-mm-dd."] });
  });

  it("need a code and a name for a resource type", async () => {
    expect(await errorsOf(() => types.create("user1", { name: "" }))).toEqual({ code: ["Required."], name: ["Required."] });
    expect(await errorsOf(() => types.create("user1", { code: "ROOM", name: "Meeting room" }))).toEqual({});
  });
});

describe("series requests", () => {
  it("need their rule", async () => {
    expect(await errorsOf(() => series.create("user1", { ...standUp, frequency: undefined, firstDate: undefined, until: undefined }))).toEqual({
      frequency: ["Required."],
      firstDate: ["Required."],
      until: ["Required."],
    });
  });

  it("cannot end before they start or repeat too rarely", async () => {
    expect(await errorsOf(() => series.create("user1", { ...standUp, firstDate: Wednesday, until: Tuesday, interval: 13 }))).toEqual({
      until: ["Must be on or after firstDate."],
      interval: ["Must be between 1 and 12."],
    });
  });

  it("take days of the week only for a weekly series, each once", async () => {
    expect(await errorsOf(() => series.create("user1", { ...standUp, frequency: "Daily", daysOfWeek: ["Monday"] }))).toEqual({
      daysOfWeek: ["Can only be given for a weekly series."],
    });
    expect(await errorsOf(() => series.create("user1", { ...standUp, daysOfWeek: ["Monday", "Monday"] }))).toEqual({
      daysOfWeek: ["Must not repeat an item."],
    });
    expect(await errorsOf(() => series.create("user1", { ...standUp, daysOfWeek: ["Mon"] }))).toEqual({ daysOfWeek: ["Must contain days of the week."] });
    expect(await errorsOf(() => series.preview({ ...standUp, daysOfWeek: [] }))).toEqual({});
  });

  it("need a known frequency and conflict mode", async () => {
    expect(await errorsOf(() => series.create("user1", { ...standUp, frequency: "Monthly", conflictMode: "Some" }))).toEqual({
      frequency: ["Must be one of: Daily, Weekly."],
      conflictMode: ["Must be one of: BookAvailable, AllOrNothing."],
    });
  });

  it("check the list filters and the cancellation reason", async () => {
    expect(await errorsOf(() => series.list({ status: "Open", bookedBy: "u".repeat(101) }))).toEqual({
      status: ["Must be one of: Active, Cancelled."],
      bookedBy: ["Must be at most 100 characters."],
    });
    expect(await errorsOf(() => series.cancel("user1", 1, { reason: "x".repeat(501) }))).toEqual({ reason: ["Must be at most 500 characters."] });
  });
});

describe("free slot searches", () => {
  it.each([
    [undefined, "Required."],
    ["10", "Must be between 15 and 1440."],
    ["50", "Must be a multiple of 15."],
    ["1445", "Must be between 15 and 1440."],
  ])("need a duration on the grid: %s gives %s", async (minutes, error) => {
    const errors = await errorsOf(() => availability.search({ resourceTypeId: "1", date: Tuesday, durationMinutes: minutes }));
    expect(errors["durationMinutes"]).toEqual([error]);
  });

  it("can be limited to part of the day", async () => {
    expect(await errorsOf(() => availability.search({ resourceTypeId: "1", date: Tuesday, durationMinutes: "60", from: "14:00", to: "12:00" }))).toEqual({
      to: ["Must be after from."],
    });
    expect(await errorsOf(() => availability.search({ resourceTypeId: "1", date: Tuesday, durationMinutes: "60", attendees: "4", from: "12:00", to: "14:00" }))).toEqual(
      {},
    );
    expect(await errorsOf(() => availability.search({ resourceTypeId: "1", date: Tuesday, durationMinutes: "60", from: "12:10" }))).toEqual({
      from: [GridMessage],
    });
  });

  it("look at most sixty days ahead for the next slot", async () => {
    expect(await errorsOf(() => availability.next({ resourceTypeId: "1", durationMinutes: "60", days: "61" }))).toEqual({ days: ["Must be between 1 and 60."] });
    expect(await errorsOf(() => availability.next({ durationMinutes: "60" }))).toEqual({ resourceTypeId: ["Required."] });
  });
});

describe("conflict filters", () => {
  it("are checked", async () => {
    expect(await errorsOf(() => conflicts.list({ seriesId: "-1", from: Wednesday, to: Tuesday }))).toEqual({
      seriesId: ["Must be a positive number."],
      to: ["Must be on or after from."],
    });
  });
});
