import { type ChildProcessWithoutNullStreams, spawn } from "child_process";
import * as fs from "fs";
import * as path from "path";
import * as readline from "readline";
import { Logger } from "@itwin/core-bentley";
import { StudioHost } from "@itwin/studio-apps-backend-api";
import { LOG_CATEGORY } from "../common/Constants";

const HELPER_RELATIVE = "assets/helper/win-x64/Routing.Helper.exe";

/** Long-lived JSON-lines worker: one request per line on stdin, one response per line on stdout. */
export class HelperClient {
  private _child?: ChildProcessWithoutNullStreams;
  private _pending = new Map<number, (response: Record<string, unknown>) => void>();
  private _nextId = 1;
  public helperPath = "";
  public spawnMs = 0;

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

  public async start(): Promise<void> {
    if (this._child)
      return;

    this.helperPath = await HelperClient.locate();
    const started = Date.now();
    const child = spawn(this.helperPath, ["--serve"], { cwd: path.dirname(this.helperPath), windowsHide: true });

    readline.createInterface({ input: child.stdout }).on("line", (line) => {
      let message: Record<string, unknown>;
      try {
        message = JSON.parse(line);
      } catch {
        Logger.logWarning(LOG_CATEGORY, `helper stdout (not JSON): ${line}`);
        return;
      }
      const resolve = this._pending.get(message.id as number);
      this._pending.delete(message.id as number);
      resolve?.(message);
    });
    readline.createInterface({ input: child.stderr }).on("line", (line) => Logger.logInfo(LOG_CATEGORY, `helper: ${line}`));
    // Forget the child on exit or error, and fail anything still waiting, so the next request starts a fresh helper.
    const fail = (reason: string) => {
      if (this._child === child)
        this._child = undefined;
      this._pending.forEach((resolve) => resolve({ ok: false, error: reason }));
      this._pending.clear();
    };
    child.on("exit", (code) => {
      Logger.logWarning(LOG_CATEGORY, `helper exited with code ${code}`);
      fail(`helper exited with code ${code}`);
    });
    child.on("error", (error) => {
      Logger.logError(LOG_CATEGORY, `helper error: ${error.message}`);
      fail(`helper error: ${error.message}`);
    });

    // Only keep the child once it has actually started; a failed spawn leaves no stale process behind.
    await new Promise<void>((resolve, reject) => {
      child.once("spawn", () => resolve());
      child.once("error", reject);
    });
    this._child = child;
    this.spawnMs = Date.now() - started;
  }

  public async request(body: Record<string, unknown>, timeoutMs = 60000): Promise<Record<string, unknown>> {
    await this.start();
    const child = this._child;
    if (!child)
      throw new Error("Routing helper is not running");
    const id = this._nextId++;
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        this._pending.delete(id);
        reject(new Error(`helper request ${id} timed out after ${timeoutMs} ms`));
      }, timeoutMs);
      this._pending.set(id, (response) => {
        clearTimeout(timer);
        resolve(response);
      });
      child.stdin.write(`${JSON.stringify({ ...body, id })}\n`);
    });
  }

  public stop(): void {
    this._child?.stdin.write(`${JSON.stringify({ id: 0, op: "shutdown" })}\n`);
    this._child = undefined;
  }
}
