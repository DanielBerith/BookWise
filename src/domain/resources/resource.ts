import type { DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import type { TimeRange } from "../scheduling/time-range.js";
import { WeeklyHours, type OpeningHours } from "../scheduling/weekly-hours.js";

export interface ResourceDetails {
  name: string;
  resourceTypeId: number;
  capacity: number;
  location: string | null;
  bufferMinutes: number;
  cancellationCutoffHours: number;
}

export interface ResourceState extends ResourceDetails {
  id: number;
  version: number;
  code: string;
  isActive: boolean;
  openingHours: OpeningHours[];
  createdAt: Date;
}

export class Resource extends AggregateRoot {
  static readonly CodeMaxLength = 20;
  static readonly NameMaxLength = 100;
  static readonly LocationMaxLength = 100;
  static readonly MaxCapacity = 500;
  static readonly MaxBufferMinutes = 120;
  static readonly BufferStepMinutes = 5;
  static readonly MaxCancellationCutoffHours = 168;

  readonly code: string;
  readonly createdAt: Date;
  #state: ResourceState;

  private constructor(state: ResourceState) {
    super(state.id, state.version);
    this.code = state.code;
    this.createdAt = state.createdAt;
    this.#state = { ...state, openingHours: [...state.openingHours] };
  }

  static create(code: string, details: ResourceDetails, openingHours: readonly OpeningHours[], now: Date): Resource {
    return new Resource({
      id: 0,
      version: 0,
      code: Guard.code(code, "Code", Resource.CodeMaxLength),
      ...checked(details),
      isActive: true,
      openingHours: WeeklyHours.validate(openingHours),
      createdAt: now,
    });
  }

  static restore(state: ResourceState): Resource {
    return new Resource(state);
  }

  get name(): string {
    return this.#state.name;
  }

  get resourceTypeId(): number {
    return this.#state.resourceTypeId;
  }

  get capacity(): number {
    return this.#state.capacity;
  }

  get location(): string | null {
    return this.#state.location;
  }

  get bufferMinutes(): number {
    return this.#state.bufferMinutes;
  }

  get cancellationCutoffHours(): number {
    return this.#state.cancellationCutoffHours;
  }

  get isActive(): boolean {
    return this.#state.isActive;
  }

  get openingHours(): readonly OpeningHours[] {
    return this.#state.openingHours;
  }

  openOn(date: DateOnly): TimeRange | null {
    return WeeklyHours.openOn(this.#state.openingHours, date);
  }

  update(details: ResourceDetails, largestUpcomingBooking: number): void {
    if (details.capacity < largestUpcomingBooking) {
      throw new BusinessRuleError(
        "capacity_below_bookings",
        `Resource ${this.code} has an upcoming booking for ${largestUpcomingBooking} people, so its capacity cannot drop to ${details.capacity}.`,
      );
    }
    Object.assign(this.#state, checked(details));
  }

  setOpeningHours(openingHours: readonly OpeningHours[], upcomingBookings: readonly TimeRange[]): void {
    const week = WeeklyHours.validate(openingHours);
    const outside = upcomingBookings
      .filter((b) => !WeeklyHours.openOn(week, b.date)?.contains(b))
      .sort((a, b) => a.start - b.start);
    const first = outside[0];
    if (first) {
      throw new BusinessRuleError(
        "bookings_outside_new_hours",
        `${outside.length} upcoming booking(s) would fall outside the new opening hours, the first on ${first.toString()}.`,
      );
    }
    this.#state.openingHours = week;
  }

  deactivate(upcomingBookings: number): void {
    if (!this.#state.isActive) {
      throw new BusinessRuleError("resource_already_inactive", `Resource ${this.code} is already inactive.`);
    }
    if (upcomingBookings > 0) {
      throw new BusinessRuleError(
        "resource_has_upcoming_bookings",
        `Resource ${this.code} has ${upcomingBookings} upcoming booking(s); cancel them before deactivating it.`,
      );
    }
    this.#state.isActive = false;
  }

  activate(): void {
    if (this.#state.isActive) {
      throw new BusinessRuleError("resource_already_active", `Resource ${this.code} is already active.`);
    }
    this.#state.isActive = true;
  }

  ensureActive(): void {
    if (!this.#state.isActive) {
      throw new BusinessRuleError("resource_inactive", `Resource ${this.code} is inactive and cannot be booked.`);
    }
  }

  ensureFits(attendees: number): void {
    Guard.range(attendees, "Attendees", 1, Resource.MaxCapacity);
    if (attendees > this.#state.capacity) {
      throw new BusinessRuleError("over_capacity", `Resource ${this.code} holds ${this.#state.capacity}; ${attendees} were requested.`);
    }
  }
}

function checked(details: ResourceDetails): ResourceDetails {
  const name = Guard.text(details.name, "Name", Resource.NameMaxLength);
  const capacity = Guard.range(details.capacity, "Capacity", 1, Resource.MaxCapacity);
  const location = Guard.optionalText(details.location, "Location", Resource.LocationMaxLength);
  const bufferMinutes = Guard.range(details.bufferMinutes, "Buffer", 0, Resource.MaxBufferMinutes);
  if (bufferMinutes % Resource.BufferStepMinutes !== 0) {
    throw new BusinessRuleError("invalid_buffer", `The buffer must be a multiple of ${Resource.BufferStepMinutes} minutes.`);
  }
  const cancellationCutoffHours = Guard.range(details.cancellationCutoffHours, "Cancellation cut-off", 0, Resource.MaxCancellationCutoffHours);
  return { name, resourceTypeId: details.resourceTypeId, capacity, location, bufferMinutes, cancellationCutoffHours };
}
