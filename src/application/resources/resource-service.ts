import { z } from "zod";
import { SlotChecker } from "../../domain/bookings/slot-checker.js";
import { Resource, type ResourceDetails } from "../../domain/resources/resource.js";
import { FreeSlotFinder } from "../../domain/scheduling/free-slot-finder.js";
import { addMinutes, dateAt, DaysOfWeek, formatSiteTime, siteNow, siteTime, SlotGrid } from "../../domain/scheduling/site-time.js";
import { TimeRange } from "../../domain/scheduling/time-range.js";
import { WeeklyHours, type OpeningHours } from "../../domain/scheduling/weekly-hours.js";
import { addDays } from "../../domain/common/dates.js";
import { NotFoundError } from "../../domain/common/errors.js";
import { slotsOf, toConflictDtos, toWindowDtos, type ConflictDto, type WindowDto } from "../bookings/booking-views.js";
import { ConflictError } from "../common/errors.js";
import type { Paged } from "../common/paging.js";
import {
  checkTimeOrder,
  code,
  integer,
  number,
  object,
  oneOf,
  optionalText,
  pagingShape,
  parse,
  query,
  text,
  timeOfDay,
  id as requiredId,
  type CrossCheck,
} from "../common/validation.js";
import { found, type AppUnitOfWork } from "../repositories.js";
import { ResourceTypeEntity } from "./resource-type-service.js";
import type { Transaction } from "../common/ports.js";
import type { Repositories } from "../repositories.js";

export const ResourceEntity = "Resource";
const MaxOpeningDays = 7;

const openingHoursItem = object({ day: oneOf(DaysOfWeek), opens: timeOfDay(), closes: timeOfDay() });
const openingHoursList = z.array(openingHoursItem, { error: (issue) => (issue.input == null ? "Required." : "Must be a list.") });
const buffer = number({ integer: true, between: [0, Resource.MaxBufferMinutes], step: Resource.BufferStepMinutes });
const cutoff = integer(0, Resource.MaxCancellationCutoffHours);

const detailsShape = {
  name: text(Resource.NameMaxLength),
  resourceTypeId: requiredId(),
  capacity: integer(1, Resource.MaxCapacity),
  location: optionalText(Resource.LocationMaxLength),
};

export const createResourceRequest = object({
  code: code(Resource.CodeMaxLength),
  ...detailsShape,
  bufferMinutes: buffer.nullish(),
  cancellationCutoffHours: cutoff.nullish(),
  openingHours: openingHoursList,
});

export const updateResourceRequest = object({ ...detailsShape, bufferMinutes: buffer, cancellationCutoffHours: cutoff });
export const setOpeningHoursRequest = object({ openingHours: openingHoursList });

export const resourceQuery = z.object({
  search: query.text(),
  resourceTypeId: query.id(),
  isActive: query.boolean(),
  minCapacity: query.integer(1, Resource.MaxCapacity),
  ...pagingShape,
});

export const scheduleQuery = z.object({ date: query.date() });

export const slotCheckQuery = z.object({
  date: query.requiredDate(),
  startTime: query.requiredTime(false),
  endTime: query.requiredTime(false),
  attendees: query.integer(1, Resource.MaxCapacity),
  excludeBookingId: query.id(),
});

/** An empty list counts as missing; more than one period per day of the week is too many. Each day closes after it opens. */
const checkOpeningHours: CrossCheck = (raw, add) => {
  const hours = raw["openingHours"];
  if (!Array.isArray(hours)) {
    return;
  }
  if (hours.length === 0) {
    add("openingHours", "Required.");
  } else if (hours.length > MaxOpeningDays) {
    add("openingHours", `Can have at most ${MaxOpeningDays} items, one per day.`);
  }
  hours.forEach((item: unknown, i) => {
    if (typeof item === "object" && item !== null) {
      checkTimeOrder(item as Record<string, unknown>, add, "opens", "closes", `openingHours[${i}].`);
    }
  });
};

