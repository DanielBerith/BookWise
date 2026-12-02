import type { FastifyInstance } from "fastify";
import type { Services } from "../../application/services.js";
import { actorOf, created, idParam } from "../http.js";

export function resourceTypeRoutes(app: FastifyInstance, { resourceTypes }: Services): void {
  const base = "/api/resource-types";
  app.get(base, async (request) => resourceTypes.list(request.query));
  app.get(`${base}/:id`, async (request) => resourceTypes.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await resourceTypes.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => resourceTypes.rename(actorOf(request), idParam(request), request.body));
}

export function resourceRoutes(app: FastifyInstance, { resources }: Services): void {
  const base = "/api/resources";
  app.get(base, async (request) => resources.list(request.query));
  app.get(`${base}/:id`, async (request) => resources.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await resources.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => resources.update(actorOf(request), idParam(request), request.body));
  app.put(`${base}/:id/opening-hours`, async (request) => resources.setOpeningHours(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/deactivate`, async (request) => resources.deactivate(actorOf(request), idParam(request)));
  app.post(`${base}/:id/activate`, async (request) => resources.activate(actorOf(request), idParam(request)));
  app.get(`${base}/:id/schedule`, async (request) => resources.schedule(idParam(request), request.query));
  app.get(`${base}/:id/check`, async (request) => resources.check(idParam(request), request.query));
}

export function availabilityRoutes(app: FastifyInstance, { availability }: Services): void {
  app.get("/api/availability", async (request) => availability.search(request.query));
  app.get("/api/availability/next", async (request) => availability.next(request.query));
}
