import { z } from "zod";
import { Booking, BookingStatuses, type BookingDetails } from "../../domain/bookings/booking.js";
import { ConflictRejection } from "../../domain/bookings/conflict-rejection.js";
import { SlotChecker, type SlotCheck } from "../../domain/bookings/slot-checker.js";
import { Resource } from "../../domain/resources/resource.js";
import { siteNow } from "../../domain/scheduling/site-time.js";
import { TimeRange } from "../../domain/scheduling/time-range.js";
import type { Paged } from "../common/paging.js";
import type { Transaction } from "../common/ports.js";
import {
  checkDateOrder,
  checkTimeOrder,
  date,
  id,
  integer,
  object,
  optionalText,
  pagingShape,
  parse,
  query,
  text,
  timeOfDay,
  type CrossCheck,
} from "../common/validation.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";
import { ResourceEntity } from "../resources/resource-service.js";
import { BookingConflictError, slotsOf, toBookingDto, type BookingDto } from "./booking-views.js";

export const BookingEntity = "Booking";
export const ConflictRejectionEntity = "Conflict rejection";

const timeShape = {
  date: date(),
  startTime: timeOfDay(),
  endTime: timeOfDay(),
  title: text(Booking.TitleMaxLength),
  attendees: integer(1, Resource.MaxCapacity).nullish(),
  notes: optionalText(Booking.NotesMaxLength),
};

export const createBookingRequest = object({ resourceId: id(), ...timeShape });
export const changeBookingRequest = object(timeShape);
export const cancelBookingRequest = object({ reason: optionalText(Booking.ReasonMaxLength) });

export const bookingQuery = z.object({
  resourceId: query.id(),
  resourceTypeId: query.id(),
  seriesId: query.id(),
  status: query.oneOf(BookingStatuses),
  bookedBy: query.text(Booking.ActorMaxLength),
  search: query.text(),
  from: query.date(),
  to: query.date(),
  ...pagingShape,
});

const timeOrder: CrossCheck = (raw, add) => checkTimeOrder(raw, add, "startTime", "endTime");

type Tx = Transaction<Repositories>;

/** The clash is recorded inside the transaction and reported once it has committed. */
type Outcome = { booking: BookingDto } | { clash: SlotCheck; rejectionId: number };

export class BookingService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<BookingDto> {
    const filter = parse(bookingQuery, input, (raw, add) => checkDateOrder(raw, add, "from", "to"));
    return this.#uow.read((tx) => {
      const page = tx.bookings.list(filter);
      const codes = tx.resources.codes(page.items.map((b) => b.resourceId));
      const now = siteNow(tx.now);
      return { ...page, items: page.items.map((b) => toBookingDto(b, codes.get(b.resourceId) ?? "", now)) };
    });
  }

  get(id: number): BookingDto {
    return this.#uow.read((tx) => dtoOf(tx, found(tx.bookings.get(id), BookingEntity, id)));
  }

  async create(actor: string, input: unknown): Promise<BookingDto> {
    const request = parse(createBookingRequest, input, timeOrder);
    const outcome = await this.#uow.write(actor, (tx): Outcome => {
      const resource = found(tx.resources.get(request.resourceId), ResourceEntity, request.resourceId);
      resource.ensureActive();
      const range = TimeRange.on(request.date, request.startTime, request.endTime);
      const details: BookingDetails = { title: request.title, attendees: request.attendees ?? 1, notes: request.notes };
      const clash = findClash(tx, resource, range, details, null);
      if (clash) {
        return clash;
      }
      const booking = tx.bookings.add(Booking.create(resource, range, details, tx.actor, tx.now));
      tx.save();
      return { booking: toBookingDto(booking, resource.code, siteNow(tx.now)) };
    });
    return unlessClashed(outcome);
  }

  async change(actor: string, id: number, input: unknown): Promise<BookingDto> {
    const request = parse(changeBookingRequest, input, timeOrder);
    const outcome = await this.#uow.write(actor, (tx): Outcome => {
      const booking = found(tx.bookings.get(id), BookingEntity, id);
      const resource = found(tx.resources.get(booking.resourceId), ResourceEntity, booking.resourceId);
      const now = siteNow(tx.now);
      booking.ensureChangeable(now);
      resource.ensureActive();
      const range = TimeRange.on(request.date, request.startTime, request.endTime);
      const details: BookingDetails = { title: request.title, attendees: request.attendees ?? booking.attendees, notes: request.notes };
      if (!range.equals(booking.range) || details.attendees !== booking.attendees) {
        const clash = findClash(tx, resource, range, details, booking.id);
        if (clash) {
          return clash;
        }
      }
      booking.change(resource, range, details, now);
      return { booking: toBookingDto(booking, resource.code, now) };
    });
    return unlessClashed(outcome);
  }

  cancel(actor: string, id: number, input: unknown): Promise<BookingDto> {
    const request = parse(cancelBookingRequest, input);
    return this.#uow.write(actor, (tx) => {
      const booking = found(tx.bookings.get(id), BookingEntity, id);
      booking.cancel(tx.actor, request.reason, siteNow(tx.now), tx.now);
      return dtoOf(tx, booking);
    });
  }
}

function findClash(tx: Tx, resource: Resource, range: TimeRange, details: BookingDetails, bookingId: number | null): Outcome | null {
  const booked = slotsOf(tx.bookings.near(resource.id, range.start, range.end, resource.bufferMinutes), bookingId);
  const check = SlotChecker.check(resource, range, details.attendees, booked, siteNow(tx.now));
  SlotChecker.ensureNoRuleBroken(check);
  if (check.problem !== "Conflict") {
    return null;
  }
  const rejection = tx.conflicts.add(ConflictRejection.create(resource.id, check, details.title, tx.actor, tx.now));
  tx.save();
  return { clash: check, rejectionId: rejection.id };
}

function unlessClashed(outcome: Outcome): BookingDto {
  if ("clash" in outcome) {
    throw new BookingConflictError(outcome.clash, outcome.rejectionId);
  }
  return outcome.booking;
}

function dtoOf(tx: Tx, booking: Booking): BookingDto {
  return toBookingDto(booking, tx.resources.codes([booking.resourceId]).get(booking.resourceId) ?? "", siteNow(tx.now));
}
