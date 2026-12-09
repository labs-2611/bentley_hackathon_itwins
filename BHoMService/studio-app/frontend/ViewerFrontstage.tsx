import React from "react";

import {
  ContentGroup,
  ContentGroupProvider,
  FrontstageUtilities,
  StageUsage,
  StandardContentLayouts,
  UiFramework,
} from "@itwin/appui-react";
import { type IModelConnection, ViewCreator3d, type ViewState } from "@itwin/core-frontend";
import { ViewportComponent } from "@itwin/imodel-components-react";
import { createECSchemaProvider, createECSqlQueryExecutor, createIModelKey } from "@itwin/presentation-core-interop";
import { createCachingECClassHierarchyInspector } from "@itwin/presentation-shared";
import { enableUnifiedSelectionSyncWithIModel } from "@itwin/unified-selection";
import { StudioApp } from "@itwin/studio-apps-frontend-api";
import { SchemaContext } from "@itwin/ecschema-metadata";
import { ECSchemaRpcLocater } from "@itwin/ecschema-rpcinterface-common";

import { APP_NAMESPACE } from "../common/Constants";

/**
 * Basic 3D frontstage used to view the selected iModel.
 * Can be customized with tools, widgets, etc.
 * Visit https://developer.bentley.com/ for more information.
 */

export const frontstageId = `${APP_NAMESPACE}ViewerFrontstageId`;

interface UnifiedSelectionViewportControlProps {
  viewState: ViewState;
  iModelConnection: IModelConnection;
}

/**
 * A ContentGroupProvider that provides a ContentGroup with a single Viewport.
 */
class MyCustomContentGroupProvider extends ContentGroupProvider {
  public override async contentGroup(): Promise<ContentGroup> {
    const iModelConnection = UiFramework.getIModelConnection();
    if (!iModelConnection) throw Error("No iModelConnection");
    const viewCreator = new ViewCreator3d(iModelConnection);
    const viewState = await viewCreator.createDefaultView();
    return new ContentGroup({
      id: `${frontstageId}-content-group`,
      layout: StandardContentLayouts.singleView,
      contents: [
        {
          id: `${frontstageId}-viewer`,
          // eslint-disable-next-line @typescript-eslint/no-deprecated
          classId: "",
          content: <UnifiedSelectionViewportContent iModelConnection={iModelConnection} viewState={viewState} />,
        },
      ],
    });
  }
}

export const getFrontstageProvider = () =>
  FrontstageUtilities.createStandardFrontstage({
    id: frontstageId,
    usage: StageUsage.General,
    contentGroupProps: new MyCustomContentGroupProvider(),
  });

export const UnifiedSelectionViewportContent = (props: UnifiedSelectionViewportControlProps) => {
  React.useEffect(() => {
    const iModelAccess = {
      ...createECSqlQueryExecutor(props.iModelConnection),
      ...createCachingECClassHierarchyInspector({
        schemaProvider: createECSchemaProvider(getSchemaContext(props.iModelConnection)),
      }),
      key: createIModelKey(props.iModelConnection),
      hiliteSet: props.iModelConnection.hilited,
      selectionSet: props.iModelConnection.selectionSet,
    };

    return enableUnifiedSelectionSyncWithIModel({
      imodelAccess: iModelAccess,
      selectionStorage: StudioApp.getUnifiedSelectionStorage(),
      activeScopeProvider: () => "element",
    });
  }, [props.iModelConnection]);

  return <ViewportComponent viewState={props.viewState} imodel={props.iModelConnection} />;
};

const schemaContextCache = new Map<string, SchemaContext>();

/**
 * All tree components delivered with @itwin/tree-widget-react require a SchemaContext to be able to access iModels metadata.
 * @param imodel current iModel
 * @returns SchemaContext for the current iModel
 */
function getSchemaContext(imodel: IModelConnection) {
  const key = imodel.getRpcProps().key;
  let schemaContext = schemaContextCache.get(key);
  if (!schemaContext) {
    const schemaLocater = new ECSchemaRpcLocater(imodel.getRpcProps());
    schemaContext = new SchemaContext();
    schemaContext.addLocater(schemaLocater);
    schemaContextCache.set(key, schemaContext);
    imodel.onClose.addOnce(() => schemaContextCache.delete(key));
  }

  return schemaContext;
}
