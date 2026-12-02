import { BusinessRuleError } from "../common/errors.js";
import { addMinutes, describeSiteTime, type SiteTime } from "../scheduling/site-time.js";

/** With a 24-hour cut-off, a booking on Tuesday at 10:00 can be cancelled or changed until Monday at 10:00. */
export const CancellationPolicy = {
  deadline(start: SiteTime, cutoffHours: number): SiteTime {
    return addMinutes(start, -cutoffHours * 60);
  },

  canChange(start: SiteTime, cutoffHours: number, now: SiteTime): boolean {
    return now <= CancellationPolicy.deadline(start, cutoffHours);
  },

  ensureCanChange(start: SiteTime, cutoffHours: number, now: SiteTime): void {
    if (CancellationPolicy.canChange(start, cutoffHours, now)) {
      return;
    }
    const rule = cutoffHours === 0 ? "until it starts" : `until ${cutoffHours} hour(s) before it starts`;
    throw new BusinessRuleError(
      "cancellation_cutoff_passed",
      `This booking could be cancelled or changed ${rule}; the deadline was ${describeSiteTime(CancellationPolicy.deadline(start, cutoffHours))}.`,
    );
  },
};
