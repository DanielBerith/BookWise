import { Booking, type BookingStatus } from "../../domain/bookings/booking.js";
import { ConflictRejection } from "../../domain/bookings/conflict-rejection.js";
import { Resource } from "../../domain/resources/resource.js";
import { ResourceType } from "../../domain/resources/resource-type.js";
import { formatSiteTime, parseSiteTime, type DayOfWeek } from "../../domain/scheduling/site-time.js";
import type { OpeningHours } from "../../domain/scheduling/weekly-hours.js";
import { BookingSeries, type SeriesOccurrence, type SeriesStatus } from "../../domain/series/booking-series.js";
import type { Frequency } from "../../domain/series/recurrence-rule.js";
import type { AggregateMapping } from "./change-tracker.js";
import { bookings, bookingSeries, conflictRejections, resources, resourceTypes } from "./schema.js";

export type ResourceTypeRow = typeof resourceTypes.$inferSelect;
export type ResourceRow = typeof resources.$inferSelect;
export type BookingRow = typeof bookings.$inferSelect;
export type SeriesRow = typeof bookingSeries.$inferSelect;
export type RejectionRow = typeof conflictRejections.$inferSelect;

function iso(moment: Date | null): string | null {
  return moment === null ? null : moment.toISOString();
}

function moment(text: string | null): Date | null {
  return text === null ? null : new Date(text);
}

export const resourceTypeMapping: AggregateMapping<ResourceType> = {
  entityType: "ResourceType",
  table: resourceTypes,
  row: (t) => ({ code: t.code, name: t.name, createdAt: t.createdAt.toISOString() }),
};

export function restoreResourceType(row: ResourceTypeRow): ResourceType {
  return ResourceType.restore({ ...row, createdAt: new Date(row.createdAt) });
}

export const resourceMapping: AggregateMapping<Resource> = {
  entityType: "Resource",
  table: resources,
  row: (r) => ({
    code: r.code,
    name: r.name,
    resourceTypeId: r.resourceTypeId,
    capacity: r.capacity,
    location: r.location,
    bufferMinutes: r.bufferMinutes,
    cancellationCutoffHours: r.cancellationCutoffHours,
    isActive: r.isActive,
    openingHours: r.openingHours.map((h) => ({ day: h.day, opens: h.opens, closes: h.closes })),
    createdAt: r.createdAt.toISOString(),
  }),
};

export function restoreResource(row: ResourceRow): Resource {
  return Resource.restore({ ...row, openingHours: row.openingHours as OpeningHours[], createdAt: new Date(row.createdAt) });
}

export const bookingMapping: AggregateMapping<Booking> = {
  entityType: "Booking",
  table: bookings,
  row: (b) => ({
    resourceId: b.resourceId,
    seriesId: b.seriesId,
    occurrenceDate: b.occurrenceDate,
    start: formatSiteTime(b.start),
    end: formatSiteTime(b.end),
    title: b.title,
    attendees: b.attendees,
    notes: b.notes,
    cancellationCutoffHours: b.cancellationCutoffHours,
    status: b.status,
    bookedBy: b.bookedBy,
    createdAt: b.createdAt.toISOString(),
    cancelledBy: b.cancelledBy,
    cancelledAt: iso(b.cancelledAt),
    cancellationReason: b.cancellationReason,
  }),
};

export function restoreBooking(row: BookingRow): Booking {
  return Booking.restore({
    ...row,
    start: parseSiteTime(row.start),
    end: parseSiteTime(row.end),
    status: row.status as BookingStatus,
    createdAt: new Date(row.createdAt),
    cancelledAt: moment(row.cancelledAt),
  });
}

export const seriesMapping: AggregateMapping<BookingSeries> = {
  entityType: "BookingSeries",
  table: bookingSeries,
  row: (s) => ({
    resourceId: s.resourceId,
    title: s.title,
    attendees: s.attendees,
    notes: s.notes,
    frequency: s.rule.frequency,
    interval: s.rule.interval,
    days: [...s.rule.days],
    firstDate: s.rule.firstDate,
    until: s.rule.until,
    startTime: s.startTime,
    endTime: s.endTime,
    bookedBy: s.bookedBy,
    status: s.status,
    createdAt: s.createdAt.toISOString(),
    cancelledBy: s.cancelledBy,
    cancelledAt: iso(s.cancelledAt),
    cancellationReason: s.cancellationReason,
    occurrences: s.occurrences.map((o) => ({ ...o })),
  }),
};

export function restoreSeries(row: SeriesRow): BookingSeries {
  return BookingSeries.restore({
    ...row,
    frequency: row.frequency as Frequency,
    days: row.days as DayOfWeek[],
    status: row.status as SeriesStatus,
    occurrences: row.occurrences as SeriesOccurrence[],
    createdAt: new Date(row.createdAt),
    cancelledAt: moment(row.cancelledAt),
  });
}

export const rejectionMapping: AggregateMapping<ConflictRejection> = {
  entityType: "ConflictRejection",
  table: conflictRejections,
  row: (r) => ({
    resourceId: r.resourceId,
    seriesId: r.seriesId,
    start: formatSiteTime(r.start),
    end: formatSiteTime(r.end),
    title: r.title,
    requestedBy: r.requestedBy,
    conflictingBookingIds: [...r.conflictingBookingIds],
    message: r.message,
    rejectedAt: r.rejectedAt.toISOString(),
  }),
};

export function restoreRejection(row: RejectionRow): ConflictRejection {
  return ConflictRejection.restore({
    ...row,
    start: parseSiteTime(row.start),
    end: parseSiteTime(row.end),
    rejectedAt: new Date(row.rejectedAt),
  });
}
