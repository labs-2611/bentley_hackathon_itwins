import React from "react";
import { IpcApp } from "@itwin/core-frontend";
import { StagePanelLocation, StagePanelSection, type UiItemsProvider, WidgetState } from "@itwin/appui-react";
import { StudioApp } from "@itwin/studio-apps-frontend-api";
import type { RoutingAlgorithm, RoutingSection } from "../common/RoutingContract";
import { type DuctWriteResult, type RouteDefaults, type RouteResult, type RouteSettings, ROUTING_CHANNEL, ROUTING_PROGRESS_CHANNEL, type RoutingIpcInterface, type RoutingProgress } from "../common/RoutingIpc";
import { routingDecorator } from "./RoutingDecorator";
import { RoutingResults } from "./RoutingResults";
import "./RoutingWidget.css";

// The routing panel: settings, Run with a progress bar, then the results, which the view also draws (RoutingDecorator). SI units: metres, equivalent metres for penalties.
const routingIpc = () => IpcApp.makeIpcProxy<RoutingIpcInterface>(StudioApp.appChannel(ROUTING_CHANNEL));

type Settings = Required<RouteSettings> & Pick<RouteDefaults, "grid" | "penalties">;

/** A number input that reports only valid values; the form's own validation blocks Run while any is invalid. */
function NumberField({ label, value, min, onChange }: { label: string; value: number; min: number; onChange: (value: number) => void }) {
  return (
    <label className="bhom-field">
      <span>{label}</span>
      <input type="number" step="any" min={min} required defaultValue={value}
        onChange={(e) => e.target.validity.valid && onChange(e.target.valueAsNumber)} />
    </label>
  );
}

interface SliderProps { label: string; value: number; min: number; max: number; step: number; onChange: (value: number) => void }

/** A slider with its value beside it. The range stretches to take in the starting value, should a config default lie outside it. */
function SliderField({ label, value, min, max, step, onChange }: SliderProps) {
  return (
    <label className="bhom-field">
      <span>{label}</span>
      <span className="bhom-slider">
        <input type="range" min={Math.min(min, value)} max={Math.max(max, value)} step={step} value={value} onChange={(e) => onChange(Number(e.target.value))} />
        <output>{value}</output>
      </span>
    </label>
  );
}

function progressLabel(progress?: RoutingProgress): string {
  if (!progress)
    return "Reading the iModel and starting the router…";
  return progress.stage === "matrix" ? `Cost matrix ${progress.done} / ${progress.total}` : `Leg ${progress.done} / ${progress.total}`;
}

