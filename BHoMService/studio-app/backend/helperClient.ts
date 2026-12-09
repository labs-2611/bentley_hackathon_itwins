import { type ChildProcessWithoutNullStreams, spawn } from "child_process";
import * as fs from "fs";
import * as path from "path";
import * as readline from "readline";
import { Logger } from "@itwin/core-bentley";
import { StudioHost } from "@itwin/studio-apps-backend-api";
import { LOG_CATEGORY } from "../common/Constants";
import type { RoutingProgress } from "../common/RoutingIpc";

const HELPER_RELATIVE = "assets/helper/win-x64/Routing.Helper.exe";

/** Timeout until the helper has answered: its first start after a fresh build loads BHoM, about 15–20 s. */
export const COLD_TIMEOUT_MS = 120000;
/** Timeout once it has answered. It restarts on every progress line, so it bounds the gap between lines, not a whole run. */
export const WARM_TIMEOUT_MS = 60000;
/** Restarts in a row after a crash or a timeout. Any reply resets the count. */
const MAX_RESTARTS = 3;

type Reply = Record<string, unknown>;

interface Pending {
  resolve: (reply: Reply) => void;
  onProgress?: (progress: RoutingProgress) => void;
  restartTimer: () => void;
}

/**
 * Long-lived JSON-lines worker: one request per line on stdin; zero or more progress lines, then one reply, per request on stdout.
 * A helper that crashes, or stops answering until a request times out, is replaced by a fresh one, which is warmed up at once.
 */
export class HelperClient {
  private _child?: ChildProcessWithoutNullStreams;
  private _starting?: Promise<void>;
  private _pending = new Map<number, Pending>();
  private _nextId = 1;
  private _warm = false;
  private _restarts = 0;
  public helperPath = "";
  public spawnMs = 0;
  /** The latest warm-up, from warmUp() or a restart. It never rejects. */
  public warming?: Promise<void>;

  /** Process id of the running helper, if there is one. */
  public get pid(): number | undefined {
    return this._child?.pid;
  }

  public static async locate(): Promise<string> {
    // resolveAssetPath maps "assets/..." to "<app>/dist/assets/...". For a local app in Curtis it returns a path relative
    // to the process's working folder, so make it absolute: spawn resolves a relative command against its own cwd option.
    const candidate = path.resolve(StudioHost.resolveAssetPath(HELPER_RELATIVE));
    if (fs.existsSync(candidate))
      return candidate;

    const { appInstallationDir } = await StudioHost.getLocations();
    const fallback = path.join(appInstallationDir, StudioHost.runtimeInfo().appId, "dist", HELPER_RELATIVE);
    if (fs.existsSync(fallback))
      return fallback;

    throw new Error(`Routing helper not found at ${candidate} or ${fallback}`);
  }

  /** Starts the helper unless it is running. Concurrent calls share one start. */
  public async start(): Promise<void> {
    if (this._child)
      return;
    this._starting ??= this.spawnHelper().finally(() => (this._starting = undefined));
    return this._starting;
  }

  /** Starts the helper and pings it, so the cold start is paid before the first route. Failures are logged, not thrown. */
  public async warmUp(): Promise<void> {
    const started = Date.now();
    this.warming = this.request({ op: "ping" }, COLD_TIMEOUT_MS).then(
      (reply) => Logger.logInfo(LOG_CATEGORY, `helper warm-up: ${reply.ok ? "ok" : String(reply.error)} after ${Date.now() - started} ms`),
      (error) => Logger.logWarning(LOG_CATEGORY, `helper warm-up failed: ${error instanceof Error ? error.message : String(error)}`));
    return this.warming;
  }

