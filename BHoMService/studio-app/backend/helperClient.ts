import { type ChildProcessWithoutNullStreams, spawn } from "child_process";
import * as fs from "fs";
import * as path from "path";
import * as readline from "readline";
import { Logger } from "@itwin/core-bentley";
import { StudioHost } from "@itwin/studio-apps-backend-api";
import { LOG_CATEGORY } from "../common/Constants";

const HELPER_RELATIVE = "assets/helper/win-x64/Spike.BHoM.exe";

/** Long-lived JSON-lines worker: one request per line on stdin, one response per line on stdout. */
export class HelperClient {
  private _child?: ChildProcessWithoutNullStreams;
  private _pending = new Map<number, (response: Record<string, unknown>) => void>();
  private _nextId = 1;
  public helperPath = "";
  public spawnMs = 0;

  public static async locate(): Promise<string> {
    // resolveAssetPath maps "assets/..." to "<app>/dist/assets/...", for local and installed apps alike.
    const candidate = StudioHost.resolveAssetPath(HELPER_RELATIVE);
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
    this._child = child;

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
    child.on("exit", (code) => {
      Logger.logWarning(LOG_CATEGORY, `helper exited with code ${code}`);
      this._child = undefined;
      this._pending.forEach((resolve) => resolve({ ok: false, error: `helper exited with code ${code}` }));
      this._pending.clear();
    });

    await new Promise<void>((resolve, reject) => {
      child.once("spawn", () => resolve());
      child.once("error", reject);
    });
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
