import { buildApp, type App } from "../../../src/api/app.js";
import { addDays, type DateOnly } from "../../../src/domain/common/dates.js";
import { applyMigrations, openDatabase, type AppDatabase } from "../../../src/infrastructure/persistence/database.js";
import { seedSampleData } from "../../../src/infrastructure/seeding/sample-data.js";
import { ManualClock } from "../../../src/infrastructure/time/clocks.js";
import { created, EventRecorder, ok, TestClient, uniqueCode, type ApiResponse } from "./client.js";

export const StartTime = new Date("2026-03-16T09:00:00Z");
export const Monday: DateOnly = "2026-03-16";
export const Tuesday = addDays(Monday, 1);
export const Wednesday = addDays(Monday, 2);
export const Saturday = addDays(Monday, 5);
export const NextMonday = addDays(Monday, 7);
export const EventTypes = ["BookingCreated", "BookingCancelled", "BookingConflictRejected"] as const;

/** "2026-03-17T09:00:00", the way times appear in answers. */
export function at(date: DateOnly, time: string): string {
  return `${date}T${time}:00`;
}

export interface Hours {
  day: string;
  opens: string;
  closes: string;
}

export function hours(opens: string, closes: string, ...days: string[]): Hours[] {
  return days.map((day) => ({ day, opens, closes }));
}

export function weekdays(opens = "08:00", closes = "18:00"): Hours[] {
  return hours(opens, closes, "Monday", "Tuesday", "Wednesday", "Thursday", "Friday");
}

export interface TestApp {
  app: App;
  database: AppDatabase;
  clock: ManualClock;
  client: TestClient;
  api: BookApi;
  events: EventRecorder;
  close(): Promise<void>;
}

export async function startApp(options: { seed?: boolean; actor?: string } = {}): Promise<TestApp> {
  const database = openDatabase(":memory:");
  applyMigrations(database);
  const clock = new ManualClock(StartTime);
  const app = buildApp({ database, clock });
  const events = new EventRecorder();
  for (const type of EventTypes) {
    app.events.register(type, events.handle);
  }
  if (options.seed) {
    await seedSampleData(app.servicesAt, clock);
  }
  await app.server.ready();
  const client = new TestClient(app.server, options.actor ?? "user1");
  return { app, database, clock, client, api: new BookApi(client), events, close: () => app.server.close() };
}

export interface ResourceOptions {
  capacity?: number;
  buffer?: number;
  cutoff?: number;
  hours?: Hours[];
  code?: string;
}

export interface SeriesOptions {
  start?: string;
  end?: string;
  days?: string[];
  mode?: string;
  title?: string;
}

export class BookApi {
  readonly client: TestClient;

  constructor(client: TestClient) {
    this.client = client;
  }

  as(actor: string): BookApi {
    return new BookApi(this.client.as(actor));
  }

  async type(): Promise<any> {
    return created(await this.client.post("/api/resource-types", { code: uniqueCode("T"), name: "Resource type" }));
  }

  postResource(resourceTypeId: number, { capacity = 8, buffer = 15, cutoff = 24, hours: open = weekdays(), code }: ResourceOptions = {}): Promise<ApiResponse> {
    return this.client.post("/api/resources", {
      code: code ?? uniqueCode("R"),
      name: "Resource",
      resourceTypeId,
      capacity,
      location: "Floor 1",
      bufferMinutes: buffer,
      cancellationCutoffHours: cutoff,
      openingHours: open,
    });
  }

  async resourceOf(resourceTypeId: number, options: ResourceOptions = {}): Promise<any> {
    return created(await this.postResource(resourceTypeId, options));
  }

  async resource(options: ResourceOptions = {}): Promise<any> {
    return this.resourceOf((await this.type()).id, options);
  }

  postBooking(resourceId: number, date: DateOnly, startTime: string, endTime: string, attendees?: number, title = "Meeting"): Promise<ApiResponse> {
    return this.client.post("/api/bookings", { resourceId, date, startTime, endTime, title, attendees });
  }

  async book(resourceId: number, date: DateOnly, startTime: string, endTime: string, attendees?: number, title = "Meeting"): Promise<any> {
    return created(await this.postBooking(resourceId, date, startTime, endTime, attendees, title));
  }

  async booking(id: number): Promise<any> {
    return ok(await this.client.get(`/api/bookings/${id}`));
  }

  putBooking(id: number, date: DateOnly, startTime: string, endTime: string, attendees?: number, title = "Meeting"): Promise<ApiResponse> {
    return this.client.put(`/api/bookings/${id}`, { date, startTime, endTime, title, attendees });
  }

  cancel(id: number, reason?: string): Promise<ApiResponse> {
    return this.client.post(`/api/bookings/${id}/cancel`, reason === undefined ? undefined : { reason });
  }

  seriesRequest(resourceId: number, frequency: string, firstDate: DateOnly, until: DateOnly, options: SeriesOptions = {}): Record<string, unknown> {
    return {
      resourceId,
      title: options.title ?? "Stand-up",
      startTime: options.start ?? "09:00",
      endTime: options.end ?? "10:00",
      frequency,
      firstDate,
      until,
      daysOfWeek: options.days,
      conflictMode: options.mode,
    };
  }

  postSeries(request: Record<string, unknown>): Promise<ApiResponse> {
    return this.client.post("/api/series", request);
  }

  async series(request: Record<string, unknown>): Promise<any> {
    return created(await this.postSeries(request));
  }

  async list(url: string): Promise<any> {
    return ok(await this.client.get(url));
  }
}
