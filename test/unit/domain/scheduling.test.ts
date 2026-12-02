import { describe, expect, it } from "vitest";
import { addMinutes, dayIndex, dayOfWeek, minutesOf, parseSiteTime, SlotGrid, formatSiteTime } from "../../../src/domain/scheduling/site-time.js";
import { TimeRange } from "../../../src/domain/scheduling/time-range.js";
import { WeeklyHours } from "../../../src/domain/scheduling/weekly-hours.js";
import { at, codeOf, days, Monday, range, Saturday, Tuesday, weekdays } from "../support/test-data.js";

describe("TimeRange", () => {
  it("must end after it starts", () => {
    const start = at(Monday, "09:00");
    expect(() => new TimeRange(start, start)).toThrow(RangeError);
    expect(() => new TimeRange(start, addMinutes(start, -15))).toThrow("The end must be after the start.");
  });

  it("knows its date and duration", () => {
    const time = range(Monday, "09:00", "10:30");
    expect(time.date).toBe(Monday);
    expect(time.minutes).toBe(90);
    expect(time.equals(TimeRange.from(at(Monday, "09:00"), 90))).toBe(true);
  });

  it.each([
    ["09:00", "10:00", true],
    ["08:00", "09:15", true],
    ["09:45", "11:00", true],
    ["09:15", "09:45", true],
    ["08:00", "11:00", true],
    ["08:00", "09:00", false],
    ["10:00", "11:00", false],
  ])("overlaps %s–%s: %s, while ranges that only touch do not", (start, end, overlaps) => {
    const booked = range(Monday, "09:00", "10:00");
    const other = range(Monday, start, end);
    expect(booked.overlaps(other)).toBe(overlaps);
    expect(other.overlaps(booked)).toBe(overlaps);
  });

  it("contains ranges inside it, including its edges", () => {
    const open = range(Monday, "08:00", "18:00");
    expect(open.contains(range(Monday, "08:00", "18:00"))).toBe(true);
    expect(open.contains(range(Monday, "12:00", "13:00"))).toBe(true);
    expect(open.contains(range(Monday, "07:45", "09:00"))).toBe(false);
    expect(open.contains(range(Monday, "17:30", "18:15"))).toBe(false);
  });

  it("widens by the minutes on both sides, also across midnight", () => {
    const widened = range(Monday, "09:00", "10:00").widen(15);
    expect(widened.start).toBe(at(Monday, "08:45"));
    expect(widened.end).toBe(at(Monday, "10:15"));
    expect(range(Monday, "23:00", "23:45").widen(30).end).toBe(at(Tuesday, "00:15"));
  });

  it("is shown with its date and times", () => {
    expect(range(Monday, "09:00", "10:30").toString()).toBe("2026-03-16 09:00–10:30");
  });
});

describe("site time", () => {
  it("is written without an offset and read back the same", () => {
    expect(formatSiteTime(at(Monday, "09:15"))).toBe("2026-03-16T09:15:00");
    expect(parseSiteTime("2026-03-16T09:15:00")).toBe(at(Monday, "09:15"));
  });

  it("refuses a time of day in another form", () => {
    expect(minutesOf("23:45")).toBe(1425);
    expect(() => minutesOf("9:00")).toThrow(RangeError);
    expect(() => minutesOf("24:00")).toThrow(RangeError);
  });

  it.each([
    ["Monday", 0],
    ["Wednesday", 2],
    ["Saturday", 5],
    ["Sunday", 6],
  ] as const)("counts %s as day %i from Monday", (day, index) => {
    expect(dayIndex(day)).toBe(index);
  });

  it("knows the day of the week of a date", () => {
    expect(dayOfWeek(Monday)).toBe("Monday");
    expect(dayOfWeek(Saturday)).toBe("Saturday");
  });
});

describe("SlotGrid", () => {
  it.each([
    ["09:00", true],
    ["09:15", true],
    ["09:30", true],
    ["09:45", true],
    ["09:10", false],
    ["09:59", false],
  ])("puts %s on the grid: %s", (time, onGrid) => {
    expect(SlotGrid.isTimeOnGrid(time)).toBe(onGrid);
    expect(SlotGrid.isOnGrid(at(Monday, time))).toBe(onGrid);
  });

  it("takes a time with seconds off the grid", () => {
    expect(SlotGrid.isOnGrid(at(Monday, "09:00") + 30_000)).toBe(false);
    expect(SlotGrid.isOnGrid(at(Monday, "09:00") + 1)).toBe(false);
  });

  it.each([
    ["09:00", "09:00"],
    ["09:01", "09:15"],
    ["09:14", "09:15"],
    ["09:46", "10:00"],
  ])("rounds %s up to %s", (time, expected) => {
    expect(SlotGrid.roundUp(at(Monday, time))).toBe(at(Monday, expected));
  });

  it("rounds up late in the evening to the next day", () => {
    expect(SlotGrid.roundUp(at(Monday, "23:50"))).toBe(at(Tuesday, "00:00"));
  });

  it.each([
    ["09:00", "09:00"],
    ["09:14", "09:00"],
    ["09:59", "09:45"],
  ])("rounds %s down to %s", (time, expected) => {
    expect(SlotGrid.roundDown(at(Monday, time))).toBe(at(Monday, expected));
  });

  it("drops seconds when rounding down", () => {
    expect(SlotGrid.roundDown(at(Monday, "09:15") + 42_000)).toBe(at(Monday, "09:15"));
  });
});

describe("WeeklyHours", () => {
  it("orders a week from Monday to Sunday", () => {
    const week = WeeklyHours.validate(days("09:00", "17:00", "Sunday", "Wednesday", "Monday"));
    expect(week.map((h) => h.day)).toEqual(["Monday", "Wednesday", "Sunday"]);
  });

  it("needs at least one open day", () => {
    expect(codeOf(() => WeeklyHours.validate([]))).toBe("no_opening_hours");
  });

  it("allows one set of hours per day", () => {
    const hours = [...days("08:00", "12:00", "Monday"), ...days("13:00", "17:00", "Monday")];
    expect(codeOf(() => WeeklyHours.validate(hours))).toBe("duplicate_opening_day");
  });

  it.each([
    ["17:00", "09:00"],
    ["09:00", "09:00"],
  ])("refuses hours %s–%s that do not close after they open", (opens, closes) => {
    expect(codeOf(() => WeeklyHours.validate(days(opens, closes, "Monday")))).toBe("invalid_opening_hours");
  });

  it.each([
    ["08:10", "17:00"],
    ["08:00", "17:05"],
  ])("keeps opening hours %s–%s on the quarter-hour grid", (opens, closes) => {
    expect(codeOf(() => WeeklyHours.validate(days(opens, closes, "Monday")))).toBe("opening_hours_not_on_grid");
  });

  it("refuses an unknown day", () => {
    expect(codeOf(() => WeeklyHours.validate([{ day: "Someday" as never, opens: "08:00", closes: "17:00" }]))).toBe("invalid_opening_day");
  });

  it("gives a date the hours of its day of the week", () => {
    const week = WeeklyHours.validate(weekdays());
    expect(WeeklyHours.on(week, Monday)?.day).toBe("Monday");
    expect(WeeklyHours.on(week, Saturday)).toBeUndefined();
    expect(WeeklyHours.openOn(week, Monday)?.equals(range(Monday, "08:00", "18:00"))).toBe(true);
    expect(WeeklyHours.openOn(week, Saturday)).toBeNull();
  });
});
