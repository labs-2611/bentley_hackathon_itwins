import { StudioApp } from "@itwin/studio-apps-frontend-api";
import { UiFramework } from "@itwin/appui-react";
import { IModelApp, type IModelConnection } from "@itwin/core-frontend";
import { activateFrontend, deactivateFrontend } from "../index";
import { routingDecorator } from "../RoutingDecorator";

describe("activateFrontend", () => {
  let removeDecorator: jest.Mock;

  beforeEach(() => {
    removeDecorator = jest.fn();
    jest.spyOn(IModelApp, "localization", "get").mockReturnValue({
      registerNamespace: jest.fn(async () => {}),
      unregisterNamespace: jest.fn(),
      getLocalizedString: (key: string | string[]) => String(key),
    } as Partial<typeof IModelApp.localization> as typeof IModelApp.localization);
    jest.spyOn(UiFramework.frontstages, "addFrontstage").mockImplementation(() => {});
    jest.spyOn(IModelApp, "viewManager", "get").mockReturnValue({
      addDecorator: jest.fn(() => removeDecorator),
      invalidateDecorationsAllViews: jest.fn(),
    } as Partial<typeof IModelApp.viewManager> as typeof IModelApp.viewManager);
  });

  afterEach(async () => {
    await deactivateFrontend();
  });

  it("adds the viewer frontstage and a sidebar button that is disabled until an iModel is open", async () => {
    await activateFrontend();

    expect(UiFramework.frontstages.addFrontstage).toHaveBeenCalledTimes(1);
    expect(StudioApp.addSidebarButton).toHaveBeenCalledWith(expect.objectContaining({ isDisabled: true }));
  });

  it("enables the sidebar button when an iModel is opened, and clears the last route's decorations", async () => {
    await activateFrontend();
    const clear = jest.spyOn(routingDecorator, "setResult");

    UiFramework.onIModelConnectionChanged.raiseEvent({} as IModelConnection);

    expect(StudioApp.updateSidebarButton).toHaveBeenCalledWith(expect.objectContaining({ isDisabled: false }));
    expect(clear).toHaveBeenCalledWith(undefined);
  });

  it("adds the routing decorator to the view manager while active", async () => {
    await activateFrontend();
    expect(IModelApp.viewManager.addDecorator).toHaveBeenCalledWith(routingDecorator);

    await deactivateFrontend();
    expect(removeDecorator).toHaveBeenCalledTimes(1);
  });
});
