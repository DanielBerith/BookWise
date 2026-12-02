import { startOfDay, type DateOnly } from "../common/dates.js";

/** All bookings are in one site time, the clock's UTC time read without an offset; time zones are not supported yet. */
export type SiteTime = number;

export type TimeOfDay = string;

export const DaysOfWeek = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"] as const;
export type DayOfWeek = (typeof DaysOfWeek)[number];

const minuteMs = 60_000;
const timePattern = /^([01]\d|2[0-3]):([0-5]\d)$/;

export function minutesOf(time: TimeOfDay): number {
  const match = timePattern.exec(time);
  if (!match) {
    throw new RangeError(`${time} is not a time of day in the form HH:mm.`);
  }
  return Number(match[1]) * 60 + Number(match[2]);
}

export function siteTime(date: DateOnly, time: TimeOfDay): SiteTime {
  return startOfDay(date).getTime() + minutesOf(time) * minuteMs;
}

export function siteNow(now: Date): SiteTime {
  return now.getTime();
}

export function addMinutes(time: SiteTime, minutes: number): SiteTime {
  return time + minutes * minuteMs;
}

export function minutesBetween(from: SiteTime, to: SiteTime): number {
  return (to - from) / minuteMs;
}

export function dateAt(time: SiteTime): DateOnly {
  return new Date(time).toISOString().slice(0, 10);
}

export function timeAt(time: SiteTime): TimeOfDay {
  return new Date(time).toISOString().slice(11, 16);
}

/** "2026-03-16T09:00:00", the form used in requests, answers and the database. */
export function formatSiteTime(time: SiteTime): string {
  return new Date(time).toISOString().slice(0, 19);
}

export function parseSiteTime(text: string): SiteTime {
  return Date.parse(`${text}Z`);
}

export function describeSiteTime(time: SiteTime): string {
  return `${dateAt(time)} ${timeAt(time)}`;
}

export function dayOfWeek(date: DateOnly): DayOfWeek {
  return DaysOfWeek[(startOfDay(date).getUTCDay() + 6) % 7] as DayOfWeek;
}

/** Monday 0 to Sunday 6. */
export function dayIndex(day: DayOfWeek): number {
  return DaysOfWeek.indexOf(day);
}

/** Bookings and opening hours start and end on a quarter of an hour. */
export const SlotGrid = {
  minutes: 15,

  isOnGrid(time: SiteTime): boolean {
    return time % (SlotGrid.minutes * minuteMs) === 0;
  },

  isTimeOnGrid(time: TimeOfDay): boolean {
    return minutesOf(time) % SlotGrid.minutes === 0;
  },

  roundUp(time: SiteTime): SiteTime {
    const step = SlotGrid.minutes * minuteMs;
    return Math.ceil(time / step) * step;
  },

  roundDown(time: SiteTime): SiteTime {
    const step = SlotGrid.minutes * minuteMs;
    return Math.floor(time / step) * step;
  },
};
