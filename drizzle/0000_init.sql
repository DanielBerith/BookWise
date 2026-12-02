CREATE TABLE `audit_entries` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`entity_type` text NOT NULL,
	`entity_id` text NOT NULL,
	`action` text NOT NULL,
	`summary` text NOT NULL,
	`changes` text NOT NULL,
	`actor` text NOT NULL,
	`occurred_at` text NOT NULL
);
--> statement-breakpoint
CREATE INDEX `ix_audit_entries_entity` ON `audit_entries` (`entity_type`,`entity_id`);--> statement-breakpoint
CREATE INDEX `ix_audit_entries_occurred_at` ON `audit_entries` (`occurred_at`);--> statement-breakpoint
CREATE TABLE `booking_series` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`resource_id` integer NOT NULL,
	`title` text NOT NULL,
	`attendees` integer NOT NULL,
	`notes` text,
	`frequency` text NOT NULL,
	`interval` integer NOT NULL,
	`days` text NOT NULL,
	`first_date` text NOT NULL,
	`until` text NOT NULL,
	`start_time` text NOT NULL,
	`end_time` text NOT NULL,
	`booked_by` text NOT NULL,
	`status` text NOT NULL,
	`created_at` text NOT NULL,
	`cancelled_by` text,
	`cancelled_at` text,
	`cancellation_reason` text,
	`occurrences` text NOT NULL,
	FOREIGN KEY (`resource_id`) REFERENCES `resources`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE INDEX `ix_booking_series_resource` ON `booking_series` (`resource_id`);--> statement-breakpoint
CREATE INDEX `ix_booking_series_first_date` ON `booking_series` (`first_date`);--> statement-breakpoint
CREATE TABLE `bookings` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`resource_id` integer NOT NULL,
	`series_id` integer,
	`occurrence_date` text,
	`start` text NOT NULL,
	`end` text NOT NULL,
	`title` text NOT NULL,
	`attendees` integer NOT NULL,
	`notes` text,
	`cancellation_cutoff_hours` integer NOT NULL,
	`status` text NOT NULL,
	`booked_by` text NOT NULL,
	`created_at` text NOT NULL,
	`cancelled_by` text,
	`cancelled_at` text,
	`cancellation_reason` text,
	FOREIGN KEY (`resource_id`) REFERENCES `resources`(`id`) ON UPDATE no action ON DELETE no action,
	FOREIGN KEY (`series_id`) REFERENCES `booking_series`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE INDEX `ix_bookings_resource_start` ON `bookings` (`resource_id`,`status`,`start`);--> statement-breakpoint
CREATE INDEX `ix_bookings_series` ON `bookings` (`series_id`);--> statement-breakpoint
CREATE INDEX `ix_bookings_start` ON `bookings` (`start`);--> statement-breakpoint
CREATE TABLE `conflict_rejections` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`resource_id` integer NOT NULL,
	`series_id` integer,
	`start` text NOT NULL,
	`end` text NOT NULL,
	`title` text NOT NULL,
	`requested_by` text NOT NULL,
	`conflicting_booking_ids` text NOT NULL,
	`message` text NOT NULL,
	`rejected_at` text NOT NULL,
	FOREIGN KEY (`resource_id`) REFERENCES `resources`(`id`) ON UPDATE no action ON DELETE no action,
	FOREIGN KEY (`series_id`) REFERENCES `booking_series`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE INDEX `ix_conflict_rejections_resource` ON `conflict_rejections` (`resource_id`);--> statement-breakpoint
CREATE INDEX `ix_conflict_rejections_series` ON `conflict_rejections` (`series_id`);--> statement-breakpoint
CREATE TABLE `resource_types` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`code` text NOT NULL,
	`name` text NOT NULL,
	`created_at` text NOT NULL
);
--> statement-breakpoint
CREATE UNIQUE INDEX `resource_types_code_unique` ON `resource_types` (`code`);--> statement-breakpoint
CREATE TABLE `resources` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`code` text NOT NULL,
	`name` text NOT NULL,
	`resource_type_id` integer NOT NULL,
	`capacity` integer NOT NULL,
	`location` text,
	`buffer_minutes` integer NOT NULL,
	`cancellation_cutoff_hours` integer NOT NULL,
	`is_active` integer NOT NULL,
	`opening_hours` text NOT NULL,
	`created_at` text NOT NULL,
	FOREIGN KEY (`resource_type_id`) REFERENCES `resource_types`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE UNIQUE INDEX `resources_code_unique` ON `resources` (`code`);--> statement-breakpoint
CREATE INDEX `ix_resources_type` ON `resources` (`resource_type_id`);