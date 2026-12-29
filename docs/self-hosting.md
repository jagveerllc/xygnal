---
title: Self-hosting
description: "Run Xygnal with Docker Compose or Helm next to Accounts: sign-in, secrets, migrations, monitoring, backups and upgrades."
---

Xygnal is a web app (nginx), an API, a worker and one PostgreSQL database. It needs a
running Accounts installation, which signs people in and keeps their workspaces, plans and
usage.

## Prepare Accounts

Accounts can set this up from [one file](shared-settings.md#one-file-for-the-whole-installation) that describes the whole
installation. It also writes the Helm values below, or a Compose file for a single server. Without that file, add Xygnal to its
catalog and create the clients `xygnal` and `xygnal-service`, [as for every app](shared-settings.md#prepare-accounts).

A second Xygnal next to the same Accounts has a name of its own in `Instance:Id`, which takes the place of `xygnal` in
both client names.

## Docker Compose

Use Docker Compose 2.24.0 or later for the optional environment file. Set the Accounts addresses,
`ACCOUNTS_CLIENT_SECRET`, `APP_SIGNING_SECRET` and a private `POSTGRES_PASSWORD` before the first start.

```sh
test -e .env || cp .env.example .env
```

Edit `.env` before starting the stack.
On an existing installation, keep the current credentials when adding new settings.

```sh
docker compose up --build
```

Open `http://localhost:8080`. The stack holds PostgreSQL, the backend (API and worker in
one process) and the web app, and listens on this computer only. `docker compose down`
stops it and keeps its data.

## Helm

Use Kubernetes 1.27 or later. Build both images from the repository root and push them to a registry your
cluster can read. The Dockerfiles restore the shared packages during the build. Set `REGISTRY` to your
registry host and sign in with Docker first.

```sh
(
  set -e
  : "${REGISTRY:?Set your registry host}"
  TAG=$(git rev-parse --short HEAD)
  for part in backend frontend; do
    image="$REGISTRY/team/images/xygnal-$part:$TAG"
    docker build -f "docker/$part.Dockerfile" -t "$image" .
    docker push "$image"
  done
  printf 'Image tag: %s\n' "$TAG"
)
```

Save the example as `my-values.yaml`. Replace the hostnames, set `image.tag` to the printed tag and
configure TLS for your public host. Create the `xygnal` namespace and the `xygnal-secrets` Secret
described below before installing the chart. The migration Job needs it before the API starts.

```yaml
global:
  imageRegistry: registry.example.com
image:
  repositoryPrefix: team/images
  tag: "X.Y.Z"
config:
  publicUrl: https://xygnal.example.com
  accounts:
    url: https://account.example.com
    apiUrl: http://accounts-api.accounts.svc:8080
    issuer: https://login.example.com/realms/example
secrets:
  existingSecret: xygnal-secrets
postgresql:
  enabled: false
externalDatabase:
  host: postgres.example.internal
  sslMode: Require
ingress:
  enabled: true
  hosts: [xygnal.example.com]
```

```sh
helm install xygnal ./charts/xygnal --namespace xygnal --wait --values my-values.yaml
```

The Secret `xygnal-secrets` has the keys `database-password`, `accounts-client-secret` and
[`signing-secret`](#the-signing-secret). `charts/xygnal/values.yaml` explains every value. [Shared settings](shared-settings.md) and [Configuration](configuration.md) explain the settings behind them.

## The signing secret

One random text, `App:SigningSecret`, signs links and encrypts connected accounts, event keys and approvals. Make it
with `openssl rand -hex 32`, give the API and worker the same one, and keep it with your backups. Without it, connected
accounts, feedback sources and event keys have to be set up again.

To replace it, move the one from before to `App:PreviousSigningSecrets`: with Helm `secrets.previousSigningSecrets`, or the
key `previous-signing-secret-0` of your own Secret. It still opens what it protected, so keep it until every connected account, feedback source and event
key has been replaced. If it leaked, replace those right away, because someone who also has the database can read them.

## Migrations

With an external database the chart applies migrations in a Job before each install and
upgrade. The Job gets only the database settings, and runs as a service account of its own that
has no annotations: `database.migrationJob.serviceAccount.name`, by default `xygnal-migrate` for a release named `xygnal`.
With the bundled PostgreSQL and in Compose, the API migrates when it starts.

## Proxies and rolling updates

- List your ingress or load balancer in `ForwardedHeaders:KnownNetworks`, and let it keep
  the `Host` header. Rate limits use the client's address.
- Allow request bodies of 12 MB for imports and images. ingress-nginx allows 1 MB unless you set
  `nginx.ingress.kubernetes.io/proxy-body-size: 12m`.
- Allow responses at least 180 seconds. A research question or a draft can take almost three minutes and
  finishes on the server even when the browser is cut off.
- A stopping pod keeps answering for `shutdownDelaySeconds` (60) while the load balancer
  stops sending it requests, and a new pod must be ready for `minReadySeconds` (30) before
  an old one stops. Raise both if your load balancer needs longer. The wait needs
  Kubernetes 1.30 or later.

## Operator cutover

Upgrade the API, worker and browser together. Two more variables, set on the backend and the worker, are off by default:

- `AdministrationSupport__SendCopies=true` sends reviewers a copy of what was reported, and the picture, browser logs and
  page of a bug report. Without it they get the title and ID of an item, and only the text of a bug report.
- `AdministrationSupport__AllowPrivateHttp=true` accepts an `http` origin. Use it only inside a cluster whose network
  policy admits nobody but the apps.

Accounts handles bug reports by default. To route them to Administration, first create a private Support
queue with this installation's instance ID and **no item kinds**. Test the operator response path and keep
an independent support contact available. Pause intake and drain the old mailbox before switching.

Set `AdministrationSupport__Enabled=true` and `AdministrationSupport__Origin` on both backend and worker.
Use a private origin without a trailing slash. Set `AdministrationSupport__ServiceKey` from a dedicated
Secret containing 32–64 random bytes in single-line Base64. Leave `AdministrationSupport__ItemKinds` unset.
For Helm, merge these environment variables into each workload's `extraEnv` by name. Keep credentials out of
frontend configuration. Send a synthetic bug, check what reaches the queue
and confirm that retrying a failed submission creates one case. An outage must never send it to both systems.

## Google Analytics

Google Analytics 4 (GA4) is **off by default**. To count the actions below, use your own web stream and
[configure the API and website consent flow](shared-settings.md#google-analytics). The API counts successful actions by
signed-in visitors who opted in. The first eligible action also sends `activation`.

[Campaign results and signed events](measurement.md) work independently of GA4. Contact details and
campaign content stay out of these events.

| Event | When Xygnal counts it |
| --- | --- |
| `contact_created` | Someone adds a contact |
| `campaign_created` | Someone creates a campaign |
| `opportunity_updated` | Someone reviews an opportunity |

## Monitoring

- `/health/live` says that the process runs, `/health/ready` that it reaches a migrated
  database. The worker answers only these. Neither is routed publicly.
- The log has one JSON object on each line. Alert on the `severity` `ERROR`: work that fails is tried again as a `WARNING`, and
  becomes an error after ten minutes.
- Alert on failed or late imports, and on queued or uncertain sends.
- Keep request bodies, query strings, contact details, media links, unsubscribe links and
  the addresses under `/api/calendar/` out of proxy logs, traces and error reports.
- To stop all sending, set `Delivery:Enabled` to `false` on the API and worker.

## Backups and upgrades

Back up PostgreSQL and the signing secret together, and try a restore
on a separate instance with its worker stopped and no outgoing traffic. After a restore,
check that later opt-outs, revoked keys and deleted accounts are applied again before you
start the worker.

Read the release notes and back up before an upgrade. Migrations only go forward, so an
older image may not work with a newer database. Never send an action again whose delivery
was interrupted: check the provider first ([delivery](delivery.md)).

## External profile images

Images load from the app itself, local data and browser blobs by default. If your identity provider
serves profile pictures elsewhere, set the frontend environment variable `CSP_IMG_SRC` to the exact
HTTPS origins you trust, separated by spaces. For example, set it to `https://images.example.org` for
that host alone. In Helm, list them in `frontend.csp.imgSrc`. Leave it empty if you only use local images.
