import React from "react";
import { act, fireEvent, render, screen } from "@testing-library/react";
import { IModelApp, IpcApp } from "@itwin/core-frontend";
import type { RoutingRequest, RoutingResponse } from "../../common/RoutingContract";
import type { RouteDefaults, RouteResult, RouteSettings, RoutingIpcInterface, RoutingProgress } from "../../common/RoutingIpc";
import { RoutingWidget } from "../RoutingWidget";
import { routingDecorator } from "../RoutingDecorator";
// The contract's worked example: the FP riser, S1 in the Clean lab, S2, and back. It lives outside the package, so it isn't imported.
const request = jest.requireActual<RoutingRequest>("../../../contract/routing-request.example.json");
const response = jest.requireActual<RoutingResponse>("../../../contract/routing-response.example.json");

const defaults: RouteDefaults = {
  system: "fire-protection",
  algorithm: "astar",
  grid: request.grid,
  penalties: request.penalties,
  systems: {
    "fire-protection": { outputKind: "pipe", section: { shape: "round", diameter: 0.1 } },
    "hvac-supply": { outputKind: "duct", section: { shape: "rectangular", width: 0.4, height: 0.3 } },
  },
};

describe("RoutingWidget", () => {
  let finishRoute: (result: RouteResult) => void;
  let sendProgress: (progress: RoutingProgress) => void;
  const placeDucts = jest.fn(async (_result: RouteResult) => ({ modelId: "0x1", categoryId: "0x2", placed: 13, length: 64.6, replaced: 13, spikeBoxesDeleted: 0 }));
  const route = jest.fn(async (_settings: RouteSettings) => new Promise<RouteResult>((resolve) => (finishRoute = resolve)));

  beforeEach(() => {
    jest.spyOn(IModelApp, "viewManager", "get").mockReturnValue({ invalidateDecorationsAllViews: jest.fn() } as unknown as typeof IModelApp.viewManager);
    routingDecorator.setResult(undefined);
    const ipc = { routeDefaults: async () => defaults, route, placeDucts } as Partial<RoutingIpcInterface>;
    jest.spyOn(IpcApp, "makeIpcProxy").mockReturnValue(ipc);
    jest.spyOn(IpcApp, "addListener").mockImplementation((_channel, listener) => {
      sendProgress = (progress) => listener({} as never, progress);
      return () => {};
    });
  });

  it("starts from the config defaults and sends the edited settings when Run is clicked", async () => {
    render(<RoutingWidget />);

    const beam = await screen.findByLabelText("Beam penetration");
    expect(beam).toHaveAttribute("type", "range");
    fireEvent.change(beam, { target: { value: "10" } });
    fireEvent.change(screen.getByLabelText("Leg spacing"), { target: { value: "0.5" } });
    fireEvent.change(screen.getByLabelText("Service"), { target: { value: "hvac-supply" } });
    fireEvent.click(screen.getByRole("button", { name: "Run" }));

    expect(route).toHaveBeenCalledWith({
      system: "hvac-supply", algorithm: "astar", grid: { ...request.grid, legSpacing: 0.5 },
      penalties: { ...request.penalties, beamPenetration: 10 }, section: { shape: "rectangular", width: 0.4, height: 0.3 },
    });
  });

  it("shows the progress, then the results table and warnings", async () => {
    render(<RoutingWidget />);
    fireEvent.click(await screen.findByRole("button", { name: "Run" }));

    expect(screen.getByText("Reading the iModel and starting the router…")).toBeInTheDocument();
    act(() => sendProgress({ stage: "matrix", done: 2, total: 3 }));
    expect(screen.getByText("Cost matrix 2 / 3")).toBeInTheDocument();
    act(() => sendProgress({ stage: "legs", done: 1, total: 3 }));
    expect(screen.getByText("Leg 1 / 3")).toBeInTheDocument();
    expect(document.querySelector("progress")).toHaveAttribute("value", "1");

    await act(async () => finishRoute({ request, response, readMs: 400, routeMs: 2100 }));

    expect(screen.getByText("Order: FP riser → S1 → S2 → back")).toBeInTheDocument();
    const rows = document.querySelectorAll(".bhom-table tbody tr");
    expect(Array.from(rows, (row) => row.children[1].textContent)).toEqual(["FP riser → S1", "S1 → S2", "S2 → Return"]);
    expect(document.querySelector(".bhom-table tfoot")).toHaveTextContent(`Total${response.totals.length.toFixed(1)}${response.totals.cost.total.toFixed(1)}`);
    expect(screen.getByText("Warnings (1)")).toBeInTheDocument();
    expect(screen.getByText("stopInProhibitedSpace")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Run" })).toBeEnabled();

    // The view draws the result, and the grid when asked.
    expect(routingDecorator.result?.response).toBe(response);
    const grid = screen.getByLabelText("Show the 1 m leg grid in the view");
    expect(grid).not.toBeChecked();
    fireEvent.click(grid);
    expect(routingDecorator.showGrid).toBe(true);
    routingDecorator.setShowGrid(false);
  });

  it("places the routed pipes and says what was written", async () => {
    routingDecorator.setResult({ request, response, readMs: 400, routeMs: 2100 });
    render(<RoutingWidget />);

    fireEvent.click(await screen.findByRole("button", { name: "Place pipes" }));
    expect(await screen.findByText(/^Placed 13 pipes/)).toHaveTextContent(
      "Placed 13 pipes (64.6 m) in the MEP Routing model, replacing 13 from earlier runs. Saved in the briefcase, not pushed.", { normalizeWhitespace: true });
    expect(placeDucts).toHaveBeenCalledWith(expect.objectContaining({ request, response }));
  });
});
