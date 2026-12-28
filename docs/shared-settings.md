---
title: Shared settings
description: "The settings that every app has: Accounts, the instance's name and look, its links and menus, proxies and limits."
---

Every app in the family reads these the same way. The app's own settings are on its [Configuration](configuration.md) page.

A setting is an environment variable with `__` in place of `:`, such as `Accounts__Url`. With Helm, use the value in the
third column. A list takes a number per entry: `ForwardedHeaders__KnownNetworks__0`. The server checks everything when it
starts, and stops with a message that names the setting when something is wrong. The API and the worker need the same
settings.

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

## Google Analytics

The app sends nothing to Google Analytics unless you set this up, and it never loads a script of Google's. It is for an
installation with a website of its own that asks people whether they accept Google Analytics 4 there. The app then counts a
few actions of people who said yes. Its own usage counters and limits have nothing to do with it.

| Setting | Default | Helm | Meaning |
| --- | --- | --- | --- |
| `Analytics:Enabled` | `false` | `backend.extraEnv` | Count actions |
| `Analytics:Website` | none | `backend.extraEnv` | Where people choose, such as `https://example.com`. The app has to be on a subdomain of it, with https. Leave it set after you turn this off, so that people can still take their choice back |
| `Analytics:MeasurementId` | none | `backend.extraEnv` | The website's web stream, `G-...` |
| `Analytics:ApiSecret` | none | `backend.extraEnv`, from a Secret | A Measurement Protocol secret of that stream. Without it the app starts, says so in its log and counts nothing |

What the website does:

- It shows its choice at `/?privacy=analytics`. The app's footer links there as **Analytics preferences**.
- It passes a yes on with a form `POST` to the app's `/api/measurement/consent`, with cookies:
  `consent=v1.yes.<until>` for up to 180 days, and `context=v1.<stream>.<client>.<session>.<until>` for up to 30 minutes. `client` is Google's two
  numbers with a dot between them, and times are Unix seconds. An empty `POST` takes the choice back.

The app takes that only from the website's exact address. It keeps the visit for at most 30 minutes, in cookies that no
other host gets. It counts an action when it succeeds for a signed-in person in the browser. API keys and assistants don't
count, and neither do people whose browser sends Do Not Track or Global Privacy Control. Google gets the name of the action, the name of the
app and the numbers of the visit, with its use for advertising refused. It gets no person, workspace, address, title or text. The first
action after a choice is also sent as `activation`, and a cookie remembers that until the choice ends.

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
| `App:SigningSecret` | required in these apps | Secret key `signing-secret` | For apps that sign links or keep tokens of other services: a random text of 32 characters or more, the same for all servers. When it changes, links stop working and those services have to be connected again |
| `App:PreviousSigningSecrets` | none | Secret keys `previous-signing-secret-0` to `-2` | The secrets from before, so that a change breaks nothing. They only check and read |
| `RateLimits:Address` | `600` | `config.rateLimits.address` | Requests a minute from one address with a key or an assistant's token |
| `RateLimits:Agent` | `60` | `config.rateLimits.agent` | Requests a minute by one key or assistant. All of a person's together may do twice as many |
| `RateLimits:Sensitive` | `20` | `config.rateLimits.sensitive` | Requests a minute by one person for things people rarely do, such as making a key |
| `RateLimits:VisitorDownloadsMb` | no limit | `config.rateLimits.visitorDownloadsMb` | For apps that keep files: how many MiB one visitor may download at once from a workspace whose plan has no download limit. As much again comes back over 15 days. 512 to 52428 |
| `Commerce:Resources:<part>` | none | `config.commerce.resources` | Sells a part of the app on its own: the name of the resource in Accounts' marketplace |

Each server counts the limits on its own. An app's own caps on AI in an hour or a day don't stop the workspaces of the people whom
Accounts names in `Operator:Unlimited`: those who run the installation. The limits in this table do.

## One file for the whole installation

Accounts has a script that writes the configuration of itself, its sign-in and every app from one JSON file: the addresses, who may
have an account, whether you sell plans, and an entry for each app with its ID, name, look, menu and features. One installation can
have several apps, and several instances of the same app, that share people, sign-in and plans. In a checkout of Accounts:

```sh
cp deploy/installation.example.json ../operator/installation.json    # edit it
node scripts/installation.mjs check ../operator/installation.json
node scripts/installation.mjs render ../operator/installation.json ../operator/release-1
```

The result has the Helm values and a Compose file for everything, the plans with their limits (`catalog.json`), and lists of the
databases and secrets that you create yourself. Accounts' guide on self-hosting has every field.

- You still build the images as the app's [self-hosting guide](self-hosting.md) says.
- What the file has no field for, such as `frontend.extraVolumes` or the AI provider, goes into a values file of your own, which you
  give Helm as well.
- The links in this file are `https` addresses. A `mailto:` address for support goes into your own values file too.
