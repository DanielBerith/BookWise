import type { FastifyInstance } from "fastify";
import type { Services } from "../../application/services.js";
import { actorOf, created, idParam } from "../http.js";

export function bookingRoutes(app: FastifyInstance, { bookings, conflicts }: Services): void {
  const base = "/api/bookings";
  app.get(base, async (request) => bookings.list(request.query));
  app.get(`${base}/:id`, async (request) => bookings.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await bookings.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => bookings.change(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/cancel`, async (request) => bookings.cancel(actorOf(request), idParam(request), request.body));

  app.get("/api/conflicts", async (request) => conflicts.list(request.query));
  app.get("/api/conflicts/:id", async (request) => conflicts.get(idParam(request)));
}

export function seriesRoutes(app: FastifyInstance, { series }: Services): void {
  const base = "/api/series";
  app.get(base, async (request) => series.list(request.query));
  app.get(`${base}/:id`, async (request) => series.get(idParam(request)));
  app.post(`${base}/preview`, async (request) => series.preview(request.body));
  app.post(base, async (request, reply) => created(reply, base, await series.create(actorOf(request), request.body)));
  app.post(`${base}/:id/cancel`, async (request) => series.cancel(actorOf(request), idParam(request), request.body));
}
