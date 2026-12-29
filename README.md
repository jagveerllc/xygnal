# Xygnal

[![License: AGPL-3.0-only](https://img.shields.io/badge/license-AGPL--3.0--only-blue.svg)](LICENSE)

Xygnal helps builders **find the people who need what they built**, and decide where to reach them. It keeps the evidence, the next
step and the result together, so you can see what was worth your time.

**[Open Xygnal](https://app.xygnal.ai) · [Website](https://xygnal.ai) · [Getting started](docs/getting-started.md) · [Run it yourself](#run-it-on-your-computer)**

![Xygnal's Explore page: a list of conferences and newsletters that match a product, and beside it why one of them appeared.](.github/screenshot.webp)

## What it does

- **Finds** communities, events, launch sites, newsletters and conversations that fit your product: from a starter directory,
  feeds, imports and optional web research ([discovery](docs/discovery.md)).
- **Shows why**: each match has its evidence and a link to the original.
- **Plans the next step**, with drafts by AI if you want them. Nothing is sent before a person approves that exact message
  ([actions](docs/delivery.md)).
- **Compares** campaigns by results, events and what they cost in time and money ([measurement](docs/measurement.md)).
- **Connects** to your own tools with an [HTTP API](docs/api.md) and an MCP server for assistants ([connect](docs/connect.md)).

## How it fits together

```mermaid
flowchart LR
  people([People]) --> web[Web app<br>Angular]
  tools([Assistants, scripts]) -- MCP, HTTP --> api
  web --> api[API and worker<br>.NET]
  sources([Directory, feeds, imports]) --> api
  api -. "optional, after approval" .-> send([Your connected accounts])
  api -. optional .-> ai([AI model])
  api --> db[(PostgreSQL)]
  api --> accounts[Accounts<br>sign-in, teams, plans]
```

## Run it on your computer

You need Docker with Compose v2, Make and Node.js 22.22.3+ (22.x) or 24.15+ (24.x). Xygnal runs next to
[Accounts](https://github.com/jagveerllc/accounts), which signs people in and keeps their teams and plans, so its
repository starts both:

```bash
git clone https://github.com/jagveerllc/accounts.git
git clone https://github.com/jagveerllc/xygnal.git
make -C accounts/dev up APPS=xygnal    # builds everything from source, so the first time takes a while
make -C accounts/dev seed           # people, a team and plans
```

Open <http://localhost:17670> and sign in as `alice@example.com` with the password `dev-password-alice`.
Choose **Try sample products** on the first screen, open **Today** and look at the evidence for one suggestion. Web research and
sending are off in this setup.

`make -C accounts/dev down` stops it and keeps the data.

## Read on

- [All guides](docs/README.md), and [what to check before you contact people](docs/privacy.md).
- [Self-hosting](docs/self-hosting.md) with Docker Compose or Helm, and [every setting](docs/configuration.md).
- [Google Analytics](docs/self-hosting.md#google-analytics) is off by default on self-hosted installations.
- [Changelog](CHANGELOG.md): what changed in each release. [Upgrades](docs/self-hosting.md#backups-and-upgrades) says how to take one.
- [Contributing](CONTRIBUTING.md): the development setup, the tests and how to send a change.
- [Security](SECURITY.md): how to report a vulnerability in private. Fixes go into the latest release.

## License

Xygnal is free software under the [GNU Affero General Public License, version 3 only](LICENSE) ([NOTICE](NOTICE)). You may run
it, change it and charge for it. If people use your changed version over a network, offer them its source code: the
**Source code** link in the footer is there for that ([setting](docs/shared-settings.md)). The parts it shares with other apps
are in [packages](https://github.com/jagveerllc/packages), under the same license. [The catalog](catalog/)
names the sources of its entries and their licenses.

The name and the logo aren't covered by the license. [TRADEMARKS.md](TRADEMARKS.md) says how you may use them.
