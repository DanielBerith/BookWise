import { describe, expect, it } from "vitest";
import { Booking } from "../../../src/domain/bookings/booking.js";
import type { BookingCancelled, BookingCreated } from "../../../src/domain/bookings/booking-events.js";
import { InvalidStatusTransitionError } from "../../../src/domain/common/errors.js";
import { at, book, codeOf, details, Monday, Now, range, room, Stamp, Tuesday, Wednesday } from "../support/test-data.js";

describe("Booking", () => {
  it("starts confirmed and raises an event", () => {
    const resource = room({ cutoff: 24 });
    const booking = Booking.create(resource, range(Tuesday, "10:00", "11:00"), { title: " Planning ", attendees: 4, notes: " Bring laptops " }, "user1", Stamp);
    booking.assignId(3);
    expect(booking.status).toBe("Confirmed");
    expect(booking.resourceId).toBe(1);
    expect(booking.title).toBe("Planning");
    expect(booking.notes).toBe("Bring laptops");
    expect(booking.attendees).toBe(4);
    expect(booking.cancellationCutoffHours).toBe(24);
    expect(booking.cancellationDeadline).toBe(at(Monday, "10:00"));
    expect(booking.seriesId).toBeNull();
    expect(booking.occurrenceDate).toBeNull();

    const events = booking.dequeueEvents() as BookingCreated[];
    expect(events).toHaveLength(1);
    expect(events[0]).toMatchObject({ type: "BookingCreated", bookingId: 3, start: "2026-03-17T10:00:00", bookedBy: "user1", seriesId: null });
  });

  it("cannot be for more people than the resource holds", () => {
    expect(codeOf(() => book(room({ capacity: 4 }), range(Tuesday, "10:00", "11:00"), 5))).toBe("over_capacity");
    expect(codeOf(() => book(room(), range(Tuesday, "10:00", "11:00"), 0))).toBe("out_of_range");
  });

  it("cannot be made on an inactive resource", () => {
    const resource = room();
    resource.deactivate(0);
    expect(codeOf(() => book(resource, range(Tuesday, "10:00", "11:00")))).toBe("resource_inactive");
  });

  it("needs a title", () => {
    expect(codeOf(() => book(room(), range(Tuesday, "10:00", "11:00"), 1, " "))).toBe("required");
  });

  it("keeps the cut-off it was made with", () => {
    const resource = room({ cutoff: 2 });
    const booking = book(resource, range(Tuesday, "10:00", "11:00"));
    resource.update(details({ cutoff: 48 }), 0);
    expect(booking.cancellationCutoffHours).toBe(2);
    expect(booking.canChange(at(Tuesday, "07:00"))).toBe(true);
  });

  it("records who cancelled it and why before the cut-off", () => {
    const booking = book(room({ cutoff: 24 }), range(Tuesday, "10:00", "11:00"));
    booking.dequeueEvents();
    booking.cancel("user2", " Plans changed ", Now, Stamp);
    expect(booking.status).toBe("Cancelled");
    expect(booking.cancelledBy).toBe("user2");
    expect(booking.cancelledAt).toEqual(Stamp);
    expect(booking.cancellationReason).toBe("Plans changed");
    expect(booking.allowedTransitions).toEqual([]);
    const events = booking.dequeueEvents() as BookingCancelled[];
    expect(events).toHaveLength(1);
    expect(events[0]).toMatchObject({ type: "BookingCancelled", reason: "Plans changed", cancelledBy: "user2" });
  });

  it("cannot be cancelled after the cut-off", () => {
    const booking = book(room({ cutoff: 24 }), range(Tuesday, "08:00", "09:00"));
    expect(codeOf(() => booking.cancel("user1", null, Now, Stamp))).toBe("cancellation_cutoff_passed");
    expect(booking.status).toBe("Confirmed");
  });

  it("cannot be cancelled twice", () => {
    const booking = book(room(), range(Tuesday, "10:00", "11:00"));
    booking.cancel("user1", null, Now, Stamp);
    expect(() => booking.cancel("user1", null, Now, Stamp)).toThrow(InvalidStatusTransitionError);
    expect(() => booking.cancel("user1", null, Now, Stamp)).toThrow("Booking cannot move from Cancelled to Cancelled.");
  });

  it("can be moved and changed before the cut-off", () => {
    const resource = room();
    const booking = book(resource, range(Tuesday, "10:00", "11:00"));
    booking.change(resource, range(Wednesday, "14:00", "15:30"), { title: "Review", attendees: 6, notes: null }, Now);
    expect(booking.start).toBe(at(Wednesday, "14:00"));
    expect(booking.end).toBe(at(Wednesday, "15:30"));
    expect(booking.title).toBe("Review");
    expect(booking.attendees).toBe(6);
    expect(booking.date).toBe(Wednesday);
  });

  it("is moved only until the cut-off of its current time", () => {
    const resource = room({ cutoff: 24 });
    const booking = book(resource, range(Tuesday, "08:00", "09:00"));
    expect(codeOf(() => booking.change(resource, range(Wednesday, "14:00", "15:00"), { title: "Moved", attendees: 1, notes: null }, Now))).toBe(
      "cancellation_cutoff_passed",
    );
  });

  it("cannot be changed once cancelled", () => {
    const booking = book(room(), range(Tuesday, "10:00", "11:00"));
    booking.assignId(4);
    booking.cancel("user1", null, Now, Stamp);
    expect(codeOf(() => booking.ensureChangeable(Now))).toBe("booking_not_confirmed");
    expect(() => booking.ensureChangeable(Now)).toThrow("Booking 4 is Cancelled and cannot be changed.");
    expect(booking.canChange(Now)).toBe(false);
  });

  it("must still fit the capacity when changed", () => {
    const resource = room({ capacity: 4 });
    const booking = book(resource, range(Tuesday, "10:00", "11:00"));
    expect(codeOf(() => booking.change(resource, range(Tuesday, "10:00", "11:00"), { title: "Bigger", attendees: 5, notes: null }, Now))).toBe(
      "over_capacity",
    );
  });

  it("has ended once its end has passed", () => {
    const booking = book(room({ cutoff: 0 }), range(Monday, "09:00", "10:00"));
    expect(booking.hasEnded(at(Monday, "09:59"))).toBe(false);
    expect(booking.hasEnded(at(Monday, "10:00"))).toBe(true);
    expect(booking.allowedTransitions).toEqual(["Cancelled"]);
  });
});
