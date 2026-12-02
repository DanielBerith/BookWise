import { and, asc, count, desc, eq, gt, gte, inArray, lt, or, type SQL } from "drizzle-orm";
import { paged, pageWindow, type Paged } from "../../application/common/paging.js";
import type {
  BookingFilter,
  BookingRepository,
  ConflictFilter,
  ConflictRejectionRepository,
  Repositories,
  ResourceFilter,
  ResourceRepository,
  ResourceTypeFilter,
  ResourceTypeRepository,
  SeriesFilter,
  SeriesRepository,
} from "../../application/repositories.js";
import type { Booking } from "../../domain/bookings/booking.js";
import type { ConflictRejection } from "../../domain/bookings/conflict-rejection.js";
import { addDays, type DateOnly } from "../../domain/common/dates.js";
import type { Resource } from "../../domain/resources/resource.js";
import type { ResourceType } from "../../domain/resources/resource-type.js";
import { addMinutes, formatSiteTime, parseSiteTime, type SiteTime } from "../../domain/scheduling/site-time.js";
import { TimeRange } from "../../domain/scheduling/time-range.js";
import type { BookingSeries } from "../../domain/series/booking-series.js";
import { SqliteAuditRepository } from "./audit-repository.js";
import {
  bookingMapping,
  rejectionMapping,
  resourceMapping,
  resourceTypeMapping,
  restoreBooking,
  restoreRejection,
  restoreResource,
  restoreResourceType,
  restoreSeries,
  seriesMapping,
} from "./mappings.js";
import { contains, countRows, equalsIgnoringCase, Repository } from "./repository.js";
import { bookings, bookingSeries, conflictRejections, resources, resourceTypes } from "./schema.js";
import type { RepositoryContext } from "./unit-of-work.js";

function where(conditions: (SQL | undefined)[]): SQL | undefined {
  const present = conditions.filter((c): c is SQL => c !== undefined);
  return present.length > 0 ? and(...present) : undefined;
}

function dayStart(date: DateOnly): string {
  return `${date}T00:00:00`;
}

export class SqliteResourceTypeRepository extends Repository<ResourceType> implements ResourceTypeRepository {
  protected readonly mapping = resourceTypeMapping;

  get(id: number): ResourceType | undefined {
    const row = this.db.select().from(resourceTypes).where(eq(resourceTypes.id, id)).get();
    return row ? this.loaded(row.id, () => restoreResourceType(row)) : undefined;
  }

  codeTaken(code: string): boolean {
    return countRows(this.db, resourceTypes, eq(resourceTypes.code, code)) > 0;
  }

  list(filter: ResourceTypeFilter): Paged<ResourceType> {
    const condition = filter.search ? or(contains(resourceTypes.code, filter.search), contains(resourceTypes.name, filter.search)) : undefined;
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(resourceTypes).where(condition).orderBy(asc(resourceTypes.code)).limit(size).offset(offset).all();
    const items = rows.map((row) => this.loaded(row.id, () => restoreResourceType(row)));
    return paged(items, page, size, countRows(this.db, resourceTypes, condition));
  }
}

export class SqliteResourceRepository extends Repository<Resource> implements ResourceRepository {
  protected readonly mapping = resourceMapping;

  get(id: number): Resource | undefined {
    const row = this.db.select().from(resources).where(eq(resources.id, id)).get();
    return row ? this.loaded(row.id, () => restoreResource(row)) : undefined;
  }

  codeTaken(code: string): boolean {
    return countRows(this.db, resources, eq(resources.code, code)) > 0;
  }

