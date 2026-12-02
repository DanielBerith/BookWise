import { addDays, type DateOnly } from "../common/dates.js";
import { BusinessRuleError } from "../common/errors.js";
import { SlotChecker, type SlotCheck } from "../bookings/slot-checker.js";
import type { Resource } from "../resources/resource.js";
import type { BookedSlot } from "../scheduling/conflict-detector.js";
import { dateAt, minutesOf, type SiteTime, type TimeOfDay } from "../scheduling/site-time.js";
import { TimeRange } from "../scheduling/time-range.js";
import type { RecurrenceRule } from "./recurrence-rule.js";

/** Skipped means the resource is closed that day, which does not count as a problem. */
export const OccurrenceOutcomes = ["Booked", "Conflict", "Unavailable", "Skipped"] as const;
export type OccurrenceOutcome = (typeof OccurrenceOutcomes)[number];

export class OccurrencePlan {
  readonly date: DateOnly;
  readonly range: TimeRange;
  readonly outcome: OccurrenceOutcome;
  readonly check: SlotCheck;

  constructor(date: DateOnly, range: TimeRange, outcome: OccurrenceOutcome, check: SlotCheck) {
    this.date = date;
    this.range = range;
    this.outcome = outcome;
    this.check = check;
  }

  get isProblem(): boolean {
    return this.outcome === "Conflict" || this.outcome === "Unavailable";
  }

  get code(): string | null {
    return this.outcome === "Booked" ? null : this.check.code;
  }

  get message(): string | null {
    return this.outcome === "Booked" ? null : this.check.message;
  }
}

/** Rules shared by every occurrence fail the whole series. Free occurrences are held, so a series never clashes with itself. */
export const SeriesPlanner = {
  plan(
    resource: Resource,
    rule: RecurrenceRule,
    startTime: TimeOfDay,
    endTime: TimeOfDay,
    attendees: number,
    booked: Iterable<BookedSlot>,
    now: SiteTime,
  ): OccurrencePlan[] {
    ensureSameForEveryOccurrence(resource, rule, startTime, endTime, attendees, now);
    const held = [...booked];
    const plans: OccurrencePlan[] = [];
    for (const date of rule.dates()) {
      const range = TimeRange.on(date, startTime, endTime);
      const check = SlotChecker.check(resource, range, attendees, held, now);
      const outcome = outcomeOf(check);
      if (outcome === "Booked") {
        held.push({ bookingId: 0, range });
      }
      plans.push(new OccurrencePlan(date, range, outcome, check));
    }
    return plans;
  },
};

function outcomeOf(check: SlotCheck): OccurrenceOutcome {
  switch (check.problem) {
    case "None":
      return "Booked";
    case "Conflict":
      return "Conflict";
    case "Closed":
      return "Skipped";
    default:
      return "Unavailable";
  }
}

function ensureSameForEveryOccurrence(resource: Resource, rule: RecurrenceRule, startTime: TimeOfDay, endTime: TimeOfDay, attendees: number, now: SiteTime): void {
  resource.ensureActive();
  if (minutesOf(endTime) <= minutesOf(startTime)) {
    throw new BusinessRuleError("invalid_time_range", "The end time must be after the start time.");
  }
  const first = SlotChecker.check(resource, TimeRange.on(rule.firstDate, startTime, endTime), attendees, [], now);
  if (first.problem === "NotOnGrid" || first.problem === "OverCapacity") {
    SlotChecker.ensureNoRuleBroken(first);
  }
  const today = dateAt(now);
  if (rule.firstDate < today) {
    throw new BusinessRuleError("in_past", `The first date ${rule.firstDate} has already passed.`);
  }
  if (rule.until > addDays(today, SlotChecker.maxDaysAhead)) {
    throw new BusinessRuleError("too_far_ahead", `Bookings can be made at most ${SlotChecker.maxDaysAhead} days ahead.`);
  }
}
