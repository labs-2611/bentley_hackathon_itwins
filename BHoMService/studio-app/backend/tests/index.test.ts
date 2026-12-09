import { StudioHost } from "@itwin/studio-apps-backend-api";
import { IpcHandler } from "@itwin/core-backend";
import { Logger } from "@itwin/core-bentley";
import { activateBackend } from "../index";

describe("activateBackend", () => {
  it("logs the running iTwin Studio version and registers the IPC handler", async () => {
    jest.mocked(StudioHost).runtimeInfo.mockReturnValue({ ...StudioHost.runtimeInfo(), productVersion: "1.2.3" });
    const logInfo = jest.spyOn(Logger, "logInfo");
    // IpcHost only exists inside Studio, so registration is stubbed here.
    const register = jest.spyOn(IpcHandler, "register").mockReturnValue(() => {});

    await activateBackend();

    expect(logInfo).toHaveBeenCalledWith(expect.any(String), "BHoM routing backend activated in iTwin Studio 1.2.3");
    expect(register).toHaveBeenCalled();
  });
});
