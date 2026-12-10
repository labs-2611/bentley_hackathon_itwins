import { ColorDef } from "@itwin/core-common";
import { type DecorateContext, type Decorator, GraphicType, IModelApp, Marker } from "@itwin/core-frontend";
import { Geometry, Point3d } from "@itwin/core-geometry";
import type { Point2, Point3, Polygon, RoutingRequest } from "../common/RoutingContract";
import type { RouteResult } from "../common/RoutingIpc";

/** Leg colours, cycled in leg order, so neighbouring legs differ. */
const LEG_COLOURS = ["#e8590c", "#1c7ed6", "#2f9e44", "#ae3ec9", "#f08c00", "#0c8599"];
const GRID_COLOUR = "#868e96";
const TOLERANCE = 1e-6;

export interface LegPath { index: number; colour: string; points: Point3[] }
export interface StopLabel { label: string; title: string; position: Point3; kind: "origin" | "stop" | "unvisited" }

/** The path of each routed leg, with its colour. Failed legs have no path. */
export function legPaths(result: RouteResult): LegPath[] {
  return result.response.legs
    .filter((leg) => leg.status === "ok" && leg.path.length > 1)
    .map((leg) => ({ index: leg.index, colour: LEG_COLOURS[leg.index % LEG_COLOURS.length], points: leg.path }));
}

/** The origin, then each stop numbered in visiting order. A stop the order leaves out is shown with "–". */
export function stopLabels(result: RouteResult): StopLabel[] {
  const { request, response } = result;
  const labels: StopLabel[] = [{ label: "O", title: `${request.origin.name} (origin)`, position: request.origin.position, kind: "origin" }];
  for (const stop of request.stops) {
    const n = response.stopOrder.indexOf(stop.stopId) + 1;
    labels.push(n > 0
      ? { label: String(n), title: `${n}: ${stop.name}`, position: stop.position, kind: "stop" }
      : { label: "–", title: `${stop.name} (not routed)`, position: stop.position, kind: "unvisited" });
  }
  return labels;
}

/**
 * The leg grid's nodes, at the routing height: the same points the router uses (Create.GridModel in Routing.Engine).
 * A point is a node when it lies in a Space that isn't prohibited (on a shared edge a routable Space wins),
 * and not within a column footprint plus the column clearance, for columns spanning the routing height.
 */
export function gridNodes(request: RoutingRequest, spacing = request.grid.legSpacing): Point3[] {
  const { extent, routingHeight: z, offsetHalfSpacing, columnClearance } = request.grid;
  if (!(spacing > 0))
    return [];
  const offset = offsetHalfSpacing ? spacing / 2 : 0;
  const count = (length: number) => (length < offset ? 0 : Math.floor((length - offset) / spacing + 1e-9) + 1);
  const columns = request.columns.filter((c) => c.zMin <= z && z <= c.zMax);
  const nodes: Point3[] = [];

  for (let j = 0; j < count(extent.max[1] - extent.min[1]); j++) {
    for (let i = 0; i < count(extent.max[0] - extent.min[0]); i++) {
      const p: Point2 = [extent.min[0] + offset + i * spacing, extent.min[1] + offset + j * spacing];
      const inside = request.spaces.find((s) => containment(s.footprint, p) === "inside");
      const space = inside ?? request.spaces.find((s) => s.tier !== "prohibited" && containment(s.footprint, p) === "edge")
        ?? request.spaces.find((s) => containment(s.footprint, p) === "edge");
      if (space && space.tier !== "prohibited"
        && !columns.some((c) => containment(c.footprint, p) !== "outside" || distanceToOutline(c.footprint, p) <= columnClearance))
        nodes.push([p[0], p[1], z]);
    }
  }
  return nodes;
}

