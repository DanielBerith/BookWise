import type { DomainEvent } from "../common/entity.js";

export interface BookingCreated extends DomainEvent {
  readonly type: "BookingCreated";
  readonly bookingId: number;
  readonly resourceId: number;
  readonly seriesId: number | null;
  readonly start: string;
  readonly end: string;
  readonly bookedBy: string;
}

export interface BookingCancelled extends DomainEvent {
  readonly type: "BookingCancelled";
  readonly bookingId: number;
  readonly resourceId: number;
  readonly seriesId: number | null;
  readonly start: string;
  readonly end: string;
  readonly cancelledBy: string;
  readonly reason: string | null;
}

export interface BookingConflictRejected extends DomainEvent {
  readonly type: "BookingConflictRejected";
  readonly rejectionId: number;
  readonly resourceId: number;
  readonly start: string;
  readonly end: string;
  readonly requestedBy: string;
  readonly conflictingBookingIds: readonly number[];
}
