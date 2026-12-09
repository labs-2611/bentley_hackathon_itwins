import { StudioApp } from "@itwin/studio-apps-frontend-api";
import { UiFramework } from "@itwin/appui-react";
import { IModelApp, type IModelConnection } from "@itwin/core-frontend";
import { activateFrontend, deactivateFrontend } from "../index";

describe("activateFrontend", () => {
  beforeEach(() => {
    jest.spyOn(IModelApp, "localization", "get").mockReturnValue({
      registerNamespace: jest.fn(async () => {}),
      unregisterNamespace: jest.fn(),
      getLocalizedString: (key: string | string[]) => String(key),
    } as Partial<typeof IModelApp.localization> as typeof IModelApp.localization);
    jest.spyOn(UiFramework.frontstages, "addFrontstage").mockImplementation(() => {});
  });

  afterEach(async () => {
    await deactivateFrontend();
  });

  it("adds the viewer frontstage and a sidebar button that is disabled until an iModel is open", async () => {
    await activateFrontend();

    expect(UiFramework.frontstages.addFrontstage).toHaveBeenCalledTimes(1);
    expect(StudioApp.addSidebarButton).toHaveBeenCalledWith(expect.objectContaining({ isDisabled: true }));
  });

  it("enables the sidebar button when an iModel is opened", async () => {
    await activateFrontend();

    UiFramework.onIModelConnectionChanged.raiseEvent({} as IModelConnection);

    expect(StudioApp.updateSidebarButton).toHaveBeenCalledWith(expect.objectContaining({ isDisabled: false }));
  });
});
