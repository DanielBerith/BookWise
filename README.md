# BookWise

A resource booking engine. Rooms, desks, vehicles and other resources have a type, a capacity,
weekly opening hours and a buffer kept free between bookings. Bookings are checked for clashes
that take the buffer into account. Recurring bookings run daily or weekly until an end date and
report the outcome of every occurrence. Cancellation and changes are allowed until a cut-off. A
search finds free slots by resource type, date and duration.

Backend only: a TypeScript HTTP API on Node.js with Fastify, Drizzle ORM and SQLite
(better-sqlite3), split into domain, application, infrastructure and api layers, with Vitest
unit and integration tests.

## What is built

- **Resource types**: create, rename and list, for example meeting rooms, hot desks or pool
  vehicles. Free slots are searched per type.
- **Resources**: each has a unique code, a name, a type, an optional location and the following
  settings.
  - **Capacity**: how many people a booking can be for, from 1 to 500.
  - **Opening hours**: at most one period per day of the week, on the quarter hour. A day without
    hours is closed.
  - **Buffer**: minutes kept free before and after every booking, for cleaning or handover. From 0
    to 120, in steps of 5.
  - **Cancellation cut-off**: hours before the start after which a booking can no longer be
    cancelled or changed. From 0 to 168.
  - The capacity cannot drop below an upcoming booking, and new opening hours must still fit
    every upcoming booking.
  - A resource with upcoming bookings cannot be deactivated, and an inactive resource cannot be
    booked.
- **Bookings with conflict detection**: a booking is for one resource on one day, from a start
  to an end time on the quarter hour. It has a title, a number of attendees and optional notes.
  A time can be booked when all of the following hold, checked in this order:
  - it starts and ends on the quarter hour and does not run into the next day;
  - it has not started yet;
  - it is at most 365 days ahead;
  - the attendees fit the capacity;
  - the resource is open that day, and the time is within its opening hours;
  - it is clear of every confirmed booking plus the buffer, on both sides.

  With a 15-minute buffer, a booking ending at 10:00 leaves the resource free from 10:15, and a
  new booking must also end by 08:45 before one starting at 09:00. A clash is answered with `409`
  and the clashing bookings, and says whether the times overlap or only the buffer is in the way.
  Two requests for the same time at the same moment cannot both succeed.
- **Turned-down requests are recorded**: every request that clashes with other bookings is stored
  with the bookings in its way and can be listed. Requests turned down for any other reason, such
  as a closed day, are not stored.
- **Recurring bookings**: a series repeats every day, or every week on chosen days of the week,
  every 1 to 12 days or weeks, from a first date to an end date at most a year later.
  - Every occurrence is checked and reported as booked, conflict (with the clashing bookings),
    unavailable (for example outside that day's hours) or skipped (the resource is closed that
    day, so a daily series on a weekday resource books the weekdays).
  - By default the free occurrences are booked and the others reported. With `AllOrNothing`,
    nothing is booked unless every occurrence on an open day is free.
  - Clashes are recorded either way.
  - A preview shows the same report without booking anything.
  - Each occurrence becomes a booking of its own, which can be moved or cancelled on its own.
  - Cancelling the series cancels every booking of it whose cut-off has not passed, and reports
    the ones it had to keep.
- **Cancellation with a cut-off**: a booking can be cancelled or changed until its cut-off before
  it starts. With a 24-hour cut-off, a booking on Tuesday at 10:00 can be cancelled until Monday
  at 10:00.
  - The cut-off is taken from the resource when the booking is made, so later changes to the
    resource do not change existing bookings.
  - A cancellation reason is optional.
  - Statuses: `Confirmed → Cancelled`. Any other status change is rejected with `409 Conflict`.
  - A move is checked against the other bookings like a new booking.
- **Free slot search**: `GET /api/availability` takes a resource type, a date, a duration and
  optionally a number of attendees and part of the day.
  - It returns every active resource of the type with room for the booking. Each comes with its
    free windows on the quarter hour, the latest start in each window and the first free start.
  - The windows are clear of bookings and their buffer, and today's windows start after the
    current time.
  - Resources are ordered by the first free start, then the smallest capacity that fits.
  - `GET /api/availability/next` finds the earliest slot on any resource of the type, day by day,
    for up to 60 days.
- **Resource schedule and slot check**:
  - the schedule shows a resource's bookings on a day, the time their buffer blocks and the free
    windows left;
  - the check says whether a time could be booked, and why not, without booking it. It can leave
    out a booking that is being moved.
- **Audit trail**: every insert, update and delete is written to an audit table in the same
  transaction. Each entry records the changed values (for example the old and new opening
  hours), the actor (from the `X-Actor` header) and the time. Status changes are summarised as
  "Status changed from X to Y".
- **Domain events**: `BookingCreated`, `BookingCancelled` and `BookingConflictRejected`, the
  last with the clashing bookings. They are published after the transaction commits to any
  handler registered on the event dispatcher. No handlers are registered yet; they are the hook
  for the features below.
