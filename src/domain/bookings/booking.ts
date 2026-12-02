import type { DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { StatusTransitions } from "../common/status-transitions.js";
import type { Resource } from "../resources/resource.js";
import { dateAt, formatSiteTime, type SiteTime } from "../scheduling/site-time.js";
import { TimeRange } from "../scheduling/time-range.js";
import type { BookingCancelled, BookingCreated } from "./booking-events.js";
import { CancellationPolicy } from "./cancellation-policy.js";

export const BookingStatuses = ["Confirmed", "Cancelled"] as const;
export type BookingStatus = (typeof BookingStatuses)[number];

const transitions = new StatusTransitions<BookingStatus>("Booking", BookingStatuses).allow("Confirmed", "Cancelled");

export interface BookingDetails {
  title: string;
  attendees: number;
  notes: string | null;
}

export interface BookingState extends BookingDetails {
  id: number;
  version: number;
  resourceId: number;
  seriesId: number | null;
  occurrenceDate: DateOnly | null;
  start: SiteTime;
  end: SiteTime;
  cancellationCutoffHours: number;
  status: BookingStatus;
  bookedBy: string;
  createdAt: Date;
  cancelledBy: string | null;
  cancelledAt: Date | null;
  cancellationReason: string | null;
}

/** A booking keeps the cut-off its resource had when it was made, so later changes to the resource leave it alone. */
export class Booking extends AggregateRoot {
  static readonly Transitions = transitions;
  static readonly TitleMaxLength = 150;
  static readonly NotesMaxLength = 500;
  static readonly ReasonMaxLength = 500;
  static readonly ActorMaxLength = 100;

  readonly resourceId: number;
  readonly seriesId: number | null;
  /** The date of the series occurrence the booking was made for; it stays the same if the booking is moved. */
  readonly occurrenceDate: DateOnly | null;
  readonly cancellationCutoffHours: number;
  readonly bookedBy: string;
  readonly createdAt: Date;
  #state: BookingState;

  private constructor(state: BookingState) {
    super(state.id, state.version);
    this.resourceId = state.resourceId;
    this.seriesId = state.seriesId;
    this.occurrenceDate = state.occurrenceDate;
    this.cancellationCutoffHours = state.cancellationCutoffHours;
    this.bookedBy = state.bookedBy;
    this.createdAt = state.createdAt;
    this.#state = { ...state };
  }

  static create(resource: Resource, range: TimeRange, details: BookingDetails, bookedBy: string, now: Date, seriesId: number | null = null): Booking {
    resource.ensureActive();
    resource.ensureFits(details.attendees);
    const booking = new Booking({
      id: 0,
      version: 0,
      resourceId: resource.id,
      seriesId,
      occurrenceDate: seriesId === null ? null : range.date,
      start: range.start,
      end: range.end,
      ...checked(details),
      cancellationCutoffHours: resource.cancellationCutoffHours,
      status: "Confirmed",
      bookedBy: Guard.text(bookedBy, "Booked by", Booking.ActorMaxLength),
      createdAt: now,
      cancelledBy: null,
      cancelledAt: null,
      cancellationReason: null,
    });
    booking.raise(
      (): BookingCreated => ({
        type: "BookingCreated",
        bookingId: booking.id,
        resourceId: booking.resourceId,
        seriesId: booking.seriesId,
        start: formatSiteTime(booking.start),
        end: formatSiteTime(booking.end),
        bookedBy: booking.bookedBy,
        occurredAt: now,
      }),
    );
    return booking;
  }

  static restore(state: BookingState): Booking {
    return new Booking(state);
  }

  get start(): SiteTime {
    return this.#state.start;
  }

  get end(): SiteTime {
    return this.#state.end;
  }

  get range(): TimeRange {
    return new TimeRange(this.#state.start, this.#state.end);
  }

  get date(): DateOnly {
    return dateAt(this.#state.start);
  }

  get title(): string {
    return this.#state.title;
  }

  get attendees(): number {
    return this.#state.attendees;
  }

  get notes(): string | null {
    return this.#state.notes;
  }

  get status(): BookingStatus {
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

  get cancellationDeadline(): SiteTime {
    return CancellationPolicy.deadline(this.#state.start, this.cancellationCutoffHours);
  }

  get allowedTransitions(): BookingStatus[] {
    return transitions.allowedFrom(this.#state.status);
  }

  canChange(now: SiteTime): boolean {
    return this.#state.status === "Confirmed" && CancellationPolicy.canChange(this.#state.start, this.cancellationCutoffHours, now);
  }

  hasEnded(now: SiteTime): boolean {
    return this.#state.end <= now;
  }

  /** The new time must have been checked as free, leaving this booking out. Allowed until the cut-off of the current time. */
  change(resource: Resource, range: TimeRange, details: BookingDetails, now: SiteTime): void {
    this.ensureChangeable(now);
    resource.ensureActive();
    resource.ensureFits(details.attendees);
    Object.assign(this.#state, { start: range.start, end: range.end, ...checked(details) });
  }

  cancel(cancelledBy: string, reason: string | null, now: SiteTime, at: Date): void {
    transitions.ensureCanTransition(this.#state.status, "Cancelled");
    CancellationPolicy.ensureCanChange(this.#state.start, this.cancellationCutoffHours, now);
    this.#state.status = "Cancelled";
    this.#state.cancelledBy = Guard.text(cancelledBy, "Cancelled by", Booking.ActorMaxLength);
    this.#state.cancelledAt = at;
    this.#state.cancellationReason = Guard.optionalText(reason, "Reason", Booking.ReasonMaxLength);
    const event: BookingCancelled = {
      type: "BookingCancelled",
      bookingId: this.id,
      resourceId: this.resourceId,
      seriesId: this.seriesId,
      start: formatSiteTime(this.#state.start),
      end: formatSiteTime(this.#state.end),
      cancelledBy: this.#state.cancelledBy,
      reason: this.#state.cancellationReason,
      occurredAt: at,
    };
    this.raise(() => event);
  }

  ensureChangeable(now: SiteTime): void {
    if (this.#state.status !== "Confirmed") {
      throw new BusinessRuleError("booking_not_confirmed", `Booking ${this.id} is ${this.#state.status} and cannot be changed.`);
    }
    CancellationPolicy.ensureCanChange(this.#state.start, this.cancellationCutoffHours, now);
  }
}

function checked(details: BookingDetails): BookingDetails {
  return {
    title: Guard.text(details.title, "Title", Booking.TitleMaxLength),
    attendees: details.attendees,
    notes: Guard.optionalText(details.notes, "Notes", Booking.NotesMaxLength),
  };
}
