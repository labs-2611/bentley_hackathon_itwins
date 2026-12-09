// TypeScript mirror of the routing contract in BHoMService/contract/*.schema.json.
// The JSON Schemas are the source of truth: change them first, then these types.
// SI units throughout: coordinates and lengths in metres, costs in equivalent metres, times in seconds.

/** iModel element id (Id64String), e.g. "0xbd". */
export type Id64 = string;
/** [x, y] in metres. */
export type Point2 = [number, number];
/** [x, y, z] in metres. */
export type Point3 = [number, number, number];
/** Closed footprint in plan, counter-clockwise, first point not repeated. */
export type Polygon = Point2[];

export type OutputKind = "pipe" | "duct";
export type RoutingMode = "loop" | "tree";
export type RoutingAlgorithm = "astar" | "dijkstra";
export type Tier = "preferred" | "high" | "low" | "prohibited";
/** port: the port's Placement origin. property: the equipment's inlet/outlet property. bbox: its bounding-box centre. */
export type PositionSource = "port" | "property" | "bbox";

export interface RoutingGrid {
  /** Plan extent of the floor (the union of the Spaces). */
  extent: { min: Point2; max: Point2 };
  /** Elevation of the routing plane, in metres. */
  routingHeight: number;
  /** Spacing of the plain grid used for the stop-order cost matrix, in metres. */
  matrixSpacing: number;
  /** Spacing of the direction-expanded grid used for the final legs, in metres. */
  legSpacing: number;
  /** Offset grid points by half a spacing from extent.min. */
  offsetHalfSpacing: boolean;
  /** Extra no-go distance around each column footprint, in metres. */
  columnClearance: number;
}

export interface RoutingPenalties {
  /** Edge weight per metre for each tier, at least 1. Prohibited Spaces are excluded instead. */
  tierMultipliers: { preferred: number; high: number; low: number };
  /** Added costs, in equivalent metres. */
  wallPenetration: number;
  beamPenetration: number;
  elbow: number;
  crossover: number;
  /** Weight factor for running beside an earlier leg, at least 1. */
  adjacencyMultiplier: number;
}

export type RoutingSection =
  | { shape: "round"; diameter: number }
  | { shape: "rectangular"; width: number; height: number };

export interface RoutingSpace {
  id: Id64;
  name: string;
  /** User A's own Space key (arc.spaceId), when the Space has one. */
  spaceKey?: string;
  tier: Tier;
  footprint: Polygon;
  zMin: number;
  zMax: number;
}

/** A wall or beam, reduced to its centreline in plan. */
export interface RoutingLinearElement {
  id: Id64;
  start: Point2;
  end: Point2;
  /** Wall thickness or beam width, in metres. */
  width: number;
  zMin: number;
  zMax: number;
}

export interface RoutingColumn {
  id: Id64;
  /** Grid reference, e.g. "B/2". */
  label?: string;
  footprint: Polygon;
  zMin: number;
  zMax: number;
}

/** A marker: the equipment element and the port where the run connects to it. */
export interface RoutingTerminal {
  id: Id64;
  portId?: Id64;
  name: string;
  position: Point3;
  positionSource: PositionSource;
  /** The Space whose footprint contains the position. */
  spaceId: Id64;
}

export interface RoutingStop extends RoutingTerminal {
  /** Stable id for results and warnings (arc.routingStopId), e.g. "S1". */
  stopId: string;
  /** Fixed visit order, used only when every stop has one. */
  sequence?: number;
}

export interface RoutingWarning {
  code: string;
  message: string;
  elementId?: Id64;
}

export interface RoutingRequest {
  schemaVersion: "1.0";
  units: "m";
  source?: { name?: string; iModelKey?: string; changesetId?: string };
  /** The service being routed, e.g. "fire-protection". */
  system: string;
  outputKind: OutputKind;
  mode: RoutingMode;
  algorithm: RoutingAlgorithm;
  grid: RoutingGrid;
  penalties: RoutingPenalties;
  section: RoutingSection;
  spaces: RoutingSpace[];
  walls: RoutingLinearElement[];
  beams: RoutingLinearElement[];
  columns: RoutingColumn[];
  origin: RoutingTerminal;
  /** Where a loop ends; defaults to the origin. */
  return?: RoutingTerminal;
  stops: RoutingStop[];
  /** Problems the reader found. */
  warnings?: RoutingWarning[];
}

/** One end of a leg. "branch": a tree-mode leg that starts on an earlier leg. */
export type TerminalRef =
  | { kind: "origin" }
  | { kind: "return" }
  | { kind: "branch" }
  | { kind: "stop"; stopId: string };

/** Equivalent metres; total = length + room + elbow + wall + beam + reuse. */
export interface CostBreakdown {
  total: number;
  /** Path length, including the vertical risers. */
  length: number;
  /** Extra from tier multipliers above 1. */
  room: number;
  elbow: number;
  wall: number;
  beam: number;
  /** Crossover and adjacency penalties from earlier legs. */
  reuse: number;
}

export interface RoutingCounts {
  elbows: number;
  wallPenetrations: number;
  beamPenetrations: number;
  /** Crossings of earlier legs. */
  crossings: number;
}

export interface RoutingLeg {
  /** Position in the run, from 0. */
  index: number;
  from: TerminalRef;
  to: TerminalRef;
  status: "ok" | "failed";
  /** Why the leg failed. */
  message?: string;
  /** Polyline from terminal to terminal, including the risers. Empty when the leg failed. */
  path: Point3[];
  length: number;
  cost: CostBreakdown;
  counts: RoutingCounts;
  /** Prohibited Spaces opened for this leg because a stop is inside them. */
  openedSpaceIds: Id64[];
  /** Seconds. */
  solveTime: number;
}

/** A straight run after merging collinear grid steps; becomes one Pipe or Duct. */
export interface RoutingSegment {
  legIndex: number;
  kind: OutputKind;
  start: Point3;
  end: Point3;
  length: number;
  section: RoutingSection;
}

export interface RoutingFitting {
  legIndex: number;
  kind: "elbow" | "tee";
  position: Point3;
}

export interface RoutingPenetration {
  legIndex: number;
  kind: "wall" | "beam";
  /** The wall or beam crossed. */
  elementId: Id64;
  position: Point3;
}

export interface RoutingResponseWarning {
  /** e.g. "stopInProhibitedSpace", "legUnreachable". */
  code: string;
  message: string;
  stopId?: string;
  legIndex?: number;
  elementId?: Id64;
}

export interface RoutingResponse {
  schemaVersion: "1.0";
  units: "m";
  /** ok: every leg routed. partial: some legs failed. failed: nothing routed (see error). */
  status: "ok" | "partial" | "failed";
  error?: string;
  /** stopIds in visiting (loop) or connection (tree) order. */
  stopOrder: string[];
  legs: RoutingLeg[];
  segments: RoutingSegment[];
  fittings: RoutingFitting[];
  penetrations: RoutingPenetration[];
  /** Sums over the legs that routed. */
  totals: { length: number; cost: CostBreakdown; counts: RoutingCounts; solveTime: number };
  warnings: RoutingResponseWarning[];
  /** Wall-clock seconds. */
  timings: { costMatrix: number; legs: number; total: number };
}
