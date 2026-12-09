import { StudioHost } from "@itwin/studio-apps-backend-api";
import { resetStudioHost } from "@itwin/studio-apps-backend-api/testing";

const reset = () => resetStudioHost(StudioHost, { fn: jest.fn });
// Reset now so the mocks exist inside describe blocks, and again before each test.
reset();
beforeEach(reset);
