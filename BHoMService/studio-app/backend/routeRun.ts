import type { IModelDb } from "@itwin/core-backend";
import type { RoutingRequest, RoutingResponse } from "../common/RoutingContract";
import type { RouteDefaults, RouteResult, RouteSettings, RoutingProgress } from "../common/RoutingIpc";
import type { HelperClient } from "./helperClient";
import { loadRoutingConfig, type RoutingConfig } from "./routingConfig";
import { buildRoutingRequest } from "./routingRequest";

// One routing run from the panel: read the briefcase into a RoutingRequest, send it to the helper, return its response.

let running = false;

/** The settings' values that are set. IPC can carry undefined values, which must not replace a default. */
function defined<T extends object>(values: T | undefined): Partial<T> {
  return Object.fromEntries(Object.entries(values ?? {}).filter(([, value]) => value !== undefined)) as Partial<T>;
}

/** The config defaults the panel starts from, and the systems it can route. */
export function routeDefaults(config: RoutingConfig = loadRoutingConfig()): RouteDefaults {
  return { ...config.defaults, systems: config.systems };
}

/** The request with the panel's settings on top of its config defaults. */
export function applySettings(request: RoutingRequest, settings: RouteSettings): RoutingRequest {
  const { tierMultipliers, ...penalties } = settings.penalties ?? {};
  return {
    ...request,
    grid: { ...request.grid, ...defined(settings.grid) },
    penalties: {
      ...request.penalties,
      ...defined(penalties),
      tierMultipliers: { ...request.penalties.tierMultipliers, ...defined(tierMultipliers) },
    },
    ...(settings.section ? { section: settings.section } : {}),
  };
}

/** Reads the briefcase into a loop-mode RoutingRequest for the settings' system. */
export async function readRequest(db: IModelDb, settings: RouteSettings): Promise<RoutingRequest> {
  const source = { name: db.name, iModelKey: db.key, changesetId: db.changeset.id };
  const request = await buildRoutingRequest(db, { system: settings.system, algorithm: settings.algorithm, mode: "loop", source });
  return applySettings(request, settings);
}

/**
 * Routes the briefcase with the helper, passing its progress lines on. Only one run at a time: BHoM's search keeps
 * static state, so the helper routes one request at a time anyway, and a second click would only queue behind the first.
 * Throws when the briefcase can't be read (e.g. no origin) or the helper can't handle the request; a routing failure
 * is a response with status "failed".
 */
export async function routeBriefcase(db: IModelDb, helper: HelperClient, settings: RouteSettings, onProgress?: (progress: RoutingProgress) => void): Promise<RouteResult> {
  if (running)
    throw new Error("A route is already running.");
  running = true;
  try {
    const started = Date.now();
    const request = await readRequest(db, settings);
    const read = Date.now();
    const reply = await helper.request({ op: "route", request }, undefined, onProgress);
    if (!reply.ok)
      throw new Error(`The routing helper could not route the request: ${String(reply.error)}`);
    return { request, response: reply.response as RoutingResponse, readMs: read - started, routeMs: Date.now() - read };
  } finally {
    running = false;
  }
}
