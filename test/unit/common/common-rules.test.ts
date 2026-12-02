import { describe, expect, it } from "vitest";
import { paged } from "../../../src/application/common/paging.js";
import { summarize } from "../../../src/domain/auditing/audit-entry.js";
import { addDays, dateOf, dayOfWeek, daysBetween, isDateOnly } from "../../../src/domain/common/dates.js";
import { BusinessRuleError, InvalidStatusTransitionError } from "../../../src/domain/common/errors.js";
import { Guard } from "../../../src/domain/common/guard.js";
import { StatusTransitions } from "../../../src/domain/common/status-transitions.js";
import { containsPattern, escapeLike } from "../../../src/infrastructure/persistence/repository.js";

describe("dates", () => {
  it("are checked as real calendar dates", () => {
    expect(isDateOnly("2028-02-29")).toBe(true);
    expect(isDateOnly("2026-02-29")).toBe(false);
    expect(isDateOnly("2026-3-1")).toBe(false);
  });

  it("move by days across months", () => {
    expect(addDays("2026-02-27", 3)).toBe("2026-03-02");
  });

  it("count the days between them", () => {
    expect(daysBetween("2026-03-01", "2026-03-16")).toBe(15);
    expect(daysBetween("2026-03-16", "2026-03-01")).toBe(-15);
  });

  it("know the day of the week in UTC", () => {
    expect(dayOfWeek("2026-03-16")).toBe(1);
    expect(dayOfWeek("2026-03-15")).toBe(0);
    expect(dateOf(new Date("2026-03-16T23:59:59.999Z"))).toBe("2026-03-16");
  });
});

describe("status transitions", () => {
  const statuses = ["Draft", "Open", "Closed", "Cancelled"] as const;
  const transitions = new StatusTransitions<(typeof statuses)[number]>("Order", statuses)
    .allow("Draft", "Open", "Cancelled")
    .allow("Open", "Closed", "Cancelled");

  it("list the allowed moves in declared order", () => {
    expect(transitions.allowedFrom("Draft")).toEqual(["Open", "Cancelled"]);
    expect(transitions.allowedFrom("Closed")).toEqual([]);
    expect(transitions.isFinal("Cancelled")).toBe(true);
  });

  it("reject any other move", () => {
    expect(() => transitions.ensureCanTransition("Draft", "Open")).not.toThrow();
    const error = (() => {
      try {
        transitions.ensureCanTransition("Closed", "Open");
      } catch (caught) {
        return caught;
      }
      return undefined;
    })();
    expect(error).toBeInstanceOf(InvalidStatusTransitionError);
    expect((error as InvalidStatusTransitionError).message).toBe("Order cannot move from Closed to Open.");
    expect((error as InvalidStatusTransitionError).code).toBe("invalid_status_transition");
  });
});

describe("guards", () => {
  it("trim text and upper-case codes", () => {
    expect(Guard.text("  Room 1 ", "Name", 20)).toBe("Room 1");
    expect(Guard.code(" room-a ", "Code", 20)).toBe("ROOM-A");
    expect(Guard.optionalText("   ", "Notes", 20)).toBeNull();
  });

  it.each([
    [() => Guard.text(" ", "Name", 20), "required", "Name is required."],
    [() => Guard.text("x".repeat(21), "Name", 20), "too_long", "Name must be at most 20 characters."],
    [() => Guard.code("ROOM A", "Code", 20), "invalid_code", "Code can only contain letters, digits and dashes."],
    [() => Guard.range(0, "Weight", 1, 100), "out_of_range", "Weight must be between 1 and 100."],
  ])("raise a coded rule error %#", (act, code, message) => {
    expect(act).toThrow(BusinessRuleError);
    expect(act).toThrow(message);
    try {
      act();
    } catch (error) {
      expect((error as BusinessRuleError).code).toBe(code);
    }
  });
});

describe("paging and search", () => {
  it("works out the pages", () => {
    expect(paged([1, 2], 1, 2, 5)).toEqual({ items: [1, 2], page: 1, pageSize: 2, totalCount: 5, totalPages: 3, hasPreviousPage: false, hasNextPage: true });
    expect(paged([], 1, 20, 0)).toMatchObject({ totalPages: 0, hasNextPage: false });
  });

  it("takes wildcards in a search literally", () => {
    expect(escapeLike("50%_off\\")).toBe("50\\%\\_off\\\\");
    expect(containsPattern("  chairs ")).toBe("%chairs%");
  });
});

describe("audit summaries", () => {
  it("describe what happened", () => {
    expect(summarize("Resource", "Created", { code: "ROOM-A" })).toBe("Resource created");
    expect(summarize("Resource", "Deleted", {})).toBe("Resource deleted");
    expect(summarize("Booking", "Updated", { status: { from: "Confirmed", to: "Cancelled" }, cancelledBy: { from: null, to: "user1" } })).toBe(
      "Status changed from Confirmed to Cancelled",
    );
    expect(summarize("Resource", "Updated", { isActive: { from: true, to: false } })).toBe("Resource deactivated");
    expect(summarize("Booking", "Updated", { start: { from: 1, to: 2 }, end: { from: 3, to: 4 } })).toBe("Changed start, end");
  });
});
