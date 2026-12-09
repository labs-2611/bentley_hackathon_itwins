/** @type { import("jest").Config } */
const config = {
  // NOTE: when `projects` is used, jest ignores top level options such as `transform` and `testEnvironment`,
  // so every project has to configure its own. Passing `tsconfig` through `globals` is deprecated in ts-jest 29.
  projects: [
    {
      displayName: "backend",
      clearMocks: true,
      restoreMocks: true,
      testEnvironment: "node",
      testMatch: ["<rootDir>/backend/**/*.test.ts"],
      setupFilesAfterEnv: ["<rootDir>/backend/jest.setup.ts"],
      moduleNameMapper: {
        // iTwin Studio provides the Studio API at runtime, so tests load the API fake its package ships.
        "^@(bentley|itwin)/studio-apps-backend-api$": "@$1/studio-apps-backend-api/testing/replacement",
      },
      transform: {
        "^.+\\.tsx?$": ["ts-jest", { tsconfig: "<rootDir>/backend/tsconfig.json" }],
      },
    },
    {
      displayName: "frontend",
      clearMocks: true,
      restoreMocks: true,
      testEnvironment: "jsdom",
      testMatch: ["<rootDir>/frontend/**/*.test.ts", "<rootDir>/frontend/**/*.test.tsx"],
      setupFilesAfterEnv: ["<rootDir>/frontend/jest.setup.ts"],
      moduleNameMapper: {
        // iTwin Studio provides the Studio API at runtime, so tests load the API fake its package ships.
        "^@(bentley|itwin)/studio-apps-frontend-api$": "@$1/studio-apps-frontend-api/testing/replacement",
        "\\.(jpg|jpeg|png|gif|eot|otf|webp|svg|ttf|woff|woff2|mp4|webm|wav|mp3|m4a|aac|oga)$":
          "<rootDir>/__mocks__/fileMock.js",
        "\\.(css|less|scss|sass)$": "identity-obj-proxy",
      },
      transform: {
        "^.+\\.[tj]sx?$": ["ts-jest", { tsconfig: "<rootDir>/frontend/tsconfig.json" }],
      },
      // Some @itwin packages ship only ES modules.
      transformIgnorePatterns: ["/node_modules/(?!(\\.pnpm|@itwin)/)"],
    },
  ],
};

module.exports = config;
