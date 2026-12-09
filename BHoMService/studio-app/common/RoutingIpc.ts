import type { RoutingAlgorithm, RoutingGrid, RoutingPenalties, RoutingRequest, RoutingResponse, RoutingSection } from "./RoutingContract";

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

/** One run: the request read from the active briefcase, the helper's response, and the time each took, in milliseconds. */
export interface RouteResult {
  request: RoutingRequest;
  response: RoutingResponse;
  readMs: number;
  routeMs: number;
}

export interface HelperSpikeResult {
  helperPath: string;
  appInstallationDir: string;
  spawnMs: number;
  roundTripMs: number;
  response: Record<string, unknown>;
}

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

export interface RoutingIpcInterface {
  /** Reads the active briefcase with these settings and routes it. Progress arrives on ROUTING_PROGRESS_CHANNEL. One run at a time. */
  route(settings: RouteSettings): Promise<RouteResult>;
  runHelper(size: number): Promise<HelperSpikeResult>;
  readBriefcase(): Promise<BriefcaseReadResult>;
  writeTestBox(): Promise<BriefcaseWriteResult>;
  pushChanges(): Promise<BriefcasePushResult>;
}
