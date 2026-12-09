import { StudioHost } from "@itwin/studio-apps-backend-api";
import { Logger } from "@itwin/core-bentley";
import { activateBackend } from "../index";

describe("activateBackend", () => {
  it("greets the running iTwin Studio version", async () => {
    jest.mocked(StudioHost).runtimeInfo.mockReturnValue({ ...StudioHost.runtimeInfo(), productVersion: "1.2.3" });
    const logInfo = jest.spyOn(Logger, "logInfo");

    await activateBackend();

    expect(logInfo).toHaveBeenCalledWith(expect.any(String), "Hello World from iTwin Studio 1.2.3!");
  });
});
