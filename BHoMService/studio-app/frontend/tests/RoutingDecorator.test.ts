import { type DecorateContext, IModelApp, Marker } from "@itwin/core-frontend";
import type { RoutingRequest, RoutingResponse } from "../../common/RoutingContract";
import type { RouteResult } from "../../common/RoutingIpc";
import { gridNodes, legPaths, RoutingDecorator, stopLabels } from "../RoutingDecorator";

// Outside the package, so read with requireActual rather than imported.
const arcRequest = jest.requireActual<RoutingRequest>("../../../test-data/arc-request.json");
const request = jest.requireActual<RoutingRequest>("../../../contract/routing-request.example.json");
const response = jest.requireActual<RoutingResponse>("../../../contract/routing-response.example.json");
const result: RouteResult = { request, response, readMs: 30, routeMs: 1000 };

describe("gridNodes", () => {
  it("gives the router's node counts on the test case: 1,822 on the 1 m grid and 471 on the 2 m grid", () => {
    const nodes = gridNodes(arcRequest);

    expect(nodes).toHaveLength(1822);
    expect(gridNodes(arcRequest, 2)).toHaveLength(471);
    expect(nodes.every(([, , z]) => z === arcRequest.grid.routingHeight)).toBe(true);
  });
});

describe("legPaths and stopLabels", () => {
  it("gives each routed leg its path and a colour that differs from the next leg's", () => {
    const paths = legPaths(result);

    expect(paths.map((p) => p.index)).toEqual(response.legs.filter((l) => l.status === "ok").map((l) => l.index));
    expect(paths[0].points).toEqual(response.legs[0].path);
    expect(paths[0].colour).not.toEqual(paths[1].colour);
  });

  it("labels the origin, then numbers the stops in visiting order", () => {
    const labels = stopLabels({ ...result, response: { ...response, stopOrder: ["S2", "S1"] } });

    expect(labels.map((l) => [l.label, l.title])).toEqual([["O", "FP riser (origin)"], ["2", "2: S1"], ["1", "1: S2"]]);
    expect(labels[1].position).toEqual(request.stops[0].position);
  });

  it("marks a stop the order leaves out", () => {
    const labels = stopLabels({ ...result, response: { ...response, stopOrder: ["S1"] } });

    expect(labels[2]).toMatchObject({ label: "–", kind: "unvisited" });
  });
});

describe("RoutingDecorator", () => {
  const builder = { setSymbology: jest.fn(), addLineString: jest.fn(), addPointString: jest.fn() };
  const decorate = (decorator: RoutingDecorator, spatial = true) => {
    const context = {
      viewport: { view: { isSpatialView: () => spatial } },
      createGraphic: jest.fn(() => builder),
      addDecorationFromBuilder: jest.fn(),
    };
    decorator.decorate(context as unknown as DecorateContext);
    return context;
  };

  beforeEach(() => {
    jest.spyOn(IModelApp, "viewManager", "get").mockReturnValue({ invalidateDecorationsAllViews: jest.fn() } as unknown as typeof IModelApp.viewManager);
    jest.spyOn(Marker.prototype, "addMarker").mockImplementation(() => {});
    jest.clearAllMocks();
  });

  it("draws a path per leg and a marker per terminal, and the grid only when asked", () => {
    const decorator = new RoutingDecorator();
    decorator.setResult(result);

    expect(decorate(decorator).addDecorationFromBuilder).toHaveBeenCalledTimes(response.legs.length);
    expect(builder.addLineString).toHaveBeenCalledTimes(response.legs.length);
    expect(Marker.prototype.addMarker).toHaveBeenCalledTimes(1 + request.stops.length);
    expect(builder.addPointString).not.toHaveBeenCalled();

    decorator.setShowGrid(true);
    expect(decorate(decorator).addDecorationFromBuilder).toHaveBeenCalledTimes(response.legs.length + 1);
    expect(builder.addPointString).toHaveBeenCalledTimes(1);
    expect(IModelApp.viewManager.invalidateDecorationsAllViews).toHaveBeenCalledTimes(2);
  });

  it("draws nothing before a run, after it is cleared, or in a drawing view", () => {
    const decorator = new RoutingDecorator();
    expect(decorate(decorator).createGraphic).not.toHaveBeenCalled();

    decorator.setResult(result);
    expect(decorate(decorator, false).createGraphic).not.toHaveBeenCalled();

    decorator.setResult(undefined);
    expect(decorate(decorator).createGraphic).not.toHaveBeenCalled();
    expect(Marker.prototype.addMarker).not.toHaveBeenCalled();
  });
});
