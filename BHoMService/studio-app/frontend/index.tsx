import { LOCALE_NAMESPACE } from "../common/Constants";
import { IModelApp, type IModelConnection } from "@itwin/core-frontend";
import { SvgVisibilityShow } from "@itwin/itwinui-icons-react";
import { UiFramework, UiItemsManager } from "@itwin/appui-react";
import React from "react";
import { frontstageId, getFrontstageProvider } from "./ViewerFrontstage";
import { getRoutingWidgetProvider } from "./RoutingWidget";
import { routingDecorator } from "./RoutingDecorator";
import { StudioApp } from "@itwin/studio-apps-frontend-api";

const SidebarButtonId = `${LOCALE_NAMESPACE}:viewer`;
const listeners: (() => void)[] = [];

export async function activateFrontend(): Promise<void> {
  await IModelApp.localization.registerNamespace(LOCALE_NAMESPACE);
  const viewerFrontstage = getFrontstageProvider();
  UiFramework.frontstages.addFrontstage(viewerFrontstage);
  const routingProvider = getRoutingWidgetProvider();
  UiItemsManager.register(routingProvider, { stageIds: [frontstageId] });
  listeners.push(() => UiItemsManager.unregister(routingProvider.id));
  listeners.push(IModelApp.viewManager.addDecorator(routingDecorator));

  // Add a button to the sidebar navigation panel. Once user clicks on it, the app activates it's own frontstage.
  StudioApp.addSidebarButton({
    id: SidebarButtonId,
    iconNode: <SvgVisibilityShow />, // Customize as needed
    label: IModelApp.localization.getLocalizedString(`${LOCALE_NAMESPACE}:viewer.sidebarLabel`), // Customize as needed
    onClick: async () => {
      const activeFrontstageId = viewerFrontstage.id;
      await UiFramework.frontstages.setActiveFrontstage(activeFrontstageId);
    },
    isActive: false,
    isDisabled: true,
    disableReason: IModelApp.localization.getLocalizedString(`${LOCALE_NAMESPACE}:viewer.sidebarDisabled`),
  });

  // Since the frontstage needs an active iModel connection, the sidebar button is disabled unless/until one is selected.
  // Additional checks could be performed here, e.g. to check for required schemas/ verify that the iModel was opened for writing, etc.
  const onIModelConnectionChanged = (iModel?: IModelConnection) => {
    routingDecorator.setResult(undefined); // the last route belongs to the iModel that was open
    StudioApp.updateSidebarButton({
      id: SidebarButtonId,
      isDisabled: iModel === undefined,
    });
  };

  listeners.push(UiFramework.onIModelConnectionChanged.addListener(onIModelConnectionChanged));
}

export async function deactivateFrontend() {
  IModelApp.localization.unregisterNamespace(LOCALE_NAMESPACE);
  listeners.forEach((removeListener) => removeListener());
  listeners.length = 0;
}
