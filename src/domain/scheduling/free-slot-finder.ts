import { minutesBetween, SlotGrid, type SiteTime } from "./site-time.js";
import { TimeRange } from "./time-range.js";

/** Any start in a free window up to its end less the duration fits. */
export const FreeSlotFinder = {
  freeWindows(open: TimeRange, booked: Iterable<TimeRange>, bufferMinutes: number, durationMinutes: number, notBefore: SiteTime): TimeRange[] {
    const blocked = FreeSlotFinder.merge([...booked].map((b) => b.widen(bufferMinutes)).filter((b) => b.overlaps(open)));
    const windows: TimeRange[] = [];
    let cursor = Math.max(open.start, notBefore);
    for (const block of blocked) {
      addWindow(windows, cursor, Math.min(block.start, open.end), durationMinutes);
      cursor = Math.max(cursor, block.end);
    }
    addWindow(windows, cursor, open.end, durationMinutes);
    return windows;
  },

  merge(ranges: Iterable<TimeRange>): TimeRange[] {
    const merged: TimeRange[] = [];
    for (const range of [...ranges].sort((a, b) => a.start - b.start)) {
      const last = merged[merged.length - 1];
      if (last && range.start <= last.end) {
        merged[merged.length - 1] = new TimeRange(last.start, Math.max(last.end, range.end));
      } else {
        merged.push(range);
      }
    }
    return merged;
  },
};

function addWindow(windows: TimeRange[], from: SiteTime, to: SiteTime, durationMinutes: number): void {
  const start = SlotGrid.roundUp(from);
  const end = SlotGrid.roundDown(to);
  if (end > start && minutesBetween(start, end) >= durationMinutes) {
    windows.push(new TimeRange(start, end));
  }
}