- **Lists**: every list endpoint supports filters plus `page` and `pageSize` (max 100). Each
  returns `items`, `page`, `pageSize`, `totalCount`, `totalPages`, `hasPreviousPage` and
  `hasNextPage`.
- **Concurrency**: every write runs in one SQLite transaction that takes the write lock before it
  reads, so the clash check and the booking it allows cannot be split by another request. Every
  record also has a version number, and saving a stale copy returns `409 Conflict`.
- **Seed data** covering each case above. The bookings are made as of 14 days ago, so that today
  the seed contains:
  - a past booking;
  - two bookings back to back with the buffer between them;
  - requests turned down for an overlap and for the buffer alone;
  - a booking cancelled before its cut-off, a moved booking, and a booking whose cut-off has
    passed;
  - a weekly series with a clash;
  - a daily series that skips the weekend and has a clash;
  - a series with occurrences outside the opening hours;
  - a cancelled series, and an all-or-nothing series that was turned down;
  - a resource without bookings and an inactive one.

## Not built yet

These are deliberately left for later. The domain events above leave room for them, and so does
the design: turned-down requests are stored for a waitlist to pick up, and bookings have a
status table that more statuses can join.

- Approval for restricted resources
- Waitlists
- Check-in and no-shows
- Time zones: all times are in one site time, taken as the server's UTC clock
- Calendar sync
- Notifications

Authentication is also outside the current scope: the `X-Actor` header only labels audit
entries and bookings.

## Requirements

- Node.js 22 or later, with npm

## Build, run and test

From the repository root:

```bash
npm install
npm run build
npm test
npm start
```

`npm test` runs the unit and integration tests; `npm run test:unit` and
`npm run test:integration` run one group, and `npm run typecheck` checks the types of the
source and the tests. `npm run dev` starts the API from the TypeScript sources without a build.

The API listens on `http://localhost:5085`. On start-up it applies the migrations in `drizzle/`
to a SQLite file named `bookwise.db` in the current folder, then loads the seed data if the
database is empty, with dates relative to today. Delete the file to start over.

Settings are read from environment variables:

| Variable | Default | Meaning |
| --- | --- | --- |
| `PORT` | `5085` | Port to listen on |
| `HOST` | `127.0.0.1` | Address to listen on |
| `DATABASE_PATH` | `bookwise.db` | SQLite database file |
| `SEED_SAMPLE_DATA` | `true` | Load sample data into an empty database |
| `LOG_LEVEL` | `info` | Log level (`fatal`, `error`, `warn`, `info`, `debug`) |

To add a migration after changing `src/infrastructure/persistence/schema.ts`:

```bash
npm run db:generate
```

## Example requests

The ids refer to the seed data in a new database: resource type 1 is meeting rooms and 2 hot
desks; resource 1 is `ROOM-A`, 2 `ROOM-B` and 6 `DESK-2`; series 1 is the weekly stand-up.

```bash
MONDAY=$(date -d 'next monday' +%F)

# Meeting rooms with an hour free for four people next Monday, earliest first
curl "http://localhost:5085/api/availability?resourceTypeId=1&date=$MONDAY&durationMinutes=60&attendees=4"

# The first eight-hour slot on any hot desk
curl "http://localhost:5085/api/availability/next?resourceTypeId=2&durationMinutes=480"

# ROOM-B's day: bookings, the time their buffer blocks and the free windows
curl "http://localhost:5085/api/resources/2/schedule?date=$MONDAY"

# Check a time without booking it
curl "http://localhost:5085/api/resources/2/check?date=$MONDAY&startTime=09:30&endTime=10:30"

# Book a desk; booking the same time again returns 409 with the clashing booking
curl -X POST http://localhost:5085/api/bookings -H "X-Actor: user1" \
     -H "Content-Type: application/json" \
     -d "{\"resourceId\":6,\"date\":\"$MONDAY\",\"startTime\":\"09:00\",\"endTime\":\"12:00\",\"title\":\"Focus time\"}"

# Preview a weekly series on Tuesdays and Thursdays, then book it
SERIES="{\"resourceId\":1,\"title\":\"Design review\",\"startTime\":\"14:00\",\"endTime\":\"15:00\",\"frequency\":\"Weekly\",\"daysOfWeek\":[\"Tuesday\",\"Thursday\"],\"firstDate\":\"$MONDAY\",\"until\":\"$(date -d 'next monday + 27 days' +%F)\"}"
curl -X POST http://localhost:5085/api/series/preview -H "Content-Type: application/json" -d "$SERIES"
curl -X POST http://localhost:5085/api/series -H "X-Actor: user1" -H "Content-Type: application/json" -d "$SERIES"

# How each occurrence of the stand-up series turned out, and every turned-down request
curl "http://localhost:5085/api/series/1"
curl "http://localhost:5085/api/conflicts"

# Cancel a booking with a reason, then read its audit history
curl -X POST http://localhost:5085/api/bookings/7/cancel -H "X-Actor: user8" \
     -H "Content-Type: application/json" -d '{"reason":"Workshop postponed"}'
curl "http://localhost:5085/api/audit?entityType=Booking&entityId=7"
```

