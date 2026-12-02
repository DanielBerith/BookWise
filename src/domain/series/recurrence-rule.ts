import { addDays, daysBetween, type DateOnly } from "../common/dates.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { dayIndex, dayOfWeek, DaysOfWeek, type DayOfWeek } from "../scheduling/site-time.js";

export const Frequencies = ["Daily", "Weekly"] as const;
export type Frequency = (typeof Frequencies)[number];

export class RecurrenceRule {
  static readonly MaxInterval = 12;
  static readonly MaxSpanDays = 365;

  readonly frequency: Frequency;
  readonly interval: number;
  readonly firstDate: DateOnly;
  readonly until: DateOnly;
  readonly days: readonly DayOfWeek[];

  constructor(frequency: Frequency, interval: number, firstDate: DateOnly, until: DateOnly, days: readonly DayOfWeek[] | null = null) {
    if (!Frequencies.includes(frequency)) {
      throw new BusinessRuleError("invalid_frequency", "The frequency must be Daily or Weekly.");
    }
    Guard.range(interval, "Interval", 1, RecurrenceRule.MaxInterval);
    if (until < firstDate) {
      throw new BusinessRuleError("invalid_series_end", "The end date of a series cannot be before its first date.");
    }
    if (daysBetween(firstDate, until) > RecurrenceRule.MaxSpanDays) {
      throw new BusinessRuleError("series_too_long", `A series can run for at most ${RecurrenceRule.MaxSpanDays} days.`);
    }
    const chosen = [...(days ?? [])];
    if (frequency === "Daily" && chosen.length > 0) {
      throw new BusinessRuleError("days_not_allowed", "Days of the week can only be chosen for a weekly series.");
    }
    if (new Set(chosen).size !== chosen.length) {
      throw new BusinessRuleError("duplicate_days", "A day of the week can only be chosen once.");
    }
    if (chosen.some((d) => !DaysOfWeek.includes(d))) {
      throw new BusinessRuleError("invalid_opening_day", "The day of the week is not valid.");
    }
    this.frequency = frequency;
    this.interval = interval;
    this.firstDate = firstDate;
    this.until = until;
    this.days = frequency === "Daily" ? [] : chosen.length === 0 ? [dayOfWeek(firstDate)] : chosen.sort((a, b) => dayIndex(a) - dayIndex(b));
  }

  dates(): DateOnly[] {
    const dates: DateOnly[] = [];
    if (this.frequency === "Daily") {
      for (let date = this.firstDate; date <= this.until; date = addDays(date, this.interval)) {
        dates.push(date);
      }
      return dates;
    }
    for (let weekStart = addDays(this.firstDate, -dayIndex(dayOfWeek(this.firstDate))); weekStart <= this.until; weekStart = addDays(weekStart, 7 * this.interval)) {
      for (const day of this.days) {
        const date = addDays(weekStart, dayIndex(day));
        if (date >= this.firstDate && date <= this.until) {
          dates.push(date);
        }
      }
    }
    return dates;
  }

  /** "Every 2 weeks on Monday, Thursday from 2026-03-16 to 2026-06-30". */
  describe(): string {
    const every =
      this.frequency === "Daily"
        ? this.interval === 1
          ? "Every day"
          : `Every ${this.interval} days`
        : `${this.interval === 1 ? "Every week" : `Every ${this.interval} weeks`} on ${this.days.join(", ")}`;
    return `${every} from ${this.firstDate} to ${this.until}`;
  }
}