export function RoutingWidget() {
  const [defaults, setDefaults] = React.useState<RouteDefaults>();
  const [settings, setSettings] = React.useState<Settings>();
  const [running, setRunning] = React.useState(false);
  const [progress, setProgress] = React.useState<RoutingProgress>();
  // The decorator keeps the last result, so closing and reopening the panel shows what the view still draws.
  const [result, setResult] = React.useState<RouteResult | undefined>(routingDecorator.result);
  const [showGrid, setShowGrid] = React.useState(routingDecorator.showGrid);
  const [error, setError] = React.useState<string>();
  const [placing, setPlacing] = React.useState(false);
  const [placed, setPlaced] = React.useState<DuctWriteResult>();

  React.useEffect(() => {
    routingIpc().routeDefaults().then((d) => {
      setDefaults(d);
      setSettings({ system: d.system, algorithm: d.algorithm, grid: d.grid, penalties: d.penalties, section: d.systems[d.system].section });
    }, (e) => setError(`Could not load the routing settings: ${e instanceof Error ? e.message : String(e)}`));
    return IpcApp.addListener(StudioApp.appChannel(ROUTING_PROGRESS_CHANNEL), (_event, p: RoutingProgress) => setProgress(p));
  }, []);

  if (!defaults || !settings)
    return <div className="bhom-routing">{error ?? "Loading the routing settings…"}</div>;

  const grid = (key: keyof Settings["grid"]) => (value: number) => setSettings({ ...settings, grid: { ...settings.grid, [key]: value } });
  const penalty = (key: keyof Omit<Settings["penalties"], "tierMultipliers">) => (value: number) =>
    setSettings({ ...settings, penalties: { ...settings.penalties, [key]: value } });
  const tier = (key: keyof Settings["penalties"]["tierMultipliers"]) => (value: number) =>
    setSettings({ ...settings, penalties: { ...settings.penalties, tierMultipliers: { ...settings.penalties.tierMultipliers, [key]: value } } });
  const section = (value: RoutingSection) => setSettings({ ...settings, section: value });
  const { section: s } = settings;

  const run = async (e: { preventDefault: () => void }) => {
    e.preventDefault();
    setRunning(true);
    setProgress(undefined);
    setError(undefined);
    setPlaced(undefined);
    try {
      const routed = await routingIpc().route(settings);
      routingDecorator.setResult(routed);
      setResult(routed);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setRunning(false);
    }
  };

  const place = async () => {
    if (!result)
      return;
    setPlacing(true);
    setError(undefined);
    setPlaced(undefined);
    try {
      setPlaced(await routingIpc().placeDucts(result));
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setPlacing(false);
    }
  };

  return (
    <form className="bhom-routing" onSubmit={run}>
      <fieldset disabled={running}>
        <label className="bhom-field">
          <span>Service</span>
          <select value={settings.system} onChange={(e) => setSettings({ ...settings, system: e.target.value, section: defaults.systems[e.target.value].section })}>
            {Object.keys(defaults.systems).map((system) => <option key={system} value={system}>{system}</option>)}
          </select>
        </label>
        <label className="bhom-field">
          <span>Algorithm</span>
          <select value={settings.algorithm} onChange={(e) => setSettings({ ...settings, algorithm: e.target.value as RoutingAlgorithm })}>
            <option value="astar">A*</option>
            <option value="dijkstra">Dijkstra</option>
          </select>
        </label>
        <div className="bhom-field"><span>Mode</span><span>Loop</span></div>

        <h4>Grid (m)</h4>
        {/* A 0.5 m leg grid has about 37,000 turn-aware nodes on the test case: expect minutes, not seconds. */}
        <SliderField label="Matrix spacing" value={settings.grid.matrixSpacing} min={0.5} max={4} step={0.5} onChange={grid("matrixSpacing")} />
        <SliderField label="Leg spacing" value={settings.grid.legSpacing} min={0.5} max={2} step={0.25} onChange={grid("legSpacing")} />

        <h4>Penalties (equivalent m)</h4>
        <SliderField label="Wall penetration" value={settings.penalties.wallPenetration} min={0} max={20} step={0.5} onChange={penalty("wallPenetration")} />
        <SliderField label="Beam penetration" value={settings.penalties.beamPenetration} min={0} max={20} step={0.5} onChange={penalty("beamPenetration")} />
        <SliderField label="Elbow" value={settings.penalties.elbow} min={0} max={10} step={0.5} onChange={penalty("elbow")} />
        <SliderField label="Crossover" value={settings.penalties.crossover} min={0} max={20} step={0.5} onChange={penalty("crossover")} />

        <h4>Multipliers (≥ 1)</h4>
        <NumberField label="Preferred" value={settings.penalties.tierMultipliers.preferred} min={1} onChange={tier("preferred")} />
        <NumberField label="High" value={settings.penalties.tierMultipliers.high} min={1} onChange={tier("high")} />
        <NumberField label="Low" value={settings.penalties.tierMultipliers.low} min={1} onChange={tier("low")} />
        <NumberField label="Adjacency" value={settings.penalties.adjacencyMultiplier} min={1} onChange={penalty("adjacencyMultiplier")} />

        {/* Keyed by system and shape, so the fields reset to the new section's sizes. */}
        <div key={`${settings.system}-${s.shape}`}>
          <h4>Section (m)</h4>
          <label className="bhom-field">
            <span>Shape</span>
            <select value={s.shape} onChange={(e) => section(e.target.value === "round" ? { shape: "round", diameter: 0.1 } : { shape: "rectangular", width: 0.4, height: 0.3 })}>
              <option value="round">Round</option>
              <option value="rectangular">Rectangular</option>
            </select>
          </label>
          {s.shape === "round"
            ? <NumberField label="Diameter" value={s.diameter} min={0.01} onChange={(diameter) => section({ ...s, diameter })} />
            : <>
              <NumberField label="Width" value={s.width} min={0.01} onChange={(width) => section({ ...s, width })} />
              <NumberField label="Height" value={s.height} min={0.01} onChange={(height) => section({ ...s, height })} />
            </>}
        </div>
      </fieldset>

      <button type="submit" className="bhom-button" disabled={running}>{running ? "Routing…" : "Run"}</button>
      {running && <div className="bhom-progress">
        {progress ? <progress max={progress.total} value={progress.done} /> : <progress />}
        <span>{progressLabel(progress)}</span>
      </div>}
      {error && <div className="bhom-error">{error}</div>}
      {result && !running && <>
        <label className="bhom-check">
          <input type="checkbox" checked={showGrid} onChange={(e) => { routingDecorator.setShowGrid(e.target.checked); setShowGrid(e.target.checked); }} />
          Show the {result.request.grid.legSpacing} m leg grid in the view
        </label>
        <RoutingResults result={result} />
        {result.response.segments.length > 0 && <button type="button" className="bhom-button" disabled={placing} onClick={place}>
          {placing ? "Placing…" : `Place ${result.request.outputKind}s`}
        </button>}
        {placed && <div className="bhom-placed">
          Placed {placed.placed} {result.request.outputKind}s ({placed.length.toFixed(1)} m) in the MEP Routing model
          {placed.replaced > 0 && `, replacing ${placed.replaced} from earlier runs`}
          {placed.spikeBoxesDeleted > 0 && `, and deleted ${placed.spikeBoxesDeleted} Spike B test boxes`}. Saved in the briefcase, not pushed.
        </div>}
      </>}
    </form>
  );
}

export function getRoutingWidgetProvider(): UiItemsProvider {
  return {
    id: "bhom-routing:routing",
    getWidgets: () => [
      {
        id: "bhom-routing:routing-widget",
        label: "BHoM routing",
        content: <RoutingWidget />,
        defaultState: WidgetState.Open,
        layouts: { standard: { location: StagePanelLocation.Right, section: StagePanelSection.Start } },
      },
    ],
  };
}
