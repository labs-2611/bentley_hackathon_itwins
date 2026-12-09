import { StudioHost } from "@itwin/studio-apps-backend-api";
import { IpcHandler } from "@itwin/core-backend";
import { Logger } from "@itwin/core-bentley";
import { HelperClient } from "../helperClient";
import { activateBackend } from "../index";

describe("activateBackend", () => {
  it("logs the running iTwin Studio version, registers the IPC handler and warms up the helper", async () => {
    jest.mocked(StudioHost).runtimeInfo.mockReturnValue({ ...StudioHost.runtimeInfo(), productVersion: "1.2.3" });
    const logInfo = jest.spyOn(Logger, "logInfo");
    // IpcHost only exists inside Studio, so registration is stubbed here, and so is the helper process.
    const register = jest.spyOn(IpcHandler, "register").mockReturnValue(() => {});
    const warmUp = jest.spyOn(HelperClient.prototype, "warmUp").mockResolvedValue();

    await activateBackend();

    expect(logInfo).toHaveBeenCalledWith(expect.any(String), "BHoM routing backend activated in iTwin Studio 1.2.3");
    expect(register).toHaveBeenCalled();
    expect(warmUp).toHaveBeenCalled();
  });
});