export interface OpeningHoursDto {
  day: string;
  opens: string;
  closes: string;
}

export interface ResourceDto {
  id: number;
  code: string;
  name: string;
  resourceTypeId: number;
  resourceTypeCode: string;
  capacity: number;
  location: string | null;
  bufferMinutes: number;
  cancellationCutoffHours: number;
  isActive: boolean;
  openingHours: OpeningHoursDto[];
  createdAt: Date;
}

export interface ScheduledBookingDto {
  bookingId: number;
  start: string;
  end: string;
  blockedFrom: string;
  blockedUntil: string;
  title: string;
  attendees: number;
  bookedBy: string;
  seriesId: number | null;
}

export interface ScheduleDto {
  resourceId: number;
  resourceCode: string;
  date: string;
  isOpen: boolean;
  opens: string | null;
  closes: string | null;
  bufferMinutes: number;
  bookings: ScheduledBookingDto[];
  freeWindows: WindowDto[];
}

export interface SlotCheckDto {
  resourceId: number;
  start: string;
  end: string;
  isFree: boolean;
  code: string | null;
  message: string | null;
  conflicts: ConflictDto[];
}

export function toResourceDto(resource: Resource, typeCode: string): ResourceDto {
  return {
    id: resource.id,
    code: resource.code,
    name: resource.name,
    resourceTypeId: resource.resourceTypeId,
    resourceTypeCode: typeCode,
    capacity: resource.capacity,
    location: resource.location,
    bufferMinutes: resource.bufferMinutes,
    cancellationCutoffHours: resource.cancellationCutoffHours,
    isActive: resource.isActive,
    openingHours: resource.openingHours.map((h) => ({ day: h.day, opens: h.opens, closes: h.closes })),
    createdAt: resource.createdAt,
  };
}

type Tx = Transaction<Repositories>;

