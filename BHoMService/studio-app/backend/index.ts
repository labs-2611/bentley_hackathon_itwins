import { StudioHost } from "@itwin/studio-apps-backend-api";
import { Logger } from "@itwin/core-bentley";
import { LOG_CATEGORY } from "../common/Constants";

export async function activateBackend() {
  const { productVersion } = StudioHost.runtimeInfo();
  Logger.logInfo(LOG_CATEGORY, `Hello World from iTwin Studio ${productVersion}!`);
}

export async function deactivateBackend() {
  Logger.logInfo(LOG_CATEGORY, "Goodbye!");
}
