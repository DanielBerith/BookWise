import { index, integer, sqliteTable, text } from "drizzle-orm/sqlite-core";

export const auditEntries = sqliteTable(
  "audit_entries",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    entityType: text("entity_type").notNull(),
    entityId: text("entity_id").notNull(),
    action: text("action").notNull(),
    summary: text("summary").notNull(),
    changes: text("changes").notNull(),
    actor: text("actor").notNull(),
    occurredAt: text("occurred_at").notNull(),
  },
  (t) => [index("ix_audit_entries_entity").on(t.entityType, t.entityId), index("ix_audit_entries_occurred_at").on(t.occurredAt)],
);

export const resourceTypes = sqliteTable("resource_types", {
  id: integer("id").primaryKey({ autoIncrement: true }),
  version: integer("version").notNull(),
  code: text("code").notNull().unique(),
  name: text("name").notNull(),
  createdAt: text("created_at").notNull(),
});

export const resources = sqliteTable(
  "resources",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    code: text("code").notNull().unique(),
    name: text("name").notNull(),
    resourceTypeId: integer("resource_type_id")
      .notNull()
      .references(() => resourceTypes.id),
    capacity: integer("capacity").notNull(),
    location: text("location"),
    bufferMinutes: integer("buffer_minutes").notNull(),
    cancellationCutoffHours: integer("cancellation_cutoff_hours").notNull(),
    isActive: integer("is_active", { mode: "boolean" }).notNull(),
    openingHours: text("opening_hours", { mode: "json" }).notNull().$type<{ day: string; opens: string; closes: string }[]>(),
    createdAt: text("created_at").notNull(),
  },
  (t) => [index("ix_resources_type").on(t.resourceTypeId)],
);

export const bookingSeries = sqliteTable(
  "booking_series",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    resourceId: integer("resource_id")
      .notNull()
      .references(() => resources.id),
    title: text("title").notNull(),
    attendees: integer("attendees").notNull(),
    notes: text("notes"),
    frequency: text("frequency").notNull(),
    interval: integer("interval").notNull(),
    days: text("days", { mode: "json" }).notNull().$type<string[]>(),
    firstDate: text("first_date").notNull(),
    until: text("until").notNull(),
    startTime: text("start_time").notNull(),
    endTime: text("end_time").notNull(),
    bookedBy: text("booked_by").notNull(),
    status: text("status").notNull(),
    createdAt: text("created_at").notNull(),
    cancelledBy: text("cancelled_by"),
    cancelledAt: text("cancelled_at"),
    cancellationReason: text("cancellation_reason"),
    occurrences: text("occurrences", { mode: "json" })
      .notNull()
      .$type<{ date: string; outcome: string; code: string | null; message: string | null }[]>(),
  },
  (t) => [index("ix_booking_series_resource").on(t.resourceId), index("ix_booking_series_first_date").on(t.firstDate)],
);

export const bookings = sqliteTable(
  "bookings",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    resourceId: integer("resource_id")
      .notNull()
      .references(() => resources.id),
    seriesId: integer("series_id").references(() => bookingSeries.id),
    occurrenceDate: text("occurrence_date"),
    start: text("start").notNull(),
    end: text("end").notNull(),
    title: text("title").notNull(),
    attendees: integer("attendees").notNull(),
    notes: text("notes"),
    cancellationCutoffHours: integer("cancellation_cutoff_hours").notNull(),
    status: text("status").notNull(),
    bookedBy: text("booked_by").notNull(),
    createdAt: text("created_at").notNull(),
    cancelledBy: text("cancelled_by"),
    cancelledAt: text("cancelled_at"),
    cancellationReason: text("cancellation_reason"),
  },
  (t) => [
    index("ix_bookings_resource_start").on(t.resourceId, t.status, t.start),
    index("ix_bookings_series").on(t.seriesId),
    index("ix_bookings_start").on(t.start),
  ],
);

export const conflictRejections = sqliteTable(
  "conflict_rejections",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    resourceId: integer("resource_id")
      .notNull()
      .references(() => resources.id),
    seriesId: integer("series_id").references(() => bookingSeries.id),
    start: text("start").notNull(),
    end: text("end").notNull(),
    title: text("title").notNull(),
    requestedBy: text("requested_by").notNull(),
    conflictingBookingIds: text("conflicting_booking_ids", { mode: "json" }).notNull().$type<number[]>(),
    message: text("message").notNull(),
    rejectedAt: text("rejected_at").notNull(),
  },
  (t) => [index("ix_conflict_rejections_resource").on(t.resourceId), index("ix_conflict_rejections_series").on(t.seriesId)],
);
