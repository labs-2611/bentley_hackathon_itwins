import React from "react";
import { IpcApp } from "@itwin/core-frontend";
import { StagePanelLocation, StagePanelSection, type UiItemsProvider, WidgetState } from "@itwin/appui-react";
import { StudioApp } from "@itwin/studio-apps-frontend-api";
import { ROUTING_CHANNEL, type RoutingIpcInterface } from "../common/RoutingIpc";
import "./RoutingSpikeWidget.css";

// Phase 0 spike panel: each button calls the backend over IPC and shows the raw result.
const routingIpc = () => IpcApp.makeIpcProxy<RoutingIpcInterface>(StudioApp.appChannel(ROUTING_CHANNEL));

export function RoutingSpikeWidget() {
  const [output, setOutput] = React.useState("Run a spike to see its result.");
  const [busy, setBusy] = React.useState(false);

  const run = (label: string, call: () => Promise<unknown>) => async () => {
    setBusy(true);
    setOutput(`${label}: running...`);
    const started = performance.now();
    try {
      const result = await call();
      setOutput(`${label}: ok in ${Math.round(performance.now() - started)} ms\n${JSON.stringify(result, undefined, 2)}`);
    } catch (error) {
      setOutput(`${label}: failed\n${error instanceof Error ? error.message : String(error)}`);
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="bhom-spike">
      <button className="bhom-spike-button" disabled={busy} onClick={run("Spike A: BHoM helper", async () => routingIpc().runHelper(3))}>Run BHoM helper (3x3 A*)</button>
      <button className="bhom-spike-button" disabled={busy} onClick={run("Spike B: read", async () => routingIpc().readBriefcase())}>Read iModel (ECSQL)</button>
      <button className="bhom-spike-button" disabled={busy} onClick={run("Spike B: write", async () => routingIpc().writeTestBox())}>Write test box + saveChanges</button>
      <button className="bhom-spike-button" disabled={busy} onClick={run("Spike B: push", async () => routingIpc().pushChanges())}>Push changes to the iTwin Platform</button>
      <pre className="bhom-spike-output">{output}</pre>
    </div>
  );
}

export function getRoutingSpikeProvider(): UiItemsProvider {
  return {
    id: "bhom-routing:spikes",
    getWidgets: () => [
      {
        id: "bhom-routing:spike-widget",
        label: "BHoM routing (Phase 0)",
        content: <RoutingSpikeWidget />,
        defaultState: WidgetState.Open,
        layouts: { standard: { location: StagePanelLocation.Right, section: StagePanelSection.Start } },
      },
    ],
  };
}
