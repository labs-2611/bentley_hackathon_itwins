// Frontend <-> backend IPC contract for the Phase 0 spikes. Wrap the channel with appChannel on both sides.
export const ROUTING_CHANNEL = "routing";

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
  runHelper(size: number): Promise<HelperSpikeResult>;
  readBriefcase(): Promise<BriefcaseReadResult>;
  writeTestBox(): Promise<BriefcaseWriteResult>;
  pushChanges(): Promise<BriefcasePushResult>;
}