  list(filter: ResourceFilter): Paged<Resource> {
    const condition = where([
      filter.search
        ? or(contains(resources.code, filter.search), contains(resources.name, filter.search), contains(resources.location, filter.search))
        : undefined,
      filter.resourceTypeId === undefined ? undefined : eq(resources.resourceTypeId, filter.resourceTypeId),
      filter.isActive === undefined ? undefined : eq(resources.isActive, filter.isActive),
      filter.minCapacity === undefined ? undefined : gte(resources.capacity, filter.minCapacity),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(resources).where(condition).orderBy(asc(resources.code)).limit(size).offset(offset).all();
    const items = rows.map((row) => this.loaded(row.id, () => restoreResource(row)));
    return paged(items, page, size, countRows(this.db, resources, condition));
  }

  bookable(resourceTypeId: number, attendees: number): Resource[] {
    return this.db
      .select()
      .from(resources)
      .where(and(eq(resources.resourceTypeId, resourceTypeId), eq(resources.isActive, true), gte(resources.capacity, attendees)))
      .orderBy(asc(resources.code))
      .all()
      .map((row) => this.loaded(row.id, () => restoreResource(row)));
  }

  countByType(resourceTypeIds: readonly number[]): Map<number, number> {
    if (resourceTypeIds.length === 0) {
      return new Map();
    }
    const rows = this.db
      .select({ key: resources.resourceTypeId, value: count() })
      .from(resources)
      .where(inArray(resources.resourceTypeId, [...resourceTypeIds]))
      .groupBy(resources.resourceTypeId)
      .all();
    return new Map(rows.map((r) => [r.key, r.value]));
  }

  codes(ids: readonly number[]): Map<number, string> {
    if (ids.length === 0) {
      return new Map();
    }
    const rows = this.db.select({ id: resources.id, code: resources.code }).from(resources).where(inArray(resources.id, [...new Set(ids)])).all();
    return new Map(rows.map((r) => [r.id, r.code]));
  }

  typeCodes(resourceTypeIds: readonly number[]): Map<number, string> {
    if (resourceTypeIds.length === 0) {
      return new Map();
    }
    const rows = this.db
      .select({ id: resourceTypes.id, code: resourceTypes.code })
      .from(resourceTypes)
      .where(inArray(resourceTypes.id, [...new Set(resourceTypeIds)]))
      .all();
    return new Map(rows.map((r) => [r.id, r.code]));
  }
}

export class SqliteBookingRepository extends Repository<Booking> implements BookingRepository {
  protected readonly mapping = bookingMapping;

  get(id: number): Booking | undefined {
    const row = this.db.select().from(bookings).where(eq(bookings.id, id)).get();
    return row ? this.loaded(row.id, () => restoreBooking(row)) : undefined;
  }

  near(resourceId: number, from: SiteTime, to: SiteTime, bufferMinutes: number): Booking[] {
    return this.#load(
      and(
        eq(bookings.resourceId, resourceId),
        eq(bookings.status, "Confirmed"),
        lt(bookings.start, formatSiteTime(addMinutes(to, bufferMinutes))),
        gt(bookings.end, formatSiteTime(addMinutes(from, -bufferMinutes))),
      ),
    );
  }

  nearMany(resourceIds: readonly number[], from: SiteTime, to: SiteTime, maxBufferMinutes: number): Map<number, TimeRange[]> {
    const byResource = new Map<number, TimeRange[]>(resourceIds.map((id) => [id, []]));
    if (resourceIds.length === 0) {
      return byResource;
    }
    const rows = this.db
      .select({ resourceId: bookings.resourceId, start: bookings.start, end: bookings.end })
      .from(bookings)
      .where(
        and(
          inArray(bookings.resourceId, [...resourceIds]),
          eq(bookings.status, "Confirmed"),
          lt(bookings.start, formatSiteTime(addMinutes(to, maxBufferMinutes))),
          gt(bookings.end, formatSiteTime(addMinutes(from, -maxBufferMinutes))),
        ),
      )
      .all();
    for (const row of rows) {
      byResource.get(row.resourceId)?.push(new TimeRange(parseSiteTime(row.start), parseSiteTime(row.end)));
    }
    return byResource;
  }

  upcoming(resourceId: number, now: SiteTime): Booking[] {
    return this.#load(and(eq(bookings.resourceId, resourceId), eq(bookings.status, "Confirmed"), gt(bookings.end, formatSiteTime(now))));
  }

  ofSeries(seriesId: number): Booking[] {
    return this.#load(eq(bookings.seriesId, seriesId));
  }

  list(filter: BookingFilter): Paged<Booking> {
    const condition = where([
      filter.resourceId === undefined ? undefined : eq(bookings.resourceId, filter.resourceId),
      filter.resourceTypeId === undefined
        ? undefined
        : inArray(bookings.resourceId, this.db.select({ id: resources.id }).from(resources).where(eq(resources.resourceTypeId, filter.resourceTypeId))),
      filter.seriesId === undefined ? undefined : eq(bookings.seriesId, filter.seriesId),
      filter.status === undefined ? undefined : eq(bookings.status, filter.status),
      filter.bookedBy ? equalsIgnoringCase(bookings.bookedBy, filter.bookedBy) : undefined,
      filter.search ? contains(bookings.title, filter.search) : undefined,
      filter.from === undefined ? undefined : gte(bookings.start, dayStart(filter.from)),
      filter.to === undefined ? undefined : lt(bookings.start, dayStart(addDays(filter.to, 1))),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(bookings).where(condition).orderBy(asc(bookings.start), asc(bookings.id)).limit(size).offset(offset).all();
    const items = rows.map((row) => this.loaded(row.id, () => restoreBooking(row)));
    return paged(items, page, size, countRows(this.db, bookings, condition));
  }

  #load(condition: SQL | undefined): Booking[] {
    return this.db
      .select()
      .from(bookings)
      .where(condition)
      .orderBy(asc(bookings.start), asc(bookings.id))
      .all()
      .map((row) => this.loaded(row.id, () => restoreBooking(row)));
  }
}

export class SqliteSeriesRepository extends Repository<BookingSeries> implements SeriesRepository {
  protected readonly mapping = seriesMapping;

  get(id: number): BookingSeries | undefined {
    const row = this.db.select().from(bookingSeries).where(eq(bookingSeries.id, id)).get();
    return row ? this.loaded(row.id, () => restoreSeries(row)) : undefined;
  }

  list(filter: SeriesFilter): Paged<BookingSeries> {
    const condition = where([
      filter.resourceId === undefined ? undefined : eq(bookingSeries.resourceId, filter.resourceId),
      filter.status === undefined ? undefined : eq(bookingSeries.status, filter.status),
      filter.bookedBy ? equalsIgnoringCase(bookingSeries.bookedBy, filter.bookedBy) : undefined,
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db
      .select()
      .from(bookingSeries)
      .where(condition)
      .orderBy(asc(bookingSeries.firstDate), asc(bookingSeries.id))
      .limit(size)
      .offset(offset)
      .all();
    const items = rows.map((row) => this.loaded(row.id, () => restoreSeries(row)));
    return paged(items, page, size, countRows(this.db, bookingSeries, condition));
  }
}

export class SqliteConflictRejectionRepository extends Repository<ConflictRejection> implements ConflictRejectionRepository {
  protected readonly mapping = rejectionMapping;

  get(id: number): ConflictRejection | undefined {
    const row = this.db.select().from(conflictRejections).where(eq(conflictRejections.id, id)).get();
    return row ? this.loaded(row.id, () => restoreRejection(row)) : undefined;
  }

  ofSeries(seriesId: number): ConflictRejection[] {
    return this.db
      .select()
      .from(conflictRejections)
      .where(eq(conflictRejections.seriesId, seriesId))
      .orderBy(asc(conflictRejections.id))
      .all()
      .map((row) => this.loaded(row.id, () => restoreRejection(row)));
  }

  list(filter: ConflictFilter): Paged<ConflictRejection> {
    const condition = where([
      filter.resourceId === undefined ? undefined : eq(conflictRejections.resourceId, filter.resourceId),
      filter.seriesId === undefined ? undefined : eq(conflictRejections.seriesId, filter.seriesId),
      filter.requestedBy ? equalsIgnoringCase(conflictRejections.requestedBy, filter.requestedBy) : undefined,
      filter.from === undefined ? undefined : gte(conflictRejections.start, dayStart(filter.from)),
      filter.to === undefined ? undefined : lt(conflictRejections.start, dayStart(addDays(filter.to, 1))),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(conflictRejections).where(condition).orderBy(desc(conflictRejections.id)).limit(size).offset(offset).all();
    const items = rows.map((row) => this.loaded(row.id, () => restoreRejection(row)));
    return paged(items, page, size, countRows(this.db, conflictRejections, condition));
  }
}

export function createRepositories(context: RepositoryContext): Repositories {
  return {
    resourceTypes: new SqliteResourceTypeRepository(context),
    resources: new SqliteResourceRepository(context),
    bookings: new SqliteBookingRepository(context),
    series: new SqliteSeriesRepository(context),
    conflicts: new SqliteConflictRejectionRepository(context),
    audit: new SqliteAuditRepository(context.db),
  };
}
