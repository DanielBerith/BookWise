import { z } from "zod";
import { addDays, type DateOnly } from "../../domain/common/dates.js";
import { Resource } from "../../domain/resources/resource.js";
import { AvailabilityCalculator, type ResourceAvailability } from "../../domain/scheduling/availability-calculator.js";
import { addMinutes, dateAt, formatSiteTime, siteNow, siteTime, SlotGrid, timeAt, type TimeOfDay } from "../../domain/scheduling/site-time.js";
import type { Transaction } from "../common/ports.js";
import { checkTimeOrder, parse, query, type CrossCheck } from "../common/validation.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";
import { ResourceTypeEntity } from "../resources/resource-type-service.js";

export const MaxDurationMinutes = 24 * 60;
export const DefaultSearchDays = 14;
export const MaxSearchDays = 60;

const duration = () => query.requiredNumber({ integer: true, between: [SlotGrid.minutes, MaxDurationMinutes], step: SlotGrid.minutes });

export const availabilityQuery = z.object({
  resourceTypeId: query.requiredId(),
  date: query.requiredDate(),
  durationMinutes: duration(),
  attendees: query.integer(1, Resource.MaxCapacity),
  from: query.time(),
  to: query.time(),
});

export const nextSlotQuery = z.object({
  resourceTypeId: query.requiredId(),
  durationMinutes: duration(),
  attendees: query.integer(1, Resource.MaxCapacity),
  fromDate: query.date(),
  days: query.integer(1, MaxSearchDays),
  from: query.time(),
  to: query.time(),
});

const partOfDay: CrossCheck = (raw, add) => checkTimeOrder(raw, add, "from", "to");

export interface FreeWindowDto {
  from: string;
  to: string;
  latestStart: string;
  minutes: number;
}

export interface FreeResourceDto {
  resourceId: number;
  code: string;
  name: string;
  capacity: number;
  location: string | null;
  bufferMinutes: number;
  opens: string;
  closes: string;
  firstStart: string;
  windows: FreeWindowDto[];
}

export interface AvailabilityDto {
  resourceTypeId: number;
  resourceTypeCode: string;
  date: string;
  durationMinutes: number;
  attendees: number;
  resources: FreeResourceDto[];
}

export interface NextSlotDto {
  found: boolean;
  resourceId: number | null;
  resourceCode: string | null;
  start: string | null;
  end: string | null;
  searchedFrom: string;
  searchedUntil: string;
}

interface Search {
  typeId: number;
  first: DateOnly;
  last: DateOnly;
  duration: number;
  attendees: number;
  from: TimeOfDay | null;
  to: TimeOfDay | null;
}

type Tx = Transaction<Repositories>;

export class AvailabilityService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  search(input: unknown): AvailabilityDto {
    const request = parse(availabilityQuery, input, partOfDay);
    return this.#uow.read((tx) => {
      const type = found(tx.resourceTypes.get(request.resourceTypeId), ResourceTypeEntity, request.resourceTypeId);
      const attendees = request.attendees ?? 1;
      const duration = request.durationMinutes;
      const available = find(tx, {
        typeId: type.id,
        first: request.date,
        last: request.date,
        duration,
        attendees,
        from: request.from ?? null,
        to: request.to ?? null,
      });
      return {
        resourceTypeId: type.id,
        resourceTypeCode: type.code,
        date: request.date,
        durationMinutes: duration,
        attendees,
        resources: available.map((a) => ({
          resourceId: a.resource.id,
          code: a.resource.code,
          name: a.resource.name,
          capacity: a.resource.capacity,
          location: a.resource.location,
          bufferMinutes: a.resource.bufferMinutes,
          opens: timeAt(a.open.start),
          closes: timeAt(a.open.end),
          firstStart: formatSiteTime(a.firstStart),
          windows: a.windows.map((w) => ({
            from: formatSiteTime(w.start),
            to: formatSiteTime(w.end),
            latestStart: formatSiteTime(addMinutes(w.end, -duration)),
            minutes: w.minutes,
          })),
        })),
      };
    });
  }

  /** The first slot on any resource of the type, from a date onwards, for up to 60 days. */
  next(input: unknown): NextSlotDto {
    const request = parse(nextSlotQuery, input, partOfDay);
    return this.#uow.read((tx) => {
      const type = found(tx.resourceTypes.get(request.resourceTypeId), ResourceTypeEntity, request.resourceTypeId);
      const today = dateAt(siteNow(tx.now));
      const first = request.fromDate !== undefined && request.fromDate > today ? request.fromDate : today;
      const last = addDays(first, (request.days ?? DefaultSearchDays) - 1);
      const duration = request.durationMinutes;
      const best = find(tx, {
        typeId: type.id,
        first,
        last,
        duration,
        attendees: request.attendees ?? 1,
        from: request.from ?? null,
        to: request.to ?? null,
      })[0];
      const slot = best ? AvailabilityCalculator.firstSlot(best, duration) : null;
      return {
        found: best !== undefined,
        resourceId: best?.resource.id ?? null,
        resourceCode: best?.resource.code ?? null,
        start: slot ? formatSiteTime(slot.start) : null,
        end: slot ? formatSiteTime(slot.end) : null,
        searchedFrom: first,
        searchedUntil: last,
      };
    });
  }
}

function find(tx: Tx, search: Search): ResourceAvailability[] {
  const resources = tx.resources.bookable(search.typeId, search.attendees);
  if (resources.length === 0) {
    return [];
  }
  const booked = tx.bookings.nearMany(
    resources.map((r) => r.id),
    siteTime(search.first, "00:00"),
    siteTime(addDays(search.last, 1), "00:00"),
    Math.max(...resources.map((r) => r.bufferMinutes)),
  );
  const now = siteNow(tx.now);
  const found: ResourceAvailability[] = [];
  for (let date = search.first; date <= search.last; date = addDays(date, 1)) {
    for (const resource of resources) {
      const availability = AvailabilityCalculator.for(resource, date, booked.get(resource.id) ?? [], search.duration, search.attendees, now, search.from, search.to);
      if (availability) {
        found.push(availability);
      }
    }
  }
  return AvailabilityCalculator.rank(found);
}
