# End-to-end tests

Playwright drives the whole Compose stack (nginx, API, worker and PostgreSQL) in Chromium from 320 to 1440 px, with
`test-accounts` of `@jagveerllc/platform` in place of Accounts and its identity provider. CI runs it on every push to `main`.

From the repository root, with Docker and Node.js 22.22.3+ (22.x) or 24.15+ (24.x):

```bash
export COMPOSE_PROJECT_NAME=xygnal-e2e COMPOSE_FILE=compose.yaml:test/e2e/compose.e2e.yaml
(cd spa/xygnal && npm ci)      # brings test-accounts
docker compose up --build --wait
scripts/compose-smoke.sh
(cd test/e2e && npm ci && npx playwright install chromium && npm test)
docker compose down --volumes
```

Each test signs in as a new person, so tests don't share data and can run again on the same stack. On other ports, set
`HTTP_PORT`, `POSTGRES_PORT` and `ACCOUNTS_PORT` for Compose, and `APP` and `ACCOUNTS` (both `http://localhost:<port>`)
for the tests. `CHROME` runs them in another Chrome.

- `specs/workflow.spec.ts`: product, source, match, action and result
- `specs/growth.spec.ts`: campaign link, contact, opt-out and erasure
- `specs/team.spec.ts`: two people in a Team, with an owner, the people met at a match, a CSV file and the calendar
- `specs/a11y.spec.ts`: axe (WCAG 2.2 AA) on every page in both themes; add a new page or dialog to it
- `specs/api.spec.ts`: API keys, a connected assistant, MCP, idempotent writes, signed events and expired links
- `specs/accounts.spec.ts`: switching workspaces, one without Xygnal, and signing out in another tab
