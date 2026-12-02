import { AuditService } from "./audit/audit-service.js";
import { AvailabilityService } from "./availability/availability-service.js";
import { BookingService } from "./bookings/booking-service.js";
import { ConflictService } from "./bookings/conflict-service.js";
import type { AppUnitOfWork, Repositories } from "./repositories.js";
import { ResourceService } from "./resources/resource-service.js";
import { ResourceTypeService } from "./resources/resource-type-service.js";
import { SeriesService } from "./series/series-service.js";

export interface Services {
  resourceTypes: ResourceTypeService;
  resources: ResourceService;
  bookings: BookingService;
  series: SeriesService;
  availability: AvailabilityService;
  conflicts: ConflictService;
  audit: AuditService<Repositories>;
}

export function createServices(uow: AppUnitOfWork): Services {
  return {
    resourceTypes: new ResourceTypeService(uow),
    resources: new ResourceService(uow),
    bookings: new BookingService(uow),
    series: new SeriesService(uow),
    availability: new AvailabilityService(uow),
    conflicts: new ConflictService(uow),
    audit: new AuditService(uow),
  };
}
