import { z } from "zod";
import { Booking, type BookingDetails, type BookingStatus } from "../../domain/bookings/booking.js";
import { ConflictRejection } from "../../domain/bookings/conflict-rejection.js";
import { addDays } from "../../domain/common/dates.js";
import { BusinessRuleError } from "../../domain/common/errors.js";
import { Resource } from "../../domain/resources/resource.js";
import { DaysOfWeek, formatSiteTime, siteNow, siteTime, type DayOfWeek } from "../../domain/scheduling/site-time.js";
import { BookingSeries, SeriesStatuses, type SeriesStatus } from "../../domain/series/booking-series.js";
import { Frequencies, RecurrenceRule, type Frequency } from "../../domain/series/recurrence-rule.js";
import { SeriesPlanner, type OccurrenceOutcome, type OccurrencePlan } from "../../domain/series/series-planner.js";
import { slotsOf } from "../bookings/booking-views.js";
import type { Paged } from "../common/paging.js";
import type { Transaction } from "../common/ports.js";
import {
  checkDateOrder,
  checkTimeOrder,
  date,
  id,
  integer,
  object,
  oneOf,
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

export const SeriesEntity = "Series";

/** BookAvailable books the free occurrences and reports the others; AllOrNothing books nothing unless every occurrence on an open day is free. */
export const ConflictModes = ["BookAvailable", "AllOrNothing"] as const;

export const createSeriesRequest = object({
  resourceId: id(),
  title: text(Booking.TitleMaxLength),
  startTime: timeOfDay(),
  endTime: timeOfDay(),
  frequency: oneOf(Frequencies),
  firstDate: date(),
  until: date(),
  interval: integer(1, RecurrenceRule.MaxInterval).nullish(),
  daysOfWeek: z.array(z.unknown(), { error: (issue) => (issue.input == null ? "Required." : "Must be a list.") }).nullish(),
  attendees: integer(1, Resource.MaxCapacity).nullish(),
  notes: optionalText(Booking.NotesMaxLength),
  conflictMode: oneOf(ConflictModes).nullish(),
});

export const cancelSeriesRequest = object({ reason: optionalText(Booking.ReasonMaxLength) });

export const seriesQuery = z.object({
  resourceId: query.id(),
  status: query.oneOf(SeriesStatuses),
  bookedBy: query.text(Booking.ActorMaxLength),
  ...pagingShape,
});

const checkSeries: CrossCheck = (raw, add) => {
  checkTimeOrder(raw, add, "startTime", "endTime");
  checkDateOrder(raw, add, "firstDate", "until");
  const days = raw["daysOfWeek"];
  if (Array.isArray(days) && days.length > 0) {
    if (raw["frequency"] === "Daily") {
      add("daysOfWeek", "Can only be given for a weekly series.");
    }
    if (!days.every((d) => DaysOfWeek.includes(d as DayOfWeek))) {
      add("daysOfWeek", "Must contain days of the week.");
    }
    if (new Set(days).size !== days.length) {
      add("daysOfWeek", "Must not repeat an item.");
    }
  }
};

type CreateSeriesRequest = z.output<typeof createSeriesRequest>;
type Tx = Transaction<Repositories>;

export interface OccurrenceDto {
  date: string;
  start: string;
  end: string;
  outcome: OccurrenceOutcome;
  code: string | null;
  message: string | null;
  bookingId: number | null;
  bookingStatus: BookingStatus | null;
  conflictingBookingIds: number[];
}

export interface SeriesPreviewDto {
  resourceId: number;
  resourceCode: string;
  description: string;
  free: number;
  conflicts: number;
  unavailable: number;
  skipped: number;
  occurrences: OccurrenceDto[];
}

export interface SeriesDto {
  id: number;
  resourceId: number;
  resourceCode: string;
  title: string;
  attendees: number;
  notes: string | null;
  frequency: Frequency;
  interval: number;
  daysOfWeek: DayOfWeek[];
  firstDate: string;
  until: string;
  startTime: string;
  endTime: string;
  description: string;
  status: SeriesStatus;
  bookedBy: string;
  createdAt: Date;
  cancelledBy: string | null;
  cancelledAt: Date | null;
  cancellationReason: string | null;
  booked: number;
  conflicts: number;
  unavailable: number;
  skipped: number;
  allowedTransitions: SeriesStatus[];
  occurrences: OccurrenceDto[];
}

export interface SeriesCancellationDto {
  series: SeriesDto;
  cancelledBookingIds: number[];
  keptBookingIds: number[];
}

const SeriesConflictCode = "series_conflict";
const SeriesUnavailableCode = "series_unavailable";

/** A 409 when an occurrence clashes with another booking, otherwise a 422. */
export class SeriesNotBookedError extends BusinessRuleError {
  constructor(preview: SeriesPreviewDto, hasConflicts: boolean, message: string) {
    super(hasConflicts ? SeriesConflictCode : SeriesUnavailableCode, message, {
      status: hasConflicts ? 409 : 422,
      title: "The series was not booked.",
      extensions: { series: preview },
    });
  }
}

interface Planned {
  rule: RecurrenceRule;
  plans: OccurrencePlan[];
}

type Outcome = { series: SeriesDto } | { notBooked: SeriesPreviewDto; hasConflicts: boolean; message: string };

export class SeriesService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<SeriesDto> {
    const filter = parse(seriesQuery, input);
    return this.#uow.read((tx) => {
      const page = tx.series.list(filter);
      return { ...page, items: page.items.map((s) => toDto(tx, s)) };
    });
  }

  get(id: number): SeriesDto {
    return this.#uow.read((tx) => toDto(tx, found(tx.series.get(id), SeriesEntity, id)));
  }

  preview(input: unknown): SeriesPreviewDto {
    const request = parse(createSeriesRequest, input, checkSeries);
    return this.#uow.read((tx) => {
      const resource = found(tx.resources.get(request.resourceId), ResourceEntity, request.resourceId);
      const { rule, plans } = plan(tx, resource, request);
      return toPreview(resource, rule, plans);
    });
  }

  async create(actor: string, input: unknown): Promise<SeriesDto> {
    const request = parse(createSeriesRequest, input, checkSeries);
    const outcome = await this.#uow.write(actor, (tx): Outcome => {
      const resource = found(tx.resources.get(request.resourceId), ResourceEntity, request.resourceId);
      const { rule, plans } = plan(tx, resource, request);
      const details: BookingDetails = { title: request.title, attendees: request.attendees ?? 1, notes: request.notes };
      const conflicts = plans.filter((p) => p.outcome === "Conflict");
      const nothingFree = !plans.some((p) => p.outcome === "Booked");
      const allRequired = request.conflictMode === "AllOrNothing";
      if (nothingFree || (allRequired && plans.some((p) => p.isProblem))) {
        for (const conflict of conflicts) {
          tx.conflicts.add(ConflictRejection.create(resource.id, conflict.check, details.title, tx.actor, tx.now));
        }
        tx.save();
        const message = nothingFree
          ? "None of the occurrences of the series can be booked."
          : `${plans.filter((p) => p.isProblem).length} occurrence(s) of the series cannot be booked, so nothing was booked.`;
        return { notBooked: toPreview(resource, rule, plans), hasConflicts: conflicts.length > 0, message };
      }

      const series = tx.series.add(BookingSeries.create(resource, rule, request.startTime, request.endTime, details, plans, tx.actor, tx.now));
      tx.save();
      for (const booking of series.bookOccurrences(resource, plans, tx.now)) {
        tx.bookings.add(booking);
      }
      for (const conflict of conflicts) {
        tx.conflicts.add(ConflictRejection.create(resource.id, conflict.check, details.title, tx.actor, tx.now, series.id));
      }
      tx.save();
      return { series: toDto(tx, series) };
    });
    if ("notBooked" in outcome) {
      throw new SeriesNotBookedError(outcome.notBooked, outcome.hasConflicts, outcome.message);
    }
    return outcome.series;
  }

  cancel(actor: string, id: number, input: unknown): Promise<SeriesCancellationDto> {
    const request = parse(cancelSeriesRequest, input);
    return this.#uow.write(actor, (tx) => {
      const series = found(tx.series.get(id), SeriesEntity, id);
      const bookings = tx.bookings.ofSeries(id).filter((b) => b.status === "Confirmed");
      const result = series.cancel(bookings, tx.actor, request.reason, siteNow(tx.now), tx.now);
      tx.save();
      return {
        series: toDto(tx, series),
        cancelledBookingIds: result.cancelled.map((b) => b.id),
        keptBookingIds: result.kept.map((b) => b.id),
      };
    });
  }
}

