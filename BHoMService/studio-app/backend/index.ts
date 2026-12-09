import { IpcHandler, IpcHost } from "@itwin/core-backend";
import { Logger } from "@itwin/core-bentley";
import { StudioHost } from "@itwin/studio-apps-backend-api";
import { LOG_CATEGORY } from "../common/Constants";
import {
  type BriefcasePushResult, type BriefcaseReadResult, type BriefcaseWriteResult, type HelperSpikeResult, type RouteResult, type RouteSettings,
  ROUTING_CHANNEL, ROUTING_PROGRESS_CHANNEL, type RoutingIpcInterface,
} from "../common/RoutingIpc";
import { pushPendingChanges, readBriefcase, writeTestBox } from "./briefcaseSpike";
import { HelperClient } from "./helperClient";
import { routeBriefcase } from "./routeRun";

const helper = new HelperClient();

class RoutingIpcHandler extends IpcHandler implements RoutingIpcInterface {
  public get channelName() {
    return StudioHost.appChannel(ROUTING_CHANNEL);
  }

  public async route(settings: RouteSettings): Promise<RouteResult> {
    const progressChannel = StudioHost.appChannel(ROUTING_PROGRESS_CHANNEL);
    const result = await routeBriefcase(activeBriefcase(), helper, settings, (progress) => IpcHost.send(progressChannel, progress));
    const { status, totals } = result.response;
    Logger.logInfo(LOG_CATEGORY, `route: ${status}, ${totals.length.toFixed(1)} m, read ${result.readMs} ms, routed ${result.routeMs} ms`);
    return result;
  }

  public async runHelper(size: number): Promise<HelperSpikeResult> {
    const started = Date.now();
    const response = await helper.request({ op: "route", size });
    const { appInstallationDir } = await StudioHost.getLocations();
    return { helperPath: helper.helperPath, appInstallationDir, spawnMs: helper.spawnMs, roundTripMs: Date.now() - started, response };
  }

  public async readBriefcase(): Promise<BriefcaseReadResult> {
    return readBriefcase(activeBriefcase());
  }

  public async writeTestBox(): Promise<BriefcaseWriteResult> {
    return writeTestBox(activeBriefcase());
  }

  public async pushChanges(): Promise<BriefcasePushResult> {
    return pushPendingChanges(activeBriefcase(), "BHoM routing Phase 0: test box");
  }
}

function activeBriefcase() {
  const db = StudioHost.getActiveBriefcase();
  if (!db)
    throw new Error("No active briefcase: open an iModel in Curtis first.");
  return db;
}

let unregister: (() => void) | undefined;

export async function activateBackend() {
  const { productVersion } = StudioHost.runtimeInfo();
  Logger.logInfo(LOG_CATEGORY, `BHoM routing backend activated in iTwin Studio ${productVersion}`);
  unregister = RoutingIpcHandler.register();
  // Pay the helper's cold start (loading BHoM, 15–20 s after a fresh build) now rather than on the first Run. Not awaited.
  void helper.warmUp();
}

export async function deactivateBackend() {
  helper.stop();
  unregister?.();
  Logger.logInfo(LOG_CATEGORY, "BHoM routing backend deactivated");
}
