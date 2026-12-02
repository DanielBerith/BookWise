import { addDays } from "../common/dates.js";
import { BusinessRuleError } from "../common/errors.js";
import type { Resource } from "../resources/resource.js";
import { ConflictDetector, type BookedSlot } from "../scheduling/conflict-detector.js";
import { dateAt, dayOfWeek, SlotGrid, timeAt, type SiteTime } from "../scheduling/site-time.js";
import type { TimeRange } from "../scheduling/time-range.js";

export const SlotProblems = [
  "None",
  "NotOnGrid",
  "SpansDays",
  "InPast",
  "TooFarAhead",
  "OverCapacity",
  "Closed",
  "OutsideOpeningHours",
  "Conflict",
] as const;
export type SlotProblem = (typeof SlotProblems)[number];

const codes: Record<SlotProblem, string | null> = {
  None: null,
  NotOnGrid: "not_on_grid",
  SpansDays: "spans_days",
  InPast: "in_past",
  TooFarAhead: "too_far_ahead",
  OverCapacity: "over_capacity",
  Closed: "closed",
  OutsideOpeningHours: "outside_opening_hours",
  Conflict: "booking_conflict",
};

export class SlotCheck {
  readonly range: TimeRange;
  readonly problem: SlotProblem;
  readonly message: string | null;
  readonly conflicts: readonly BookedSlot[];

  constructor(range: TimeRange, problem: SlotProblem, message: string | null, conflicts: readonly BookedSlot[] = []) {
    this.range = range;
    this.problem = problem;
    this.message = message;
    this.conflicts = conflicts;
  }

  get isFree(): boolean {
    return this.problem === "None";
  }

  get code(): string | null {
    return codes[this.problem];
  }

  get conflictingBookingIds(): number[] {
    return [...new Set(this.conflicts.map((c) => c.bookingId).filter((id) => id > 0))].sort((a, b) => a - b);
  }
}

/** The rules run in the order of SlotProblems, and the first one that fails is reported. */
export const SlotChecker = {
  maxDaysAhead: 365,

  check(resource: Resource, range: TimeRange, attendees: number, booked: Iterable<BookedSlot>, now: SiteTime): SlotCheck {
    if (!SlotGrid.isOnGrid(range.start) || !SlotGrid.isOnGrid(range.end)) {
      return new SlotCheck(range, "NotOnGrid", "Bookings start and end on a quarter of an hour.");
    }
    if (dateAt(range.end - 1) !== range.date) {
      return new SlotCheck(range, "SpansDays", "A booking must start and end on the same day.");
    }
    if (range.start < now) {
      return new SlotCheck(range, "InPast", `The time ${range.toString()} has already started.`);
    }
    if (range.date > addDays(dateAt(now), SlotChecker.maxDaysAhead)) {
      return new SlotCheck(range, "TooFarAhead", `Bookings can be made at most ${SlotChecker.maxDaysAhead} days ahead.`);
    }
    if (attendees > resource.capacity) {
      return new SlotCheck(range, "OverCapacity", `Resource ${resource.code} holds ${resource.capacity}; ${attendees} were requested.`);
    }
    const open = resource.openOn(range.date);
    if (!open) {
      return new SlotCheck(range, "Closed", `Resource ${resource.code} is closed on ${dayOfWeek(range.date)}s.`);
    }
    if (!open.contains(range)) {
      return new SlotCheck(
        range,
        "OutsideOpeningHours",
        `Resource ${resource.code} is open ${timeAt(open.start)}–${timeAt(open.end)} on ${dayOfWeek(range.date)}s.`,
      );
    }
    const conflicts = ConflictDetector.conflicts(range, booked, resource.bufferMinutes);
    if (conflicts.length > 0) {
      return new SlotCheck(range, "Conflict", describe(range, conflicts, resource.bufferMinutes), conflicts);
    }
    return new SlotCheck(range, "None", null);
  },

  /** Throws for any problem other than a clash with another booking, which callers handle themselves. */
  ensureNoRuleBroken(check: SlotCheck): void {
    if (!check.isFree && check.problem !== "Conflict") {
      throw new BusinessRuleError(check.code ?? "unavailable", check.message ?? "The time cannot be booked.");
    }
  },
};

function describe(range: TimeRange, conflicts: readonly BookedSlot[], bufferMinutes: number): string {
  const overlap = conflicts.find((c) => c.range.overlaps(range));
  if (overlap) {
    return `The time overlaps ${nameOf(overlap)} (${overlap.range.toString()}).`;
  }
  const first = conflicts[0] as BookedSlot;
  return `The time is within the ${bufferMinutes}-minute buffer kept around ${nameOf(first)} (${first.range.toString()}).`;
}

function nameOf(slot: BookedSlot): string {
  return slot.bookingId > 0 ? `booking ${slot.bookingId}` : "another occurrence of the series";
}
