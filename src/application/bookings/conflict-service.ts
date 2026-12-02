import { z } from "zod";
import { Booking } from "../../domain/bookings/booking.js";
import type { ConflictRejection } from "../../domain/bookings/conflict-rejection.js";
import { formatSiteTime } from "../../domain/scheduling/site-time.js";
import type { Paged } from "../common/paging.js";
import { checkDateOrder, pagingShape, parse, query } from "../common/validation.js";
import { found, type AppUnitOfWork } from "../repositories.js";
import { ConflictRejectionEntity } from "./booking-service.js";

export const conflictQuery = z.object({
  resourceId: query.id(),
  seriesId: query.id(),
  requestedBy: query.text(Booking.ActorMaxLength),
  from: query.date(),
  to: query.date(),
  ...pagingShape,
});

export interface ConflictRejectionDto {
  id: number;
  resourceId: number;
  resourceCode: string;
  seriesId: number | null;
  date: string;
  start: string;
  end: string;
  title: string;
  requestedBy: string;
  conflictingBookingIds: number[];
  message: string;
  rejectedAt: Date;
}

function toDto(rejection: ConflictRejection, resourceCode: string): ConflictRejectionDto {
  return {
    id: rejection.id,
    resourceId: rejection.resourceId,
    resourceCode,
    seriesId: rejection.seriesId,
    date: rejection.date,
    start: formatSiteTime(rejection.start),
    end: formatSiteTime(rejection.end),
    title: rejection.title,
    requestedBy: rejection.requestedBy,
    conflictingBookingIds: [...rejection.conflictingBookingIds],
    message: rejection.message,
    rejectedAt: rejection.rejectedAt,
  };
}

export class ConflictService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<ConflictRejectionDto> {
    const filter = parse(conflictQuery, input, (raw, add) => checkDateOrder(raw, add, "from", "to"));
    return this.#uow.read((tx) => {
      const page = tx.conflicts.list(filter);
      const codes = tx.resources.codes(page.items.map((r) => r.resourceId));
      return { ...page, items: page.items.map((r) => toDto(r, codes.get(r.resourceId) ?? "")) };
    });
  }

  get(id: number): ConflictRejectionDto {
    return this.#uow.read((tx) => {
      const rejection = found(tx.conflicts.get(id), ConflictRejectionEntity, id);
      return toDto(rejection, tx.resources.codes([rejection.resourceId]).get(rejection.resourceId) ?? "");
    });
  }
}
