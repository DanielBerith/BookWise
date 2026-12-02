import type { Clock } from "../../application/common/ports.js";

export class SystemClock implements Clock {
  now(): Date {
    return new Date();
  }
}

/** A clock stopped at one moment; the sample data is entered as of a moment in the past. */
export class FixedClock implements Clock {
  readonly #now: number;

  constructor(now: Date) {
    this.#now = now.getTime();
  }

  now(): Date {
    return new Date(this.#now);
  }
}

/** A clock that moves only when told to, for the tests. It never moves back. */
export class ManualClock implements Clock {
  #now: number;

  constructor(start: Date) {
    this.#now = start.getTime();
  }

  now(): Date {
    return new Date(this.#now);
  }

  set(moment: Date): void {
    this.#now = Math.max(this.#now, moment.getTime());
  }
}
