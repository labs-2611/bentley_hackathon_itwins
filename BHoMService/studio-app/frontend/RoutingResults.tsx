import React from "react";
import type { RoutingCounts, TerminalRef } from "../common/RoutingContract";
import type { RouteResult } from "../common/RoutingIpc";

// One run's results: the stop order, a row per leg with a totals row, the cost breakdown and the warnings.

const metres = (value: number) => value.toFixed(1);

function CountCells({ counts }: { counts: RoutingCounts }) {
  return <>
    <td>{counts.elbows}</td>
    <td>{counts.wallPenetrations}</td>
    <td>{counts.beamPenetrations}</td>
    <td>{counts.crossings}</td>
  </>;
}

export function RoutingResults({ result }: { result: RouteResult }) {
  const { request, response } = result;
  const names = new Map(request.stops.map((stop) => [stop.stopId, stop.name]));
  const name = (terminal: TerminalRef) =>
    terminal.kind === "stop" ? names.get(terminal.stopId ?? "") ?? terminal.stopId : terminal.kind === "origin" ? request.origin.name : "Return";
  const { totals } = response;
  const cost = totals.cost;

  return (
    <div className="bhom-results">
      <div className={`bhom-status bhom-status-${response.status}`}>
        {response.status === "ok" ? "Routed" : response.status === "partial" ? "Partly routed" : "Not routed"}
        {` in ${response.timings.total.toFixed(1)} s (iModel read in ${result.readMs} ms)`}
        {response.error && `: ${response.error}`}
      </div>
      {response.stopOrder.length > 0 && <div>Order: {request.origin.name} → {response.stopOrder.map((id) => names.get(id) ?? id).join(" → ")} → back</div>}

      <table className="bhom-table">
        <thead>
          <tr><th>Leg</th><th>From → to</th><th>m</th><th>Cost</th><th title="Elbows">Elb</th><th title="Wall penetrations">Wall</th><th title="Beam penetrations">Beam</th><th title="Crossings of earlier legs">X</th><th>s</th></tr>
        </thead>
        <tbody>
          {response.legs.map((leg) => (
            <tr key={leg.index} className={leg.status === "failed" ? "bhom-failed" : undefined} title={leg.message}>
              <td>{leg.index + 1}</td>
              <td>{name(leg.from)} → {name(leg.to)}</td>
              <td>{metres(leg.length)}</td>
              <td>{metres(leg.cost.total)}</td>
              <CountCells counts={leg.counts} />
              <td>{leg.solveTime.toFixed(2)}</td>
            </tr>
          ))}
        </tbody>
        <tfoot>
          <tr>
            <td colSpan={2}>Total</td>
            <td>{metres(totals.length)}</td>
            <td>{metres(cost.total)}</td>
            <CountCells counts={totals.counts} />
            <td>{totals.solveTime.toFixed(2)}</td>
          </tr>
        </tfoot>
      </table>
      <div>
        Cost {metres(cost.total)} = length {metres(cost.length)} + rooms {metres(cost.room)} + elbows {metres(cost.elbow)}
        {" "}+ walls {metres(cost.wall)} + beams {metres(cost.beam)} + reuse {metres(cost.reuse)} (equivalent m)
      </div>

      {response.warnings.length > 0 && <>
        <h4>Warnings ({response.warnings.length})</h4>
        <ul className="bhom-warnings">
          {response.warnings.map((warning, i) => <li key={i}><code>{warning.code}</code> {warning.message}</li>)}
        </ul>
      </>}
    </div>
  );
}
