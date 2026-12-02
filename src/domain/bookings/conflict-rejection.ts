import type { DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";
import { dateAt, formatSiteTime, type SiteTime } from "../scheduling/site-time.js";
import type { BookingConflictRejected } from "./booking-events.js";
import type { SlotCheck } from "./slot-checker.js";

export interface ConflictRejectionState {
  id: number;
  version: number;
  resourceId: number;
  seriesId: number | null;
  start: SiteTime;
  end: SiteTime;
  title: string;
  requestedBy: string;
  conflictingBookingIds: number[];
  message: string;
  rejectedAt: Date;
}

/** Kept for follow-up, such as a later waitlist. Requests turned down for any other reason are not recorded. */
export class ConflictRejection extends AggregateRoot {
  static readonly MessageMaxLength = 300;

  readonly resourceId: number;
  readonly seriesId: number | null;
  readonly start: SiteTime;
  readonly end: SiteTime;
  readonly title: string;
  readonly requestedBy: string;
  readonly conflictingBookingIds: readonly number[];
  readonly message: string;
  readonly rejectedAt: Date;

  private constructor(state: ConflictRejectionState) {
    super(state.id, state.version);
    this.resourceId = state.resourceId;
    this.seriesId = state.seriesId;
    this.start = state.start;
    this.end = state.end;
    this.title = state.title;
    this.requestedBy = state.requestedBy;
    this.conflictingBookingIds = [...state.conflictingBookingIds];
    this.message = state.message;
    this.rejectedAt = state.rejectedAt;
  }

  static create(resourceId: number, check: SlotCheck, title: string, requestedBy: string, now: Date, seriesId: number | null = null): ConflictRejection {
    if (check.problem !== "Conflict") {
      throw new RangeError("Only a clash with other bookings is recorded as a conflict.");
    }
    const message = check.message ?? "";
    const rejection = new ConflictRejection({
      id: 0,
      version: 0,
      resourceId,
      seriesId,
      start: check.range.start,
      end: check.range.end,
      title: title.trim(),
      requestedBy,
      conflictingBookingIds: check.conflictingBookingIds,
      message: message.slice(0, ConflictRejection.MessageMaxLength),
      rejectedAt: now,
    });
    rejection.raise(
      (): BookingConflictRejected => ({
        type: "BookingConflictRejected",
        rejectionId: rejection.id,
        resourceId,
        start: formatSiteTime(rejection.start),
        end: formatSiteTime(rejection.end),
        requestedBy,
        conflictingBookingIds: rejection.conflictingBookingIds,
        occurredAt: now,
      }),
    );
    return rejection;
  }

  static restore(state: ConflictRejectionState): ConflictRejection {
    return new ConflictRejection(state);
  }

  get date(): DateOnly {
    return dateAt(this.start);
  }
}
