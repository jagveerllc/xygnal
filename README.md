# Xygnal

Xygnal helps builders find people who need their product and decide where to reach them. Bring evidence from
directories, feeds, imports and first-party feedback into one workspace. Check the source, assign the next step and
compare the results with the time and money spent.

- **Find**: a starter directory of communities, events and places to launch, feeds, pages, imports and optional web research, ranked
  against what your product does.
- **Decide**: every match shows its evidence and a link to the original.
- **Act**: plan it yourself, or send through a connected account after a person approves the exact message.
- **Learn**: campaigns compare results, signed events and costs.
- **Connect**: an HTTP API and an MCP server for assistants, with permissions for each workspace.

## Try it

[CONTRIBUTING.md](CONTRIBUTING.md#development-setup) starts Xygnal on your computer with a stand-in for Accounts. Choose
**Try sample products** on the first screen, open **Today** and review the evidence for one suggestion.

## Run it

Xygnal needs PostgreSQL and a running Accounts installation, which signs people in and keeps their workspaces, plans
and usage. [Self-hosting](docs/self-hosting.md) covers Docker Compose and Helm, and
[Configuration](docs/configuration.md) every setting. There are no public images yet.

## Learn more

The [documentation index](docs/README.md) lists every guide, and the [changelog](CHANGELOG.md) what changed in each
release.

## License

[AGPL-3.0-only](LICENSE). See [NOTICE](NOTICE) and [the catalog](catalog/) for upstream notices.