export class ResourceService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<ResourceDto> {
    const filter = parse(resourceQuery, input);
    return this.#uow.read((tx) => {
      const page = tx.resources.list(filter);
      const types = tx.resources.typeCodes(page.items.map((r) => r.resourceTypeId));
      return { ...page, items: page.items.map((r) => toResourceDto(r, types.get(r.resourceTypeId) ?? "")) };
    });
  }

  get(id: number): ResourceDto {
    return this.#uow.read((tx) => dtoOf(tx, found(tx.resources.get(id), ResourceEntity, id)));
  }

  create(actor: string, input: unknown): Promise<ResourceDto> {
    const request = parse(createResourceRequest, input, checkOpeningHours);
    return this.#uow.write(actor, (tx) => {
      ensureTypeExists(tx, request.resourceTypeId);
      const resource = Resource.create(
        request.code,
        { ...request, bufferMinutes: request.bufferMinutes ?? 0, cancellationCutoffHours: request.cancellationCutoffHours ?? 0 },
        request.openingHours,
        tx.now,
      );
      if (tx.resources.codeTaken(resource.code)) {
        throw new ConflictError(`Resource code ${resource.code} is already in use.`);
      }
      tx.resources.add(resource);
      tx.save();
      return dtoOf(tx, resource);
    });
  }

  update(actor: string, id: number, input: unknown): Promise<ResourceDto> {
    const request = parse(updateResourceRequest, input);
    return this.#uow.write(actor, (tx) => {
      const resource = found(tx.resources.get(id), ResourceEntity, id);
      ensureTypeExists(tx, request.resourceTypeId);
      const largest = Math.max(0, ...tx.bookings.upcoming(id, siteNow(tx.now)).map((b) => b.attendees));
      const details: ResourceDetails = { ...request };
      resource.update(details, largest);
      return dtoOf(tx, resource);
    });
  }

  setOpeningHours(actor: string, id: number, input: unknown): Promise<ResourceDto> {
    const request = parse(setOpeningHoursRequest, input, checkOpeningHours);
    return this.#uow.write(actor, (tx) => {
      const resource = found(tx.resources.get(id), ResourceEntity, id);
      const upcoming = tx.bookings.upcoming(id, siteNow(tx.now)).map((b) => b.range);
      resource.setOpeningHours(request.openingHours as OpeningHours[], upcoming);
      return dtoOf(tx, resource);
    });
  }

  deactivate(actor: string, id: number): Promise<ResourceDto> {
    return this.#uow.write(actor, (tx) => {
      const resource = found(tx.resources.get(id), ResourceEntity, id);
      resource.deactivate(tx.bookings.upcoming(id, siteNow(tx.now)).length);
      return dtoOf(tx, resource);
    });
  }

  activate(actor: string, id: number): Promise<ResourceDto> {
    return this.#uow.write(actor, (tx) => {
      const resource = found(tx.resources.get(id), ResourceEntity, id);
      resource.activate();
      return dtoOf(tx, resource);
    });
  }

  schedule(id: number, input: unknown): ScheduleDto {
    const request = parse(scheduleQuery, input);
    return this.#uow.read((tx) => {
      const resource = found(tx.resources.get(id), ResourceEntity, id);
      const now = siteNow(tx.now);
      const day = request.date ?? dateAt(now);
      const nearby = tx.bookings.near(id, siteTime(day, "00:00"), siteTime(addDays(day, 1), "00:00"), resource.bufferMinutes);
      const open = resource.openOn(day);
      const free =
        open && resource.isActive ? FreeSlotFinder.freeWindows(open, nearby.map((b) => b.range), resource.bufferMinutes, SlotGrid.minutes, now) : [];
      const opening = WeeklyHours.on(resource.openingHours, day);
      return {
        resourceId: resource.id,
        resourceCode: resource.code,
        date: day,
        isOpen: opening !== undefined,
        opens: opening?.opens ?? null,
        closes: opening?.closes ?? null,
        bufferMinutes: resource.bufferMinutes,
        bookings: nearby
          .filter((b) => b.date === day)
          .map((b) => ({
            bookingId: b.id,
            start: formatSiteTime(b.start),
            end: formatSiteTime(b.end),
            blockedFrom: formatSiteTime(addMinutes(b.start, -resource.bufferMinutes)),
            blockedUntil: formatSiteTime(addMinutes(b.end, resource.bufferMinutes)),
            title: b.title,
            attendees: b.attendees,
            bookedBy: b.bookedBy,
            seriesId: b.seriesId,
          })),
        freeWindows: toWindowDtos(free),
      };
    });
  }

  check(id: number, input: unknown): SlotCheckDto {
    const request = parse(slotCheckQuery, input, (raw, add) => checkTimeOrder(raw, add, "startTime", "endTime"));
    return this.#uow.read((tx) => {
      const resource = found(tx.resources.get(id), ResourceEntity, id);
      resource.ensureActive();
      const range = TimeRange.on(request.date, request.startTime, request.endTime);
      const booked = slotsOf(tx.bookings.near(id, range.start, range.end, resource.bufferMinutes), request.excludeBookingId ?? null);
      const check = SlotChecker.check(resource, range, request.attendees ?? 1, booked, siteNow(tx.now));
      return {
        resourceId: id,
        start: formatSiteTime(range.start),
        end: formatSiteTime(range.end),
        isFree: check.isFree,
        code: check.code,
        message: check.message,
        conflicts: toConflictDtos(check.conflicts),
      };
    });
  }
}

function ensureTypeExists(tx: Tx, typeId: number): void {
  if (!tx.resourceTypes.get(typeId)) {
    throw new NotFoundError(ResourceTypeEntity, typeId);
  }
}

function dtoOf(tx: Tx, resource: Resource): ResourceDto {
  return toResourceDto(resource, tx.resources.typeCodes([resource.resourceTypeId]).get(resource.resourceTypeId) ?? "");
}