function containment(polygon: Polygon, p: Point2): "inside" | "edge" | "outside" {
  if (distanceToOutline(polygon, p) <= TOLERANCE)
    return "edge";
  let inside = false;
  for (let i = 0, j = polygon.length - 1; i < polygon.length; j = i++) {
    const [xi, yi] = polygon[i];
    const [xj, yj] = polygon[j];
    if ((yi > p[1]) !== (yj > p[1]) && p[0] < ((xj - xi) * (p[1] - yi)) / (yj - yi) + xi)
      inside = !inside;
  }
  return inside ? "inside" : "outside";
}

function distanceToOutline(polygon: Polygon, p: Point2): number {
  let best = Infinity;
  for (let i = 0, j = polygon.length - 1; i < polygon.length; j = i++) {
    const [ax, ay] = polygon[j];
    const dx = polygon[i][0] - ax;
    const dy = polygon[i][1] - ay;
    const t = Math.max(0, Math.min(1, ((p[0] - ax) * dx + (p[1] - ay) * dy) / (dx * dx + dy * dy || 1)));
    best = Math.min(best, Geometry.hypotenuseXY(p[0] - ax - t * dx, p[1] - ay - t * dy));
  }
  return best;
}

class StopMarker extends Marker {
  public constructor(private readonly _stop: StopLabel) {
    super(Point3d.fromJSON(_stop.position), { x: 22, y: 22 });
    this.label = _stop.label;
    this.labelFont = "bold 12px sans-serif";
    this.title = _stop.title;
  }

  public override drawFunc(ctx: CanvasRenderingContext2D) {
    ctx.beginPath();
    if (this._stop.kind === "origin")
      ctx.rect(-10, -10, 20, 20);
    else
      ctx.arc(0, 0, 10, 0, 2 * Math.PI);
    ctx.fillStyle = this._stop.kind === "origin" ? "#2f9e44" : this._stop.kind === "stop" ? "#1c7ed6" : "#868e96";
    ctx.strokeStyle = "white";
    ctx.lineWidth = 2;
    ctx.fill();
    ctx.stroke();
  }
}

/**
 * Draws the last route in spatial views: each leg's path in its own colour, the numbered stops, and optionally the leg grid.
 * Paths and grid are overlays, so the slabs and ceilings above the routing height don't hide them.
 */
export class RoutingDecorator implements Decorator {
  private _result?: RouteResult;
  private _showGrid = false;
  private _paths: LegPath[] = [];
  private _markers: StopMarker[] = [];
  private _grid: Point3[] = [];

  public get result() { return this._result; }
  public get showGrid() { return this._showGrid; }

  public setResult(result?: RouteResult) {
    this._result = result;
    this._paths = result ? legPaths(result) : [];
    this._markers = result ? stopLabels(result).map((s) => new StopMarker(s)) : [];
    this._grid = result && this._showGrid ? gridNodes(result.request) : [];
    IModelApp.viewManager.invalidateDecorationsAllViews();
  }

  public setShowGrid(show: boolean) {
    this._showGrid = show;
    this.setResult(this._result);
  }

  public decorate(context: DecorateContext): void {
    if (!this._result || !context.viewport.view.isSpatialView())
      return;

    if (this._grid.length > 0) {
      const grid = context.createGraphic({ type: GraphicType.WorldOverlay });
      grid.setSymbology(ColorDef.fromString(GRID_COLOUR), ColorDef.fromString(GRID_COLOUR), 3);
      grid.addPointString(this._grid.map((p) => Point3d.fromJSON(p)));
      context.addDecorationFromBuilder(grid);
    }

    for (const path of this._paths) {
      const leg = context.createGraphic({ type: GraphicType.WorldOverlay });
      leg.setSymbology(ColorDef.fromString(path.colour), ColorDef.fromString(path.colour), 4);
      leg.addLineString(path.points.map((p) => Point3d.fromJSON(p)));
      context.addDecorationFromBuilder(leg);
    }

    this._markers.forEach((marker) => marker.addMarker(context));
  }
}

/** The one decorator, added to the view manager while the app is active (see index.tsx). */
export const routingDecorator = new RoutingDecorator();