function plan(tx: Tx, resource: Resource, request: CreateSeriesRequest): Planned {
  const days = request.daysOfWeek && request.daysOfWeek.length > 0 ? (request.daysOfWeek as DayOfWeek[]) : null;
  const rule = new RecurrenceRule(request.frequency, request.interval ?? 1, request.firstDate, request.until, days);
  const from = siteTime(rule.firstDate, "00:00");
  const to = siteTime(addDays(rule.until, 1), "00:00");
  const booked = slotsOf(tx.bookings.near(resource.id, from, to, resource.bufferMinutes));
  const plans = SeriesPlanner.plan(resource, rule, request.startTime, request.endTime, request.attendees ?? 1, booked, siteNow(tx.now));
  return { rule, plans };
}

function toPreview(resource: Resource, rule: RecurrenceRule, plans: readonly OccurrencePlan[]): SeriesPreviewDto {
  return {
    resourceId: resource.id,
    resourceCode: resource.code,
    description: rule.describe(),
    free: plans.filter((p) => p.outcome === "Booked").length,
    conflicts: plans.filter((p) => p.outcome === "Conflict").length,
    unavailable: plans.filter((p) => p.outcome === "Unavailable").length,
    skipped: plans.filter((p) => p.outcome === "Skipped").length,
    occurrences: plans.map((p) => ({
      date: p.date,
      start: formatSiteTime(p.range.start),
      end: formatSiteTime(p.range.end),
      outcome: p.outcome,
      code: p.code,
      message: p.message,
      bookingId: null,
      bookingStatus: null,
      conflictingBookingIds: p.check.conflictingBookingIds,
    })),
  };
}

