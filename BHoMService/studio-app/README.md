# Viewer Curtis app

Starter template for building a Curtis app. Demonstrates how to add a sidebar button which activates an iModel viewer.

[Learn more about apps](https://itwinstudio.bentley.com/getting-started/app-creation)

## File Structure

- `backend/` - Code executed on the backend
- `frontend/` - Code executed on the frontend
- `package.json` - [npm configuration file](https://docs.npmjs.com/cli/v11/configuring-npm/package-json)
- `app.config.json` - app configuration file that controls startup behavior and appearance in iTwin Studio

## Getting Started

### Prerequisites

1. Node.js 22 (22.13 or later) or 24, and pnpm 11
2. [iTwin Studio](https://itwinstudio.bentley.com/getting-started/download), with the `iTwinStudio` command on your PATH
3. Curtis (`itwin-studio-app`), the iTwin Studio app your app runs in. Curtis loads local apps without developer support.

Run `pnpm install` once.

### Using Visual Studio Code

Run one of these launch configurations from the Run and Debug panel:

- `Run in Studio (without developer support)` builds your app, starts it in Curtis, and shows the log in the Debug Console. It works without administrator rights.
- `Debug in Studio` also attaches the debugger to your app and reloads Curtis when you change the code. It needs [developer support](https://itwinstudio.bentley.com/getting-started/dev-support), which an administrator enables.

### Using the Command Line

1. Run `pnpm dev` to build your app and rebuild it when you change the code
2. Run `pnpm start` to start Curtis with your app

`pnpm start` does not reload rebuilt apps: rerun it to load your changes, or use `Debug in Studio` to reload automatically.

### Seeing your app run

Your app activates once an iTwin is open in Curtis. Until then, its code does not run.

Your app's log messages are written to Curtis' log file. Run `iTwinStudio paths` to find the logs folder, then look in the `itwin-studio-app` folder. [Learn more about logging](https://itwinstudio.bentley.com/guides/logging)

## Before you publish

Replace the template's `description` in `package.json` and `displayNameEnglish` in `app.config.json` with your own.

## Debugging

- [Debugging in VS Code](https://itwinstudio.bentley.com/guides/debugging)

## Additional Resources

- [iTwin Studio App Development FAQ](https://itwinstudio.bentley.com/guides/faq) - Adding styles, settings, images, and more
- [Troubleshooting](https://itwinstudio.bentley.com/guides/troubleshooting)