  /**
   * Sends one request and resolves with its reply. Progress lines go to onProgress, and each restarts the timeout.
   * The timeout defaults to COLD_TIMEOUT_MS until the helper has answered, then WARM_TIMEOUT_MS.
   * If the helper exits first, the reply is { ok: false, error }.
   */
  public async request(body: Reply, timeoutMs?: number, onProgress?: (progress: RoutingProgress) => void): Promise<Reply> {
    await this.start();
    const child = this._child;
    if (!child)
      throw new Error("Routing helper is not running");
    const id = this._nextId++;
    const timeout = timeoutMs ?? (this._warm ? WARM_TIMEOUT_MS : COLD_TIMEOUT_MS);
    return new Promise((resolve, reject) => {
      let timer: NodeJS.Timeout | undefined;
      const restartTimer = () => {
        clearTimeout(timer);
        timer = setTimeout(() => {
          this._pending.delete(id);
          reject(new Error(`helper request ${id} timed out after ${timeout} ms with no reply or progress`));
          // A helper that stops answering may be stuck in a search, and would hold up every later request: replace it.
          if (this._child === child)
            child.kill();
        }, timeout);
      };
      restartTimer();
      this._pending.set(id, { resolve: (reply) => { clearTimeout(timer); resolve(reply); }, onProgress, restartTimer });
      child.stdin.write(`${JSON.stringify({ ...body, id })}\n`);
    });
  }

  public stop(): void {
    const child = this._child;
    this._child = undefined;
    child?.stdin.write(`${JSON.stringify({ id: 0, op: "shutdown" })}\n`);
  }

  private async spawnHelper(): Promise<void> {
    this.helperPath = await HelperClient.locate();
    const started = Date.now();
    const child = spawn(this.helperPath, ["--serve"], { cwd: path.dirname(this.helperPath), windowsHide: true });

    readline.createInterface({ input: child.stdout }).on("line", (line) => this.onLine(child, line));
    readline.createInterface({ input: child.stderr }).on("line", (line) => Logger.logInfo(LOG_CATEGORY, `helper: ${line}`));
    child.stdin.on("error", (error) => Logger.logWarning(LOG_CATEGORY, `helper stdin: ${error.message}`));
    child.on("exit", (code) => this.onExit(child, `helper exited with code ${code}`));
    child.on("error", (error) => this.onExit(child, `helper error: ${error.message}`));

    // Only keep the child once it has actually started; a failed spawn leaves no stale process behind.
    await new Promise<void>((resolve, reject) => {
      child.once("spawn", () => resolve());
      child.once("error", reject);
    });
    this._child = child;
    this._warm = false;
    this.spawnMs = Date.now() - started;
  }

  private onLine(child: ChildProcessWithoutNullStreams, line: string): void {
    let message: Reply;
    try {
      message = JSON.parse(line);
    } catch {
      Logger.logWarning(LOG_CATEGORY, `helper stdout (not JSON): ${line}`);
      return;
    }
    if (child === this._child) {
      this._warm = true;
      this._restarts = 0;
    }

    const id = message.id as number;
    const pending = this._pending.get(id);
    if (message.progress) {
      pending?.restartTimer();
      pending?.onProgress?.(message.progress as RoutingProgress);
      return;
    }
    this._pending.delete(id);
    pending?.resolve(message);
  }

  // Fails everything still waiting and starts a fresh helper, unless this one was stopped on purpose or never started.
  private onExit(child: ChildProcessWithoutNullStreams, reason: string): void {
    if (child !== this._child)
      return;
    Logger.logWarning(LOG_CATEGORY, reason);
    this._child = undefined;
    this._pending.forEach((pending) => pending.resolve({ ok: false, error: reason }));
    this._pending.clear();

    if (this._restarts >= MAX_RESTARTS) {
      Logger.logError(LOG_CATEGORY, `helper failed ${MAX_RESTARTS} restarts in a row; the next request starts it again`);
      return;
    }
    this._restarts++;
    Logger.logInfo(LOG_CATEGORY, `restarting the helper (attempt ${this._restarts})`);
    void this.warmUp();
  }
}
