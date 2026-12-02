import type { Booking, BookingStatus } from "../domain/bookings/booking.js";
import type { ConflictRejection } from "../domain/bookings/conflict-rejection.js";
import type { DateOnly } from "../domain/common/dates.js";
import { NotFoundError } from "../domain/common/errors.js";
import type { Resource } from "../domain/resources/resource.js";
import type { ResourceType } from "../domain/resources/resource-type.js";
import type { SiteTime } from "../domain/scheduling/site-time.js";
import type { TimeRange } from "../domain/scheduling/time-range.js";
import type { BookingSeries, SeriesStatus } from "../domain/series/booking-series.js";
import type { AuditRepositories } from "./audit/audit-service.js";
import type { PageRequest, Paged } from "./common/paging.js";
import type { UnitOfWork } from "./common/ports.js";

export interface ResourceTypeFilter extends PageRequest {
  search?: string | undefined;
}

export interface ResourceTypeRepository {
  get(id: number): ResourceType | undefined;
  codeTaken(code: string): boolean;
  list(filter: ResourceTypeFilter): Paged<ResourceType>;
  add(type: ResourceType): ResourceType;
}

export interface ResourceFilter extends PageRequest {
  search?: string | undefined;
  resourceTypeId?: number | undefined;
  isActive?: boolean | undefined;
  minCapacity?: number | undefined;
}

export interface ResourceRepository {
  get(id: number): Resource | undefined;
  codeTaken(code: string): boolean;
  list(filter: ResourceFilter): Paged<Resource>;
  /** Active resources of the type that hold at least <attendees>. */
  bookable(resourceTypeId: number, attendees: number): Resource[];
  countByType(resourceTypeIds: readonly number[]): Map<number, number>;
  codes(ids: readonly number[]): Map<number, string>;
  typeCodes(resourceTypeIds: readonly number[]): Map<number, string>;
  add(resource: Resource): Resource;
}

export interface BookingFilter extends PageRequest {
  resourceId?: number | undefined;
  resourceTypeId?: number | undefined;
  seriesId?: number | undefined;
  status?: BookingStatus | undefined;
  bookedBy?: string | undefined;
  search?: string | undefined;
  from?: DateOnly | undefined;
  to?: DateOnly | undefined;
}

export interface BookingRepository {
  get(id: number): Booking | undefined;
  /** Confirmed bookings of the resource that can clash with <from>–<to> once the buffer is added, by start. */
  near(resourceId: number, from: SiteTime, to: SiteTime, bufferMinutes: number): Booking[];
  nearMany(resourceIds: readonly number[], from: SiteTime, to: SiteTime, maxBufferMinutes: number): Map<number, TimeRange[]>;
  upcoming(resourceId: number, now: SiteTime): Booking[];
  ofSeries(seriesId: number): Booking[];
  list(filter: BookingFilter): Paged<Booking>;
  add(booking: Booking): Booking;
}

export interface SeriesFilter extends PageRequest {
  resourceId?: number | undefined;
  status?: SeriesStatus | undefined;
  bookedBy?: string | undefined;
}

export interface SeriesRepository {
  get(id: number): BookingSeries | undefined;
  list(filter: SeriesFilter): Paged<BookingSeries>;
  add(series: BookingSeries): BookingSeries;
}

export interface ConflictFilter extends PageRequest {
  resourceId?: number | undefined;
  seriesId?: number | undefined;
  requestedBy?: string | undefined;
  from?: DateOnly | undefined;
  to?: DateOnly | undefined;
}

export interface ConflictRejectionRepository {
  get(id: number): ConflictRejection | undefined;
  ofSeries(seriesId: number): ConflictRejection[];
  list(filter: ConflictFilter): Paged<ConflictRejection>;
  add(rejection: ConflictRejection): ConflictRejection;
}

export interface Repositories extends AuditRepositories {
  resourceTypes: ResourceTypeRepository;
  resources: ResourceRepository;
  bookings: BookingRepository;
  series: SeriesRepository;
  conflicts: ConflictRejectionRepository;
}

export type AppUnitOfWork = UnitOfWork<Repositories>;

export function found<T>(value: T | undefined, entityName: string, id: number): T {
  if (value === undefined) {
    throw new NotFoundError(entityName, id);
  }
  return value;
}
