import { Booking, type BookingDetails } from "../bookings/booking.js";
import type { DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { StatusTransitions } from "../common/status-transitions.js";
import type { Resource } from "../resources/resource.js";
import type { DayOfWeek, SiteTime, TimeOfDay } from "../scheduling/site-time.js";
import { TimeRange } from "../scheduling/time-range.js";
import { RecurrenceRule, type Frequency } from "./recurrence-rule.js";
import type { OccurrenceOutcome, OccurrencePlan } from "./series-planner.js";

export const SeriesStatuses = ["Active", "Cancelled"] as const;
export type SeriesStatus = (typeof SeriesStatuses)[number];

const transitions = new StatusTransitions<SeriesStatus>("Series", SeriesStatuses).allow("Active", "Cancelled");

export interface SeriesOccurrence {
  readonly date: DateOnly;
  readonly outcome: OccurrenceOutcome;
  readonly code: string | null;
  readonly message: string | null;
}

export interface SeriesCancellation {
  cancelled: Booking[];
  kept: Booking[];
}

export interface SeriesState {
  id: number;
  version: number;
  resourceId: number;
  title: string;
  attendees: number;
  notes: string | null;
  frequency: Frequency;
  interval: number;
  days: DayOfWeek[];
  firstDate: DateOnly;
  until: DateOnly;
  startTime: TimeOfDay;
  endTime: TimeOfDay;
  bookedBy: string;
  status: SeriesStatus;
  createdAt: Date;
  cancelledBy: string | null;
  cancelledAt: Date | null;
  cancellationReason: string | null;
  occurrences: SeriesOccurrence[];
}

export class BookingSeries extends AggregateRoot {
  static readonly Transitions = transitions;

  readonly resourceId: number;
  readonly title: string;
  readonly attendees: number;
  readonly notes: string | null;
  readonly rule: RecurrenceRule;
  readonly startTime: TimeOfDay;
  readonly endTime: TimeOfDay;
  readonly bookedBy: string;
  readonly createdAt: Date;
  readonly occurrences: readonly SeriesOccurrence[];
  #state: SeriesState;

  private constructor(state: SeriesState) {
    super(state.id, state.version);
    this.resourceId = state.resourceId;
    this.title = state.title;
    this.attendees = state.attendees;
    this.notes = state.notes;
    this.rule = new RecurrenceRule(state.frequency, state.interval, state.firstDate, state.until, state.frequency === "Weekly" ? state.days : null);
    this.startTime = state.startTime;
    this.endTime = state.endTime;
    this.bookedBy = state.bookedBy;
    this.createdAt = state.createdAt;
    this.occurrences = state.occurrences.map((o) => ({ ...o }));
    this.#state = { ...state };
  }

  static create(
    resource: Resource,
    rule: RecurrenceRule,
    startTime: TimeOfDay,
    endTime: TimeOfDay,
    details: BookingDetails,
    plans: readonly OccurrencePlan[],
    bookedBy: string,
    now: Date,
  ): BookingSeries {
    if (!plans.some((p) => p.outcome === "Booked")) {
      throw new BusinessRuleError("no_free_occurrences", "None of the occurrences of the series can be booked.");
    }
    return new BookingSeries({
      id: 0,
      version: 0,
      resourceId: resource.id,
      title: Guard.text(details.title, "Title", Booking.TitleMaxLength),
      attendees: details.attendees,
      notes: Guard.optionalText(details.notes, "Notes", Booking.NotesMaxLength),
      frequency: rule.frequency,
      interval: rule.interval,
      days: [...rule.days],
      firstDate: rule.firstDate,
      until: rule.until,
      startTime,
      endTime,
      bookedBy: Guard.text(bookedBy, "Booked by", Booking.ActorMaxLength),
      status: "Active",
      createdAt: now,
      cancelledBy: null,
      cancelledAt: null,
      cancellationReason: null,
      occurrences: plans.map((p) => ({ date: p.date, outcome: p.outcome, code: p.code, message: p.message })),
    });
  }

  static restore(state: SeriesState): BookingSeries {
    return new BookingSeries(state);
  }

  get status(): SeriesStatus {
    return this.#state.status;
  }

  get cancelledBy(): string | null {
    return this.#state.cancelledBy;
  }

  get cancelledAt(): Date | null {
    return this.#state.cancelledAt;
  }

  get cancellationReason(): string | null {
    return this.#state.cancellationReason;
  }

  get allowedTransitions(): SeriesStatus[] {
    return transitions.allowedFrom(this.#state.status);
  }

  countOf(outcome: OccurrenceOutcome): number {
    return this.occurrences.filter((o) => o.outcome === outcome).length;
  }

  rangeOn(date: DateOnly): TimeRange {
    return TimeRange.on(date, this.startTime, this.endTime);
  }

  /** A booking for every occurrence planned as free. The series must have been saved, so the bookings carry its id. */
  bookOccurrences(resource: Resource, plans: readonly OccurrencePlan[], now: Date): Booking[] {
    if (this.isNew) {
      throw new Error("Save the series before booking its occurrences.");
    }
    const details: BookingDetails = { title: this.title, attendees: this.attendees, notes: this.notes };
    return plans.filter((p) => p.outcome === "Booked").map((p) => Booking.create(resource, p.range, details, this.bookedBy, now, this.id));
  }

  /** Bookings past their cut-off that have not ended are kept and reported. */
  cancel(bookings: readonly Booking[], cancelledBy: string, reason: string | null, now: SiteTime, at: Date): SeriesCancellation {
    transitions.ensureCanTransition(this.#state.status, "Cancelled");
    this.#state.status = "Cancelled";
    this.#state.cancelledBy = Guard.text(cancelledBy, "Cancelled by", Booking.ActorMaxLength);
    this.#state.cancelledAt = at;
    this.#state.cancellationReason = Guard.optionalText(reason, "Reason", Booking.ReasonMaxLength);
    const result: SeriesCancellation = { cancelled: [], kept: [] };
    const mine = bookings.filter((b) => b.seriesId === this.id && b.status === "Confirmed").sort((a, b) => a.start - b.start);
    for (const booking of mine) {
      if (booking.canChange(now)) {
        booking.cancel(cancelledBy, this.#state.cancellationReason ?? "Series cancelled", now, at);
        result.cancelled.push(booking);
      } else if (!booking.hasEnded(now)) {
        result.kept.push(booking);
      }
    }
    return result;
  }
}
