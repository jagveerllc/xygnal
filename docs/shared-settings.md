---
title: Shared settings
description: "The settings that every app has: Accounts, the instance's name and look, links and menus, reports, optional Google Analytics, proxies and limits."
---

Every app in the family reads these the same way. The app's own settings are on its [Configuration](configuration.md) page.

A setting is an environment variable with `__` in place of `:`, such as `Accounts__Url`. With Helm, use the Helm column
where present. A list takes a number per entry, such as `ForwardedHeaders__KnownNetworks__0`. The server checks settings
at startup. The API and the worker share most settings. Configure [Google Analytics](#google-analytics) on the API alone.

Accounts can write most of them for you, for all your apps together: see
[One file for the whole installation](#one-file-for-the-whole-installation).

## Accounts

Every deployment signs people in with Accounts and asks it about workspaces, plans and usage. In Accounts, the app is an
entry of the catalog, the browser is the public client `<instance>`, and the server is the client `<instance>-service`.

| Setting | Default | Helm | Meaning |
| --- | --- | --- | --- |
| `App:PublicUrl` | required | `config.publicUrl` | Where people open the app, without a path: `https://app.example.org` |
| `Accounts:Url` | required | `config.accounts.url` | The account center, as people open it: `https://account.example.org` |
| `Accounts:ApiUrl` | required | `config.accounts.apiUrl` | Accounts' service API, as the server reaches it: `http://accounts-api:8080`. It isn't public |
| `Accounts:Issuer` | required | `config.accounts.issuer` | Who signs people in, as their browsers reach it: `https://login.example.org/realms/example` |
| `Accounts:MetadataAddress` | from the issuer | `config.accounts.metadataAddress` | Where the server reads the issuer's metadata when it can't use the issuer's own address |
| `Accounts:ClientSecret` | required | Secret key `accounts-client-secret` | The secret of `<instance>-service` |

`Accounts:Url` and `Accounts:Issuer` need `https`, except on `localhost`.

### Prepare Accounts

Accounts has to know the app before it can start. [One file](#one-file-for-the-whole-installation) sets up all of this, for every app
at once. Without it, with `xygnal` as the instance's ID:

1. Add `xygnal` to the catalog of Accounts, with what each plan includes.
2. Register the public client `xygnal` at the identity provider, for the browser: authorization code with PKCE (S256), the redirect
   address `https://xygnal.example.com/auth/callback`, the sign-out address `https://xygnal.example.com/` and the web origin
   `https://xygnal.example.com`. Its access tokens are JWTs with `xygnal` in `aud` and `azp`, and have the `workspaces` claim. Give it
   refresh tokens, or people have to sign in again whenever the access token ends.
3. Create the service client `xygnal-service` for the server, with client credentials and `accounts-api` in the `aud` of its tokens. It
   needs no roles. Its secret is `Accounts:ClientSecret`.
4. To let people connect assistants, [turn connections on](connect.md#turn-it-on-for-an-installation).

People are known by their ID at `Accounts:Issuer`, so keep that issuer for good.

## The instance

An instance is one deployment of an app. All of this is optional.

| Setting | Default | Helm | Meaning |
| --- | --- | --- | --- |
| `Instance:Id` | the product's name | `config.instance.id` | Its name in Accounts, for a second deployment of the same app: up to 32 lowercase letters, digits and `-`. Don't change it later |
| `Instance:Name` | the product's name | `config.instance.name` | What people read |
| `Instance:Description` | none | `config.instance.description` | One sentence for the sign-in page and link previews |
| `Instance:DefaultLocale`, `SupportedLocales` | the browser's | `config.instance.defaultLocale`, `supportedLocales` | Languages such as `de` or `pt-BR`. They also set how dates and numbers look |
| `Instance:TimeZone` | the browser's | `config.instance.timeZone` | Such as `Europe/Berlin` |
| `Branding:Logo`, `Favicon`, `SocialImage` | the product's | `config.branding.*` | Paths on the app's own address, such as `/brand/logo.svg` |
| `Branding:AccentColor` | the product's | `config.branding.accentColor` | Such as `#0a7d5c`. Text in it is darkened or lightened until it is readable |
| `Branding:Theme` | `dark` | `config.branding.theme` | `dark`, `light` or `system` |
| `Branding:AllowUserTheme` | `true` | `config.branding.allowUserTheme` | Let people choose for themselves |
| `Branding:FontFamily` | the product's | `config.branding.fontFamily` | `system`, `sans`, `serif` or `mono` |
| `Branding:Tagline` | the product's | `config.branding.tagline` | The line on the sign-in page |

### Your own logo and icon

The logo, the icon and the picture for link previews are files that the web app serves. Put them into a ConfigMap (up to 1 MiB in
all) and mount it into the web app, where the folder `brand` becomes `/brand/`:

```sh
kubectl -n xygnal create configmap xygnal-brand \
  --from-file=logo.svg --from-file=icon.png --from-file=social.png
```

```yaml
config:
  branding:
    logo: /brand/logo.svg
    favicon: /brand/icon.png
    socialImage: /brand/social.png
frontend:
  extraVolumes:
    - name: brand
      configMap: { name: xygnal-brand }
  extraVolumeMounts:
    - name: brand
      mountPath: /usr/share/nginx/html/brand
      readOnly: true
```

The icon is also what people get on their phone's home screen, so make it an SVG, or a PNG of 512 by 512 pixels. With Compose, mount
a folder at the same path.

## Links and menus

| Setting | Default | Helm | Meaning |
| --- | --- | --- | --- |
| `Links:documentation`, `support`, `terms`, `privacy`, `about`, `contact`, `home`, `communityGuidelines` | none | `config.links.*` | Links in the footer. An `https` address, a path of the app, or `mailto:` for support. One that isn't set isn't shown |
| `Links:source` | this project's repository, at the running version | `config.links.source` | Where people get the source code of what you run. If you changed the code, set it to where yours is, because the license asks for it. `{ref}` in a link becomes the tag of the running release, such as `v1.2.0`, the commit of a build between releases, or `main` for a build without a version. `none` shows no link |
| `Navigation:LandingPage` | the app's first page | `config.navigation.landingPage` | The page that opens first |
| `Navigation:Order`, `Navigation:Hidden` | the app's order, none | `config.navigation.order`, `hidden` | Pages of the menu by the last part of their address, which the app's Configuration page lists. Hiding one doesn't turn it off |
| `Navigation:CustomLinks` | none | `config.navigation.customLinks` | Up to 32 more footer links, each with `Label` and `Url` |
| `Navigation:ShowWorkspaceSwitcher`, `ShowPoweredBy` | `true` | `config.navigation.*` | |

Links to the account center aren't settings: they come from `Accounts:Url`.

## Reports

People report bugs, and what others published. **Accounts takes these reports by default**, and nothing has to be set for it here.
An installation that also runs [Administration](https://github.com/jagveerllc/administration), a separate service for operators, can have them
answered in its Support site instead, where people follow their case. Each app is switched on its own:

| Setting | Default | Meaning |
| --- | --- | --- |
| `AdministrationSupport:Enabled` | `false` | Sends this app's reports to Support, and hides or shows what is decided there. While Support doesn't answer, people are asked to try again: a report never goes to Accounts instead |
| `AdministrationSupport:Origin` | required | Support's private address for the apps, without a path: `https://administration.internal.example.org` |
| `AdministrationSupport:ServiceKey` | required | The key of this app's queue: 32 to 64 random bytes in Base64 on one line, such as from `openssl rand -base64 32`. Every app has a key of its own |
| `AdministrationSupport:ItemKinds` | none | What Support decides about, one entry for each kind that the app's [self-hosting guide](self-hosting.md#reports) names. Without any, Support gets bug reports only |
| `AdministrationSupport:SendCopies` | `false` | Also sends the reported text, its address and its pictures, and with a bug the page, the browser, its log and the picture. Without it reviewers get the title and ID of an item, and only the text of a bug report. Say in your privacy policy that reports have a copy |
| `AdministrationSupport:AllowPrivateHttp` | `false` | Also accepts an `http` address. Only for a cluster whose network policies let nobody but the apps reach it |

The API and the worker both need them. With Helm they go into `extraEnv`, with the key from a Secret:

```yaml
backend:
  extraEnv: &reports
    - { name: AdministrationSupport__Enabled, value: "true" }
    - { name: AdministrationSupport__Origin, value: "https://administration.internal.example.org" }
    - name: AdministrationSupport__ServiceKey
      valueFrom: { secretKeyRef: { name: xygnal-support, key: service-key } }
    # and AdministrationSupport__ItemKinds__0 and so on, for an app that has kinds
worker: # only in an app whose chart has one
  extraEnv: *reports
```

To switch an app over:

1. In Administration, give Support a queue whose ID is this app's `Instance:Id`, with the same key and the same kinds.
2. If Accounts has reports or decisions about this app, close or move them first, as
   [Accounts' guide](https://github.com/jagveerllc/accounts/blob/main/docs/administration.md#retire-local-moderation-and-bug-reports) says.
   What was hidden stays hidden, and from now on only Support can show it again.
3. Set the settings and restart the API and the worker together.
4. Report a bug and, where the app has kinds, a test item. Both arrive in the queue. Restrict the item there: a few seconds later
   nobody but its author can open it. Lift the restriction, and it is back.

Reports about a person, a Team or an agent always go to Accounts, which can pass them on to Support
[itself](https://github.com/jagveerllc/accounts/blob/main/docs/administration.md#profile-support-and-visibility). Keep `/internal/` out of your public
routes: Support asks the app there about an item that a reviewer adds to a case.

## Google Analytics

**Off by default.** Leave all four settings unset to send nothing to Google Analytics. Usage limits and billing
work independently. To count events, you need your own Google Analytics 4 (GA4) web stream and a website that
asks each visitor for consent. The app never loads Google's tag.

The [self-hosting guide](self-hosting.md#google-analytics) lists this app's events. You can choose the stream for each installation.
Changing the event list or using another provider requires a code change. Describe the events and how to withdraw
consent in your privacy notice before switching them on.

### Configure the app API

Use HTTPS for both hosts. For example, serve the website at `https://example.com` and set `App:PublicUrl`
(`config.publicUrl` in Helm) to `https://app.example.com`. The app must be on a subdomain of the website. The default HTTP setup on localhost
cannot use this integration.

| Setting | Default | Environment variable | What to supply |
| --- | --- | --- | --- |
| `Analytics:Enabled` | `false` | `Analytics__Enabled` | `true` to count eligible actions |
| `Analytics:Website` | unset | `Analytics__Website` | Exact website origin without a path or trailing slash |
| `Analytics:MeasurementId` | unset | `Analytics__MeasurementId` | Web stream measurement ID, such as `G-ABC1234567` |
| `Analytics:ApiSecret` | unset | `Analytics__ApiSecret` | Measurement Protocol API secret created under that same web stream in GA4 Admin |

Keep the secret in the API's runtime environment. Never put it in browser code, a public configuration file or Git.
The API needs outbound HTTPS access to `www.google-analytics.com`. Keep request URLs out of proxy logs because
the Measurement Protocol sends the secret in the query string.

**Helm.** Create a Kubernetes Secret in the app's namespace. This example reads its `api-secret` key from
`app-ga4`. Replace the sample origin and stream ID, and merge these entries with any existing `backend.extraEnv` list.

```yaml
backend:
  extraEnv:
    - name: Analytics__Enabled
      value: "true"
    - name: Analytics__Website
      value: "https://example.com"
    - name: Analytics__MeasurementId
      value: "G-ABC1234567"
    - name: Analytics__ApiSecret
      valueFrom:
        secretKeyRef:
          name: app-ga4
          key: api-secret
```

**Docker Compose.** Put the four environment variables in a private file outside the checkout.
Add it to the `backend` service's `env_file` list. Keep it separate from any `.env` shared with workers.
The service's `environment` entries take precedence over `env_file`. Set `App__PublicUrl` in
`environment` if the service would otherwise use an HTTP address. Check the merged configuration with
`docker compose config --quiet`. Omitting `--quiet` can print the secret.

If you [generate the installation with Accounts](#one-file-for-the-whole-installation), use a Compose override
for the generated `<release>-api` service or an additional Helm values file. The installer rejects `config.analytics`.

### Connect the website

Provide a choice at `/?privacy=analytics` on your website. The app adds **Analytics preferences** to its footer
when measurement is configured. Your website implements this page, asks before loading GA4 and lets people decline
or withdraw. Keep cookies on their own hosts.

After acceptance, read `client_id` and `session_id` from your website's Google tag. The client ID consists of two
numbers separated by a dot. Use positive integer Unix timestamps in seconds for both expiries. The choice can last
up to 180 days and the visit up to 30 minutes. The example allows a minute for clock differences on the visit.

Call `sendChoice({ choiceUntil, clientId, sessionId })` from the website for each visit with valid consent.
Keep the original choice expiry when sending a new visit. Replace the example stream ID and app origin.
Send requests in order and await each response so a late acceptance cannot undo a withdrawal.

```js
async function sendChoice(grant) {
  const body = new URLSearchParams()
  if (grant) {
    const { choiceUntil, clientId, sessionId } = grant
    const visitUntil = Math.min(choiceUntil, Math.floor(Date.now() / 1000) + 29 * 60)
    body.set('consent', `v1.yes.${choiceUntil}`)
    body.set('context', `v1.G-ABC1234567.${clientId}.${sessionId}.${visitUntil}`)
  }
  const response = await fetch('https://app.example.com/api/measurement/consent', {
    method: 'POST', mode: 'cors', credentials: 'include', body,
    redirect: 'error', referrerPolicy: 'no-referrer'
  })
  if (response.status !== 204) throw new Error('The app did not receive the choice')
}
```

The app checks the stream ID and the exact website origin. If a proxy terminates TLS, make sure the API sees
the original HTTPS scheme and app host. Allow the app origin in the website's `connect-src` policy.
On withdrawal, stop the website's tag, clear its analytics cookies and call `sendChoice(null)`. This sends an
empty body to clear the app's cookies. Retry a failed withdrawal when the app is reachable. Without a new grant,
the app stops counting when the visit or choice expires, whichever comes first.

### Verify and turn off

1. In a fresh browser profile, check that the app has no `__Host-jv-ga` visit cookie before consent or after declining. A direct visit to
   the app cannot grant consent.
2. Accept on your website and check for a `204` response to the consent request. Sign in to the app in the same
   browser, complete a listed action and check GA4 Realtime. The API sends the event to Google. A `204` only
   confirms the app handled the choice.
3. Withdraw through **Analytics preferences** and check that the app clears its visit cookies and activation marker.
4. To stop collection for everyone, set `Analytics:Enabled` to `false` and redeploy. Leave `Analytics:Website`
   set so the website can still send withdrawals. Disable the website's tag separately.

The API rejects an invalid website origin at startup. When enabled, it also requires a valid stream ID. If enabled
without a well-formed secret, it logs a warning and counts nothing. Kubernetes cannot start a container if a required Secret or key is missing.
Restart the API after rotating the secret.

### What reaches Google

The API counts successful actions by signed-in people in the app's own browser pages. It ignores API keys,
assistants and requests with Do Not Track or Global Privacy Control enabled. It sends the event name, the
instance ID as `product`, pseudonymous client and session IDs and a fixed engagement time of 1 ms. Choose an
instance ID without personal information. Advertising use is denied. The payload excludes account and workspace
IDs, private URLs, titles and user content.

The first eligible action also sends `activation`. A host-only cookie remembers that until the choice expires
or is withdrawn. This counts activity in a browser and does not establish a new signup or a purchase.

## Features

`Features:<name>=false` turns a part of the app off for everyone (Helm: `config.features.<name>`). The app's
Configuration page lists its names. A name it doesn't know stops the start.

| Setting | Off |
| --- | --- |
| `Features:apiKeys` | No key works and none can be made. People can still see and revoke the ones they have |
| `Features:mcp` | `/mcp` answers 404 |
| `Features:connectors` | Assistants connected in Accounts can't use `/mcp`. API keys still can |

`Features:push` is the other way round, in an app that has it: `true` lets people turn on notifications on their phone or computer.
They go through the service of the browser's maker (Apple, Google, Microsoft or Mozilla), encrypted, so say so in your privacy
policy.

## Database

One PostgreSQL database, version 16 or newer, for the API and the worker.

| Setting | Default | Helm | Meaning |
| --- | --- | --- | --- |
| `Database:Host`, `Port`, `Name`, `Username` | port `5432` | `externalDatabase.*`, or the bundled PostgreSQL's | Where it is |
| `Database:Password` | none | Secret key `database-password`, or `externalDatabase.existingSecret` with `passwordKey` | |
| `Database:SslMode` | `Prefer` | `externalDatabase.sslMode`, `Require` unless you change it | `Disable`, `Allow`, `Prefer`, `Require`, `VerifyCA` or `VerifyFull`. The bundled PostgreSQL has no TLS |
| `Database:MaxPoolSize` | `100` | `externalDatabase.maxPoolSize` | The most connections of one process. Set it low for a database with a tight limit |
| `Database:Migrate` | `startup` | `database.migrate` | `startup`: the API updates the database before it answers. `only`: a process updates it and ends. It needs no other settings. `skip`: never |
| `ConnectionStrings:Database` | none | | A whole Npgsql connection string, in place of the parts |

Without `secrets.existingSecret`, the chart makes up the bundled PostgreSQL's password and any other secret that is only the app's own. It
reads them back from the cluster at each upgrade. Tools that render a chart without the cluster (Argo CD, `helm template`) can't, so
there each secret would be new every time: set them, or use `secrets.existingSecret`.

## AI

For apps that ask an AI model. The Configuration page of an app says what it does with it. Without a provider, all of that is off.

| Setting | Default | Helm | Meaning |
| --- | --- | --- | --- |
| `Ai:Provider` | `none` | `config.ai.provider` | `gemini` (Google's Gemini API), `vertex` (Gemini on Google Cloud), `openai` (OpenAI, or any server that speaks its Chat Completions) or `anthropic` |
| `Ai:Model` | `gemini-3.5-flash-lite` with Google | `config.ai.model` | The model for everything where people don't choose one. Required for `openai` and `anthropic` |
| `Ai:ApiKey` | none | Secret key `ai-api-key` | Required for `gemini` and `anthropic`. `vertex` signs in as the server's own Google identity |
| `Ai:BaseUrl` | the provider's | `config.ai.baseUrl` | Required for `openai`: its address without `/chat/completions`. For `anthropic`, a gateway |
| `Ai:ProjectId` | none | `config.ai.projectId` | `vertex`: the Google Cloud project |
| `Ai:Location` | `global` | `config.ai.location` | `vertex`: a region, or `global`, the only place that has the newest models |
| `Ai:ThinkingLevel` | the model's | `config.ai.thinkingLevel` | `minimal`, `low`, `medium` or `high`: how much the model thinks before it answers. For Claude, `minimal` is `low`. Models before Gemini 3 refuse it, and so does Claude Haiku 4.5 |
| `Ai:Models` | none | `config.ai.models` | Up to 10 distinct model IDs including the default `Ai:Model`. IDs are case-insensitive. Each entry can set a name, thinking level and usage weights. Include the default ID to customize its settings |
| `Ai:Models:<n>:UsageMultiplier` | `1` | | How many `ai_tokens` a token counts as, above 0 and at most 1000. Accounts has the price of an `ai_token` |
| `Ai:Models:<n>:OutputMultiplier`, `CachedInputMultiplier` | `UsageMultiplier` | | The same for what the model writes, and for input that the provider had in its cache |

An app that exports telemetry has the time and the tokens of each question, never its text.

## Server

| Setting | Default | Helm | Meaning |
| --- | --- | --- | --- |
| `ForwardedHeaders:KnownNetworks` | this computer | `config.forwardedHeaders.knownNetworks` | Addresses or ranges of the proxies in front, which may say who the client is and that it used `https`. They must pass on `Host` unchanged |
| `ForwardedHeaders:ForwardLimit` | `1` | `config.forwardedHeaders.forwardLimit` | How many proxies are in front |
| `Outbound:AllowedHosts` | none | `config.outbound.allowedHosts` | For apps that fetch other sites: hosts in your own network that people may use as a source or address, without a port. Otherwise the app reaches only the public internet |
| `App:SigningSecret` | required except in Ayrport | Secret key `signing-secret` | Use a random string of at least 32 characters, the same on all servers. Keep the previous secret during rotation so signed links and connections keep working |
| `App:PreviousSigningSecrets` | none | Secret keys `previous-signing-secret-0` to `-2` | The secrets from before, so that a change breaks nothing. They only check and read |
| `RateLimits:Address` | `600` | `config.rateLimits.address` | Requests a minute from one address with a key or an assistant's token |
| `RateLimits:Agent` | `60` | `config.rateLimits.agent` | Requests a minute by one key or assistant. All of a person's together may do twice as many |
| `RateLimits:Sensitive` | `20` | `config.rateLimits.sensitive` | Requests a minute by one person for things people rarely do, such as making a key |
| `RateLimits:VisitorDownloadsMb` | no limit | `config.rateLimits.visitorDownloadsMb` | For apps that keep files: how many MiB one visitor may download at once from a workspace whose plan has no download limit. As much again comes back over 15 days. 512 to 52428 |
| `Commerce:Resources:<part>` | none | `config.commerce.resources` | Sells a part of the app on its own: the name of the resource in Accounts' marketplace |

Each server counts the limits on its own. The `Operator:Unlimited` grant in Accounts removes the app's hourly
or daily AI limits for workspaces the designated operator created and still owns. It leaves the limits in
this table in place. Turning off billing alone does not remove the app's AI limits.

## One file for the whole installation

Accounts has a script that writes the configuration of itself, its sign-in and every app from one JSON file: the addresses, who may
have an account, whether you sell plans, and an entry for each app with its ID, name, look, menu and features. One installation can
have several apps, and several instances of the same app, that share people, sign-in and plans.
Start in an Accounts checkout and keep your installation file outside it.

```sh
mkdir -p ../operator
test -e ../operator/installation.json || cp deploy/installation.example.json ../operator/installation.json
```

Edit `../operator/installation.json` for your installation. Check it and render into a new directory.

```sh
node scripts/installation.mjs check ../operator/installation.json
node scripts/installation.mjs render ../operator/installation.json ../operator/release-1
```

The result has the Helm values and a Compose file for everything, the plans with their limits (`catalog.json`), and lists of the
databases and secrets that you create yourself. Accounts' guide on self-hosting has every field.

- You still build the images as the app's [self-hosting guide](self-hosting.md) says.
- What the file has no field for, such as `frontend.extraVolumes` or the AI provider, goes into a values file of your own, which you
  give Helm as well.
- The links in this file are `https` addresses. A `mailto:` address for support goes into your own values file too.
