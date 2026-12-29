# Xygnal web app

Angular 22, TypeScript and Tailwind, with the shared `@jagveerllc/design` and `@jagveerllc/platform` packages. The app loads its sign-in and connector settings from `GET /api/config` before starting. Nothing is configured at build time.

## Local development

Run the API at `http://localhost:5080` as [CONTRIBUTING.md](../../CONTRIBUTING.md#development-setup) says. From this directory with Node.js 22.22.3+ (22.x) or 24.15+ (24.x), run the following commands.

```sh
npm ci
npm start
```

Open `http://localhost:4200` and sign in. Use **Try sample products** on the first screen to explore two made-up products without credentials or live requests. Remove both from Settings.

## Verification

```sh
npm run lint
npm run format:check
npm run typecheck
npm test -- --watch=false
npm run build
```

Production files are generated in `dist/xygnal/browser`. The [end-to-end tests](../../test/e2e/README.md) run the whole stack.

## Boundaries

- The app switcher, workspace menu, sign-in, API keys component, dialogs, toasts, dates and unsaved changes come from the shared packages. Change them there.
- Pages read through `load()` (`core/load.ts`) and show `<app-load-error>` with a retry when that fails. Forms show a failed save themselves, keep what was typed and warn before it is lost (`core/save-error.ts`, `trackUnsavedChanges`).
- What is open is in the address (`?actionId=`, `?contactId=`, `?campaignId=`), so it has a link and the Back button works.
- Workspace pages use the route-scoped `Portfolio` service. The router discards it when the workspace changes. Preserve the selected product in navigation, without carrying unrelated draft or contact identifiers.
- Research is ephemeral. Do not log prompts, cache results, fetch returned URLs or export them to other workflows. Google Search suggestions are confined to a sandboxed iframe.
