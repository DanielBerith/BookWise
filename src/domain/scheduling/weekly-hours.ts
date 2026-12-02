import type { DateOnly } from "../common/dates.js";
import { BusinessRuleError } from "../common/errors.js";
import { dayIndex, dayOfWeek, DaysOfWeek, minutesOf, SlotGrid, type DayOfWeek, type TimeOfDay } from "./site-time.js";
import { TimeRange } from "./time-range.js";

export interface OpeningHours {
  readonly day: DayOfWeek;
  readonly opens: TimeOfDay;
  readonly closes: TimeOfDay;
}

export const WeeklyHours = {
  /** Returns the week ordered from Monday to Sunday. */
  validate(hours: readonly OpeningHours[]): OpeningHours[] {
    for (const day of hours) {
      if (!DaysOfWeek.includes(day.day)) {
        throw new BusinessRuleError("invalid_opening_day", "The day of the week is not valid.");
      }
    }
    const week = [...hours].sort((a, b) => dayIndex(a.day) - dayIndex(b.day)).map((h) => ({ day: h.day, opens: h.opens, closes: h.closes }));
    if (week.length === 0) {
      throw new BusinessRuleError("no_opening_hours", "A resource needs opening hours on at least one day.");
    }
    const repeated = week.find((h, i) => i > 0 && week[i - 1]?.day === h.day);
    if (repeated) {
      throw new BusinessRuleError("duplicate_opening_day", `${repeated.day} has more than one set of opening hours.`);
    }
    for (const day of week) {
      if (minutesOf(day.closes) <= minutesOf(day.opens)) {
        throw new BusinessRuleError("invalid_opening_hours", `On ${day.day} the closing time must be after the opening time.`);
      }
      if (!SlotGrid.isTimeOnGrid(day.opens) || !SlotGrid.isTimeOnGrid(day.closes)) {
        throw new BusinessRuleError("opening_hours_not_on_grid", `On ${day.day} the opening hours must be on a quarter of an hour.`);
      }
    }
    return week;
  },

  on(hours: readonly OpeningHours[], date: DateOnly): OpeningHours | undefined {
    const day = dayOfWeek(date);
    return hours.find((h) => h.day === day);
  },

  openOn(hours: readonly OpeningHours[], date: DateOnly): TimeRange | null {
    const day = WeeklyHours.on(hours, date);
    return day ? TimeRange.on(date, day.opens, day.closes) : null;
  },
};
