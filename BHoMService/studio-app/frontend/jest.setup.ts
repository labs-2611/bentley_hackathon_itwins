import "@testing-library/jest-dom";
import { StudioApp } from "@itwin/studio-apps-frontend-api";
import { resetStudioApp } from "@itwin/studio-apps-frontend-api/testing";

const reset = () => resetStudioApp(StudioApp, { fn: jest.fn });
// Reset now so the mocks exist inside describe blocks, and again before each test.
reset();
beforeEach(reset);