function toDto(tx: Tx, series: BookingSeries): SeriesDto {
  const bookings = tx.bookings.ofSeries(series.id);
  const rejections = tx.conflicts.ofSeries(series.id);
  const occurrences = series.occurrences.map((o): OccurrenceDto => {
    const range = series.rangeOn(o.date);
    const booking =
      o.outcome === "Booked"
        ? bookings.filter((b) => b.occurrenceDate === o.date).reduce<Booking | undefined>((first, b) => (first && first.id < b.id ? first : b), undefined)
        : undefined;
    const conflicting = rejections.filter((r) => r.date === o.date).flatMap((r) => r.conflictingBookingIds);
    return {
      date: o.date,
      start: formatSiteTime(range.start),
      end: formatSiteTime(range.end),
      outcome: o.outcome,
      code: o.code,
      message: o.message,
      bookingId: booking?.id ?? null,
      bookingStatus: booking?.status ?? null,
      conflictingBookingIds: [...new Set(conflicting)].sort((a, b) => a - b),
    };
  });
  return {
    id: series.id,
    resourceId: series.resourceId,
    resourceCode: tx.resources.codes([series.resourceId]).get(series.resourceId) ?? "",
    title: series.title,
    attendees: series.attendees,
    notes: series.notes,
    frequency: series.rule.frequency,
    interval: series.rule.interval,
    daysOfWeek: [...series.rule.days],
    firstDate: series.rule.firstDate,
    until: series.rule.until,
    startTime: series.startTime,
    endTime: series.endTime,
    description: series.rule.describe(),
    status: series.status,
    bookedBy: series.bookedBy,
    createdAt: series.createdAt,
    cancelledBy: series.cancelledBy,
    cancelledAt: series.cancelledAt,
    cancellationReason: series.cancellationReason,
    booked: series.countOf("Booked"),
    conflicts: series.countOf("Conflict"),
    unavailable: series.countOf("Unavailable"),
    skipped: series.countOf("Skipped"),
    allowedTransitions: series.allowedTransitions,
    occurrences,
  };
}
