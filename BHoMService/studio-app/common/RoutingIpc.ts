import type { OutputKind, RoutingAlgorithm, RoutingGrid, RoutingPenalties, RoutingRequest, RoutingResponse, RoutingSection } from "./RoutingContract";

// Frontend <-> backend IPC contract. Wrap each channel with appChannel on both sides.
export const ROUTING_CHANNEL = "routing";
/** Backend -> frontend events: one RoutingProgress per helper progress line while a route runs. */
export const ROUTING_PROGRESS_CHANNEL = "routing-progress";

/** A progress line from the routing helper while it routes: the cost-matrix searches, then the legs. */
export interface RoutingProgress {
  stage: "matrix" | "legs";
  done: number;
  total: number;
}

/**
 * The panel's settings for one run, on top of the routing.config.json defaults: anything left out keeps its default.
 * Loop mode only. SI units: metres, and equivalent metres for penalties.
 */
export interface RouteSettings {
  system?: string;
  algorithm?: RoutingAlgorithm;
  grid?: Partial<Omit<RoutingGrid, "extent">>;
  penalties?: Partial<Omit<RoutingPenalties, "tierMultipliers">> & { tierMultipliers?: Partial<RoutingPenalties["tierMultipliers"]> };
  section?: RoutingSection;
}

/** The routing.config.json defaults the panel starts from, and the systems it can route. */
export interface RouteDefaults {
  system: string;
  algorithm: RoutingAlgorithm;
  grid: Omit<RoutingGrid, "extent">;
  penalties: RoutingPenalties;
  systems: Record<string, { outputKind: OutputKind; section: RoutingSection }>;
}

/** One run: the request read from the active briefcase, the helper's response, and the time each took, in milliseconds. */
export interface RouteResult {
  request: RoutingRequest;
  response: RoutingResponse;
  readMs: number;
  routeMs: number;
}

// Results of the Phase 0 write and push code in backend/briefcaseSpike.ts, which chunks 3.6 and 3.7 build on.
export interface BriefcaseReadResult {
  iModelKey: string;
  counts: Record<string, number>;
  space?: Record<string, unknown>;
  valve?: Record<string, unknown>;
  port?: Record<string, unknown>;
}

export interface BriefcaseWriteResult {
  modelId: string;
  categoryId: string;
  elementId: string;
  hasPendingTxns: boolean;
  isReadonly: boolean;
}

export interface BriefcasePushResult {
  pushed: boolean;
  changesetBefore: { id: string; index?: number };
  changesetAfter: { id: string; index?: number };
  pushMs: number;
  hasPendingTxns: boolean;
}

/** What placeDucts wrote: the elements are saved in the briefcase but not pushed. Lengths in metres. */
export interface DuctWriteResult {
  modelId: string;
  categoryId: string;
  /** Elements placed, one per segment. */
  placed: number;
  length: number;
  /** Elements of the same system from earlier runs, pushed or not, deleted first. */
  replaced: number;
  /** Phase 0 "Spike B test box" elements deleted. */
  spikeBoxesDeleted: number;
}

export interface RoutingIpcInterface {
  /** The config defaults and systems, to fill in the panel. */
  routeDefaults(): Promise<RouteDefaults>;
  /** Reads the active briefcase with these settings and routes it. Progress arrives on ROUTING_PROGRESS_CHANNEL. One run at a time. */
  route(settings: RouteSettings): Promise<RouteResult>;
  /** Writes a route's segments as elements in the "MEP Routing" model and saves, replacing the system's earlier runs. Doesn't push. */
  placeDucts(result: RouteResult): Promise<DuctWriteResult>;
}
