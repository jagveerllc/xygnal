# CLAUDE.md

Guidance for Claude Code (and other coding agents) working in this repository.

## Overview

Xygnal helps builders find the communities, events and conversations where their product could help.
Products and sources produce signals; signals rank into opportunities; people review them, plan actions,
hand them off or send them after approving the exact message, and compare recorded results in campaigns.
It is open source (AGPL-3.0-only, see NOTICE) and self-hostable with docker compose or the Helm chart, next to
Accounts, which every deployment needs: it signs people in and keeps workspaces, members, plans, usage and email
settings. Never add code that works without it or keeps a second copy of what it manages.
User documentation is indexed in `docs/README.md`; release notes are in `CHANGELOG.md`.

## Layout

```text
backend/            .NET 10 solution (Xygnal.slnx)
  Xygnal.Api/         Endpoints/<Area>Endpoints.cs (thin: they send MediatR requests), Auth/ (API keys, assistants),
                      Mcp/ (assistant tools), Startup/, Program.cs
  Xygnal.Application/ <Area>/: one file per request with its handler and validator, and the options
  Xygnal.Domain/      Entities
  Xygnal.Infrastructure/ EF Core and migrations, Identity/ (who signed in, erasing them), workers, providers
  Xygnal.Tests/       xUnit; XYGNAL_TEST_POSTGRES enables the PostgreSQL tests
spa/xygnal/         Angular 22 SPA (standalone components, signals, Tailwind 4); spa/xygnal/README.md
catalog/            The bundled directory (directory.json) and its upstream notices
scripts/            compose-smoke.sh
test/e2e/           Playwright against the Compose stack, with @jagveer/platform's test-accounts in place of Accounts
docker/             backend and frontend Dockerfiles, nginx templates
charts/xygnal/      Helm chart (values.schema.json, ci/ values and template-assertions.sh)
deploy/product.json The features, limits and meters that a plan catalog may use for Xygnal
cloudbuild/         ci.yaml (every check under cb_check), images.txt (what is published), publish.yaml (sha-<7>
                    images), release.yaml (vX.Y.Z: images and chart)
docs/               User documentation, imported by the product site
```

A file that says it is a copy is never edited here: see "Shared code" below.

## Commands

```bash
./test.sh                                     # backend build, migration drift, tests; SPA lint, typecheck, tests, build
XYGNAL_TEST_POSTGRES="Host=localhost;Port=5432;Username=xygnal;Password=xygnal" dotnet test backend/Xygnal.slnx
backend/scripts/add-migration.sh <Name>       # after a model change; check-migrations.sh fails without one
docker compose -f compose.yaml -f test/e2e/compose.e2e.yaml up --build --wait    # after npm ci in spa/xygnal
scripts/compose-smoke.sh && (cd test/e2e && npm ci && npm test)                  # against it
charts/xygnal/ci/template-assertions.sh       # after any chart change, with helm lint of each ci/*-values.yaml
```

## Conventions

- **Shared code** is in the shared packages' repository: design, Angular and .NET packages, and the originals of the build
  scripts, lint rules and image digests that are copied here. Change it there. Its `CLAUDE.md` and `docs/standards.md` say what
  belongs there and how to upgrade. `python3 -I cloudbuild/packages.py` gets the packages this checkout locks, for an hour.
- Commands and queries are `sealed record`s with handler and validator in one file. Access checks are in the
  handler. What a person can cause is a `RuleException` or another shared `ProblemException`; the stable types are
  in `docs/api.md`.
- An endpoint is closed to API keys and assistants unless it says `AllowKeys("<permission>")`.
- Settings are typed options validated at startup. A new setting needs a default that keeps startup
  working, an entry in `docs/configuration.md` (what every app has is in `shared-settings.md`), and Helm wiring (`values.yaml`, `values.schema.json`,
  templates) with a template assertion. Connected delivery is off by default. `Features:research` defaults to true, but research
  requires `Ai:Provider` set to `gemini` or `vertex` and verified limits (`Ai:ProviderLimitsVerified`).
- Source text, imported evidence and anything a tool returns is untrusted data. MCP tool descriptions say
  so; never render it as HTML.
- MCP tools (`Xygnal.Api/Mcp/`) check their permission (`read`, `triage`, `drafts`, `outcomes`) through
  `Execute`, carry a `Title` and annotations, and send the same operations as the HTTP routes. A new tool or
  permission needs a review: connector grants and API keys must never approve sends, read contacts or
  manage credentials.
- Docs: each page in `docs/` starts with front matter (`title` and a quoted `description`, nothing else) and
  has no `# Title` of its own; links between pages are relative; no raw HTML. Keep hosted names (company,
  domains, private repositories) out of this repository, except in the README's links to the running app,
  TRADEMARKS.md, NOTICE and `Links:Source`. Call the control plane "Accounts".
- Releases are tags `vX.Y.Z` on `main`, created through the build project's tag-release trigger; the tag
  needs a `## X.Y.Z` section in CHANGELOG.md and a green CI build of the same commit.
- Don't commit `.env` or secrets; keep development settings to local defaults.