## Endpoints

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/api/resource-types` | List (`search`, paging) |
| GET | `/api/resource-types/{id}` | One type with its number of resources |
| POST | `/api/resource-types` | Create (`code`, `name`) |
| PUT | `/api/resource-types/{id}` | Rename |
| GET | `/api/resources` | List (`search`, `resourceTypeId`, `isActive`, `minCapacity`, paging) |
| GET | `/api/resources/{id}` | One resource with its opening hours |
| POST | `/api/resources` | Create (`code`, `name`, `resourceTypeId`, `capacity`, optional `location`, `bufferMinutes`, `cancellationCutoffHours`, and `openingHours` of `day`, `opens`, `closes`) |
| PUT | `/api/resources/{id}` | Change name, type, capacity, location, buffer and cut-off |
| PUT | `/api/resources/{id}/opening-hours` | Replace the weekly opening hours |
| POST | `/api/resources/{id}/deactivate`, `/activate` | Change the active flag |
| GET | `/api/resources/{id}/schedule` | Bookings, blocked time and free windows on a day (`date`, default today) |
| GET | `/api/resources/{id}/check` | Whether a time can be booked (`date`, `startTime`, `endTime`, `attendees`, `excludeBookingId`) |
| GET | `/api/bookings` | List (`resourceId`, `resourceTypeId`, `seriesId`, `status`, `bookedBy`, `search`, `from`, `to`, paging) |
| GET | `/api/bookings/{id}` | One booking with its cancellation deadline |
| POST | `/api/bookings` | Book (`resourceId`, `date`, `startTime`, `endTime`, `title`, optional `attendees`, `notes`) |
| PUT | `/api/bookings/{id}` | Move or change a booking until its cut-off |
| POST | `/api/bookings/{id}/cancel` | Cancel until the cut-off (optional `reason`) |
| GET | `/api/series` | List (`resourceId`, `status`, `bookedBy`, paging) |
| GET | `/api/series/{id}` | One series with the outcome of every occurrence |
| POST | `/api/series/preview` | Check every occurrence without booking |
| POST | `/api/series` | Book a series (`resourceId`, `title`, `startTime`, `endTime`, `frequency`, `firstDate`, `until`, optional `interval`, `daysOfWeek`, `attendees`, `notes`, `conflictMode`) |
| POST | `/api/series/{id}/cancel` | Cancel the series and its bookings that are still open to change (optional `reason`) |
| GET | `/api/availability` | Free slots per resource (`resourceTypeId`, `date`, `durationMinutes`, optional `attendees`, `from`, `to`) |
| GET | `/api/availability/next` | The earliest slot (`resourceTypeId`, `durationMinutes`, optional `attendees`, `fromDate`, `days`, `from`, `to`) |
| GET | `/api/conflicts` | Turned-down requests (`resourceId`, `seriesId`, `requestedBy`, `from`, `to`, paging) |
| GET | `/api/conflicts/{id}` | One turned-down request |
| GET | `/api/audit` | Audit entries (`entityType`, `entityId`, `action`, `actor`, `from`, `to`, paging) |

Errors use problem details (`application/problem+json`):

- `400` for invalid input, with field errors, and for unreadable bodies.
- `404` for unknown records and routes.
- `409` for clashes and invalid status changes, with a `code`, and for duplicates and stale
  updates.
  - A clash adds `conflicts` and the `rejectionId` of the recorded request.
  - A series that was not booked adds `series`, the report of every occurrence.
- `422` for broken business rules, with a `code` such as `closed`, `outside_opening_hours` or
  `cancellation_cutoff_passed`.

## Project layout

```
src/
  domain/          Resources, bookings, series, slot rules, conflict detection, free slot calculation
  application/     Use cases, request validation, paging, DTOs, repository ports
  infrastructure/  Drizzle schema and repositories, change tracking with audit, events, seed data
  api/             Fastify routes, error mapping, settings, server start-up
drizzle/           Generated SQL migrations
test/
  unit/            Domain and validation rules, no database
  integration/     The HTTP API against an in-memory SQLite database, including concurrent requests
```

Calculation and rule logic lives in plain classes without database access:

- `SlotChecker`, `ConflictDetector`, `FreeSlotFinder` and `AvailabilityCalculator`;
- `RecurrenceRule` and `SeriesPlanner`, which plan a series occurrence by occurrence;
- `CancellationPolicy` and the status transition tables.

Routes only read the request and call an application service. Times come from a `Clock`, so
tests use a manual clock.

## License

Released under the MIT License. See [LICENSE](LICENSE).
