# Changelog

What changed in each release, for the people who use Xygnal, for assistants and for self-hosters. A release's
section here is its release notes.

## 0.24.4 (2027-01-02)

- Text fields and lists have an edge that is easy to see on both themes, with at least 3:1 against what is around them (WCAG 1.4.11).
- The web app serves the licenses of its npm dependencies at `/3rdpartylicenses.txt`. Whoever passes on its image passes them on too.
- The shared packages are 0.1.11.

## 0.24.3 (2026-12-30)

- An AI draft that arrives after you started writing is shown as a suggestion, and your own text stays until you choose. Product details read
  from a website no longer replace what you changed meanwhile.
- A send that two workers pick up at the same moment is no longer reported as uncertain.
- A source that is edited while it is being read is read again with its new settings. The outdated result is dropped, and it doesn't count as a
  failure of the source.
- The shared packages are 0.1.10.

## 0.24.2 (2026-12-30)

- The account menu has one link to Accounts, **Account**. Billing and usage are in the menu of the page it opens.
- What offers a larger plan leads to the page in Accounts where plans are compared. This needs Accounts 0.43.0: update it first.
- The shared packages are 0.1.9.

## 0.24.1 (2026-12-29)

- The footer ends with Terms, Privacy, Support and Preferences, in that order. Preferences was "Analytics preferences".
- The shared packages are 0.1.8.

## 0.24.0 (2026-12-29)

- Use the shared 0.1.7 backend, worker and browser packages together. The
  [optional Support integration](docs/self-hosting.md#reports) for bug reports is off by default.

## 0.23.0 (2026-12-29)

- **An installation with a website of its own can count a few actions with Google Analytics**, for people who accepted it there. It is off
  by default, and then nothing goes to Google. The actions are a new contact, a new campaign and a reviewed opportunity. The app never loads
  a script of Google's, and API keys and assistants never count ([the settings](docs/shared-settings.md#google-analytics)).
- Search engines leave the app's pages out, and links to them have a clearer description. There are icons in 48 and 96 pixels too.
- The shared packages are 0.1.6.

## 0.22.0 (2026-12-28)

- **AI has no daily cap in a workspace without limits.** These are the workspaces of the people whom Accounts 0.34.0 names in
  `Operator:Unlimited`: questions, drafts and judged posts aren't counted by the day there. Everybody else keeps `Ai:DailyRequests` and
  `Ai:DailyPosts`.
- Profile pictures load faster: the server keeps them in memory for ten minutes.

## 0.21.1 (2026-12-28)

- **A fresh permission counts only for the contact it was recorded on.** Before, it also ended the opt-out for the workspace's other products, so
  somebody who had been deleted there could be added again with a permission from before they opted out.
- When somebody unsubscribes with a link from before their contact was erased, their contacts of other products show the opt-out too. Emails to
  them had stopped already.
- For self-hosters: the migration adds the time of each opt-out. Those that were kept before get the time of the update.

## 0.21.0 (2026-12-27)

- **An opt-out counts for every product of a workspace, and stays when its product is deleted.** Before, somebody who unsubscribed from one
  product's emails, or whose address bounced or complained, could still be written to for another product, and deleting a product forgot who
  had opted out of it. A fresh permission still needs somebody to record it on the contact. After a bounce or a complaint nothing does.
- **Reports leave out the titles and links of matches from sources for internal use only**, on the page, in print and in the CSV file, as emails,
  calendars and exports already did. The row still leads to the action.
- **Fill in from the website** says that it can't read a page that is empty until its scripts run. Before, it failed.
- The form for reporting a bug can be sent and closed with the keyboard, and settings go on being saved after one time that didn't work.
- When the AI model's own rules stop an answer, it isn't asked a second time.
- For self-hosters: a delivery report from Resend waits for other changes in its workspace, so an unsubscribe at the same moment no longer makes
  one of the two fail. The migration only removes a foreign key.

## 0.20.3 (2026-12-27)

- **Connecting Gemini starts on its new page**, Customize → Connectors. The Connect page and the guide have the steps, and the
  button opens that page.

## 0.20.2 (2026-12-27)

- A source that takes too long to read, or stops the worker each time, now waits longer after each try, as after any other failure. Before, it
  was read again every two minutes.
- When Instagram answers a picture with something that isn't an answer, the message says that Instagram declined it.
- The guide to workspaces says that Viewers can create API keys that only read, and what an export leaves out of matches for internal use.
- For self-hosters: links to calendars, for unsubscribing and to media stay out of the web server's log however they are spelled, also with
  other capitals.

## 0.20.1 (2026-12-27)

- **AI matching no longer uses up the day's posts while the workspace has no usage left.** Posts count toward `Ai:DailyPosts` only once the
  model is asked about them.
- A feedback event that was signed with the old secret is refused from the moment the source gets a new one, is paused or expires, also when it
  arrives at the same time.
- Sources of the starter directory that are read at the same time all get the day's new conferences. Before, all but the first could get the
  old list for another week.
- For self-hosters:
  - With `openai` or `anthropic`, AI starts without `Ai:QueriesPerRequest` and `Ai:QueryPriceUsd`. Only `gemini` and `vertex` search the web.
  - The file of a workspace's export can be read by the app's own user only while it is being written.
  - Contacts that are past `Growth:ContactRetentionDays` are erased one by one, so that one that somebody is changing doesn't hold up the others.
    The daily counts of matched posts go after 30 days.
  - The web server's log has no queries and no referrers any more, and nothing at all of calendar, unsubscribe and media links. `/health/`
    isn't public: probes and monitors ask the API's own port.
  - Compose publishes PostgreSQL on this computer only, also when `BIND_ADDRESS` opens the app to others.
  - The chart's network policies keep pods away from the metadata servers of more clouds, also over IPv6. Without an Ingress or HTTPRoute,
    only the web app and the release itself reach the API: name anything else in `networkPolicy.ingressFrom`.
  - `frontend.csp.imgSrc` in the chart lists other sites whose pictures the app may show.
  - `backend.tmpSizeLimit` and `worker.tmpSizeLimit` in the chart limit what `/tmp` holds, 1 GiB unless you change it.
  - The settings page says what a chart makes up by itself, and what that means for Argo CD.
  - Only a token that says it is an access token signs anyone in (`typ` is `Bearer` or `at+jwt`), as Keycloak's do.

## 0.20.0 (2026-12-26)

- **Source code** in the footer leads to the source of exactly the release that runs. If you host Xygnal with changed code, set
  `Links:source` to yours ([settings](docs/shared-settings.md)).
- [TRADEMARKS.md](TRADEMARKS.md) says how the names and logos may be used.
- Anyone can build this release from its source. What the apps share comes from npmjs.com and nuget.org, so a build needs no login.

## 0.19.1 (2026-12-26)

- The notice says who the authors are.

## 0.19.0 (2026-12-26)

- An export of a workspace leaves out the reasons of decisions about internal matches, and the text and pictures of actions for them.
- For assistants: a tool that a connection has no permission for says so before it looks at the values. A request to `/mcp` can have 256 KiB.
- **Connections** are in the settings only where the instance has assistants (`mcp`) turned on.
- A bug report says which page it is about, and leaves private links, keys and what an object holds out of the browser's log.
- For self-hosters: pictures load from the app itself only. If an identity provider hosts profile pictures elsewhere, add its HTTPS origins to
  `CSP_IMG_SRC`. Shared packages 0.1.0-rc.37. Update Accounts to 0.30.0 first.

## 0.18.0 (2026-12-26)

- **Sources are checked four at a time.** A site that answers slowly no longer holds up the others, which matters when a workspace has
  hundreds of them.
- **Report a bug** in the account menu writes to the people who run the instance, with a screenshot and the browser's logs unless you
  leave them out. It appears once Accounts 0.29.0 has an address for the reports (`config.bugReports.email`).

## 0.17.2 (2026-12-25)

- For assistants: `/mcp` says which icon Xygnal has, so an assistant that shows one has the right one. An instance with its own name or
  `Branding:Favicon` shows those.
- For assistants: `add_signal` answers with `opportunityId`, so an assistant can go on with the opportunity it just added a signal to. It
  used to give only counts. `POST /imports` says it too, for a single signal.

## 0.17.1 (2026-12-25)

- For assistants: a tool that gets a missing or wrong value says which one it is. It used to answer only that an error occurred.

## 0.17.0 (2026-12-25)

- **Xygnal goes on the home screen of your phone**, where it opens full screen under its own icon. Choose "Add to home screen" in the menu with
  your name or in the settings: an Android phone asks you to confirm, and on an iPhone or iPad Xygnal shows which buttons to press
  ([how it works](docs/getting-started.md#on-your-phone)). Xygnal suggests it once, on your second day.
- An assistant works from the moment you connect it, also when you have never opened Xygnal. It used to answer that you had
  to sign in here first.
- For assistants: every tool says whether it reads or changes, whether it can delete, whether it leaves Xygnal, and which
  permission it needs. An assistant can ask you before the right ones.
- "Powered by Jagveer" in the footer is a link.
- For self-hosters: the manifest has icons for the home screen. An instance with its own `Branding:Favicon` has that one there, so choose a
  picture of 512 pixels or an SVG. Shared packages 0.1.0-rc.31.

## 0.16.0 (2026-12-25)

- The Apps menu, which led to the other apps, is gone from the bar. Your account has one, under **Account** in the menu with your name.
- **Connect an assistant** has the steps for Gemini.
- For self-hosters: update Accounts first. The setting `Navigation:ShowAppSwitcher` (`config.navigation.showAppSwitcher`) is gone, and
  the app doesn't start with it. `CSP_CONNECT_SRC` no longer needs the address of Accounts, only that of its sign-in.
  Shared packages 0.1.0-rc.29.

## 0.15.0 (2026-12-24)

- **Settings are in one place, the same as in every app.** "Settings" in the account menu has your pages and the workspace's: theme, dates,
  shortcuts and the AI model under General, then API keys, Connect an assistant, Products, Connections, Channel, Plan and Export. What you
  choose is kept with your account, so it is the same in every browser. "Settings" is no longer in the menu at the top, and so no page
  for `Navigation:LandingPage`, `Order` or `Hidden`.
- For self-hosters: update Accounts first. Shared packages 0.1.0-rc.28.

## 0.14.1 (2026-12-24)

### For everyone

- **What a source for internal use only said stays in Xygnal.** Calendars, summaries and assignment emails leave out the title and reason of
  its matches, and the titles of the actions for them. They link to the match or action instead.
- A message can only be approved while the person who connected the account is still an admin of the workspace.
- The day's limit of posts that AI matching reads counts every post it read, also when the product or the match is gone.
- When somebody leaves a workspace, their personal views go too.

### For assistants and API keys

- The list of API keys says what each person's key can do now, by that person's role and not by yours.

### For self-hosters

- `Ai:ThinkingLevel` and the `ThinkingLevel` of a model count for web research too.
- The backend's image has no `curl`. Its health check is `dotnet Xygnal.Api.dll --healthcheck`.
- The worker gets 200 seconds to finish a question before an update stops it (`worker.terminationGracePeriodSeconds`).
- The chart refuses a `global.imageRegistry` that starts with `https://`, and takes one that ends with `/`.
- A migration adds the table `PostJudgementDays`. You can go back to 0.14.0.

## 0.14.0 (2026-12-23)

### For assistants and API keys

- Text with a null character, or a JSON body with the same member twice, is refused with 400.

### For self-hosters

- **Breaking**: the chart is built like those of the other apps, so some values have new names or are gone.
  - `config.ai.provider` replaces `config.ai.enabled`: `vertex` is what `true` was. The limits and prices are `config.ai.dailyRequests`,
    `maxTokens`, `queriesPerRequest`, `tokenPricePerMillionUsd`, `queryPriceUsd` and `providerLimitsVerified`, no longer in
    `extraAppSettings`. The Secret takes `ai-api-key`, for every provider but `vertex`.
  - `externalDatabase.sslMode` is `Require` unless you set it.
  - `secrets.databaseConnectionString` and the Secret's key `database-connection-string` are gone. Use `externalDatabase.*`.
  - The migration Job gets the database's settings alone, so `database.migrationJob.serviceAccount.annotations` is gone. So is
    `serviceAccount.automountServiceAccountToken`: no pod has a Kubernetes token.
- An update adds a new pod of the API or the web app before it stops an old one.
- A migration removes the table `ApiKeys`, which 0.13.0 stopped using. After it, go back to 0.13.0 at the furthest.
- Shared packages 0.1.0-rc.27.

## 0.13.0 (2026-12-23)

### For everyone

- Owners and admins see whose key each one is, and what a viewer's key can't do is shown and explained.
- The app names who gets what you send to the AI model: Google, or the provider that whoever runs it has chosen.

### For assistants and API keys

- **Breaking**: make your API keys again. The old ones no longer work. A new key is deleted when its person leaves the workspace.
- `POST /api/workspaces/{slug}/api-keys` answers `{ secret, key }`, and the list is `{ items }`. Each key has the permission `read`.

### For self-hosters

- **Breaking**: the settings `Gemini:*` are called `Ai:*`, the [shared settings](docs/shared-settings.md#ai) of the model among them:
  `Gemini:Enabled=true` is `Ai:Provider=vertex`, `Gemini:Project` is `Ai:ProjectId` and `Gemini:Region` is `Ai:Location`. Set
  `Ai:ThinkingLevel=low`, which was fixed before. The chart's `config.ai` stays and has `thinkingLevel` for each model.
- Drafts and matching also work with OpenAI's or Anthropic's models, or a server of your own. Web research needs Google's.
- `Features:research=false` turns off web research alone. Without a provider all of AI is off.
- A migration adds the table `AgentKeys`. The next release removes the old `ApiKeys`.
- Shared packages 0.1.0-rc.26.

## 0.12.0 (2026-12-23)

### For everyone

- **A new handle breaks no links.** The former address of a workspace opens the same page at the new one, for people, API keys and
  assistants.
- When a paid plan ends as planned, sources and approved messages go on with the plan that comes after it. Before, they waited until the
  owner opened Xygnal.
- A page that somebody opened before they had an account is there after they signed up, also with Google and after choosing a plan.
- When a session ends while a page is open, a message says so and what you were writing stays. The page works again as soon as you have
  signed in in another tab.

### For assistants and API keys

- An assistant of somebody who never opened Xygnal hears that they have to do so first (`connection-needs-sign-in`), and not only 401.

### For self-hosters

- **Breaking**: the setting `ConnectionStrings:Default` is called `ConnectionStrings:Database`. The chart's Secret keeps its key
  `database-connection-string`.
- `Database:Host`, `Database:Name` and `Database:Username` have no default any more, and a process keeps up to 100 connections where
  `Database:MaxPoolSize` isn't set (it was 10). The chart and `compose.yaml` set the first three. [Database](docs/shared-settings.md#database).
- The app installs under your instance's name. The manifest is `/api/manifest.webmanifest`, no longer `/manifest.json`.
- `config.xygnal` and the Secret key `xygnal-secret`, which did nothing here, are gone from the chart.
- A migration adds two small tables, for former addresses and for plans that end.
- Shared packages 0.1.0-rc.25.

## 0.11.0 (2026-12-23)

### For everyone

- **Today shows what is due first**, however many actions there are, also those that nobody has or that belonged to somebody who
  left the Team. The digest and the calendar do the same.
- Every list goes on with **Load more**. Contacts, actions, results, campaign links and saved views no longer end at 100 or 200.
- **Settings → Export** gives admins a copy of everything in the workspace, as files for a spreadsheet.
  [What it holds](docs/workspaces.md#take-your-work-along).
- Caxadia's API keys can be connected again. Xygnal refused every key that Caxadia makes.
- When Caxadia or another provider refuses a message, the action says so with the reason, and no longer that it may have been sent.
- A campaign can be deleted. Its actions stay with their results.
- A campaign's **View actions** shows the actions of that campaign, and a link to a deleted one says so.
- An action that you did by hand can be marked as done after its match was closed or dismissed.
- The report counts an action in the month it was done, also when its source is deleted later.
- A launch plan that stops halfway keeps what it added: go on from there, or close it and see what is saved. A place that can't be
  used is named instead of left out.
- A message that is canceled before it goes out no longer counts for the month. You can send and tick off more than six a minute.
- When a plan changes, sources and approved messages wait until the new one is known instead of stopping.
- A feed whose address is gone is paused and reported. Before, it was deleted with its matches.
- Renaming a source, or changing a product's facts for drafts, no longer makes open matches and waiting approvals outdated.
- AI judges each post once, also when somebody saves the product at that moment.
- Choosing another product keeps Explore's filter for the kind. The number of new matches on Today is the number that its link shows.
- A page with a very long title or text can be shared to Xygnal.

### For assistants and API keys

- **Breaking**: every list answers `{ "items": […], "nextCursor": … }` and takes `cursor` and `limit`. `skip`, `take` and `total` are
  gone, and `GET /products`, `/sources` and `/campaigns` no longer answer with an array. [Lists](docs/api.md#lists-and-fields).
- `GET /actions` and `list_actions` take a status: `open`, `todo` or `closed`. The tools for lists take a `cursor`.
- The status `new` leaves out what Xygnal recommends for the archive.
- An action that is open already is refused with the problem type `action-exists`.

### For self-hosters

- `compose.yaml` passes every setting in `.env` to the backend, not only the ones it names.
- A stopping pod keeps answering for 60 seconds, as long as a load balancer can need. Change `shutdownDelaySeconds` and
  `terminationGracePeriodSeconds` together.
- A person can have three questions or drafts for the AI model running at once. The addresses for the calendar, for unsubscribing and
  for delivery events take 600 requests a minute from one address.
- Accounts' plan catalog can no longer price `xygnal.messages` and `xygnal.events`, which were never counted. They stay limits.
- A migration adds the day an action was done.
- The log is one JSON object on each line, with the `severity` that log services read. Background work that keeps failing for ten
  minutes is an error. Change alerts that look for the text of a line. [Monitoring](docs/self-hosting.md#monitoring).
- `secrets.previousSigningSecrets` keeps the [signing secrets](docs/self-hosting.md#the-signing-secret) from before, so that a new one
  breaks nothing.
- Shared packages 0.1.0-rc.24. A feed or a page that was made to be slow to read can no longer hold up the server, and the search
  box shows what it found when a part of the search fails.

## 0.10.1 (2026-12-23)

- **No blank page while a new version goes live**: a page that asks for a file of the version before loads itself again. When that
  doesn't help, it says so and has a button to try again.
- Feeds that name their time zone (`EST`, `PDT`), have a document type or an empty first line, or keep their text in
  `content:encoded` are read too. A post's text keeps words such as CO2 in one piece.
- The guides start with what you need first: how to describe a product, what to check when something is missing, and how to
  approve a message step by step. Sources says who can connect one when there is none yet.
- Self-hosting: posting to Caxadia needs Caxadia 4.0.0 or newer, where an account has the handle and profile of its workspace in
  Accounts. Connect a Caxadia account again after both upgrades: approvals that wait have to be given again.
- Shared packages 0.1.0-rc.22. RSS and Atom are read by the reader that all apps share.

## 0.10.0 (2026-12-22)

### For everyone

- AI picks the posts that fit your product and says why, where the installation turns it on. It is charged to the
  workspace's usage, and you can turn it off for each product. [What it sends and costs](docs/discovery.md#ai-matching).
- AI matching follows a rule in your own words and learns from what you qualify and dismiss.
- **Draft with AI** writes a first version of a reply, a talk proposal, a pitch or an application from a match, and
  **Fill in from the website** proposes a product's profile. You check and save both.
  [What they send and cost](docs/delivery.md#drafts-by-ai).
- The starter directory grew from 18 entries to about 220: communities, events, newsletters, podcasts, places to launch
  and funding. Xygnal reads it again every week. [What is in it](docs/discovery.md#starter-directory).
- Save a page you found from any website with a bookmark, from the share menu of an Android phone, or through your
  assistant. Adding a signal is one step now. [How to set it up](docs/discovery.md#save-a-page-you-found).
- Sources suggests feeds that fit your product, and follows a tag on Stack Overflow, DEV, Mastodon or WordPress.com.
- Explore has a filter for the kind of match, such as events or podcasts.
- Today also lists what is due within 14 days and the matches you qualified but haven't acted on.
- A match shows whether it is planned, done or missed, with its actions and what came of them.
- An action drafted from a match starts with your notes, the link and the deadline. In a Personal workspace **Mark as
  done** is one step.
- Results have a date and a note, and can be corrected or removed. The page keeps what they said before.
- In a Team you choose the owner of a match, an action or a contact from its members, and they get an email about it.
- Contacts can be added from the match where you met, imported from a CSV file and searched. A contact shows its actions.
- [Subscribe to your deadlines](docs/delivery.md#your-calendar) in Google Calendar, Outlook or Apple Calendar.
- **Campaigns → Report** shows what was done, what came of it and which kinds of places are worth your time, by product. Print
  it, save it as a PDF or download a CSV file. [What it counts](docs/measurement.md#see-what-worked).
- **Plan a launch** turns a campaign into dated actions for podcasts, newsletters, communities and launch sites.
  [How it works](docs/measurement.md#plan-a-launch).
- **Mark as done** takes the minutes it took, and **Follow up in a week** starts the next message to the same place.
- Today compares your products when you have more than one.
- The directory has feeds with open grants and competitions.
- **Remind me next year** adds an action 90 days before an event's deadline comes round again.
- Get a summary by email every day or every week, if you choose it in Accounts: new matches, what is due and sources that
  stopped. [What it holds](docs/getting-started.md#a-summary-by-email).
- Press **Ctrl+K** (**⌘K** on a Mac) to find a match, a contact or a page, or to add something. **?** lists the shortcuts.
- Connected X and Instagram accounts stay connected until the day you chose. They ended after an hour or two before. An account
  that no longer works says so, and **Connect again** keeps its drafts. [How it works](docs/delivery.md#connected-delivery).
- When nothing matches, Explore says why and what to add. Web addresses no longer need `https://`.
- **Settings → Post to a channel** tells a channel in Slack or Microsoft Teams, or your own server, about new matches,
  deadlines, reviews and sources that stopped. Admins choose what is posted.
  [What the posts hold](docs/getting-started.md#news-in-slack-or-teams).
- The permission that lets assistants read a source also decides whether its matches appear in that channel with their titles.

### For API clients and assistants

- `GET /opportunities` knows the statuses `waiting` and `due`, and opportunities have `progress`.
- Opportunities have a `kind`, and `GET /opportunities`, `GET /signals`, saved views and `list_opportunities` filter by it.
- The assistant's tool `add_signal` and `POST /imports` add signals with the `triage` permission.
- `POST /outcomes` and `record_outcome` take a `note`, and the assistant's tool also the time in `occurredAt`.
- `POST /opportunities/{id}/draft` and `POST /products/draft` write drafts for people signed in to the app.
- Opportunities and actions have an `ownerId`, a member's ID, in place of the free text `owner` and `assignToMe`.
- Actions have `minutes` and campaigns `launchOn`.
- `GET /connections` says which accounts have to be connected again, in `connectAgain`.
- Where API keys are off, their routes answer with the type `feature-disabled` (404).
- Products have `rule`, `kit`, `wordsOnly` and `matchProblem`, and opportunities `byAi`. `settings.ai.matching` of `/api/config` is null
  where AI matching is off.
- Your own server gets [signed posts](docs/api.md#posts-to-your-own-server).

### For self-hosters

- The database starts from one migration. Upgrade to 0.7.0 first, and add the row for `Initial` to
  `__EFMigrationsHistory` before you upgrade to this version, or start with an empty database.
- **Set `App:SigningSecret`** (the Secret's key `signing-secret`, or `APP_SIGNING_SECRET` with Compose) before you upgrade: a random
  text of 32 characters or more. It replaces the certificate and the key directory, so remove `config.protection`,
  `Protection:*` and their Secret keys. Connected accounts, feedback sources and event keys have to be set up again.
  [How it works](docs/self-hosting.md#the-signing-secret).
- The app at X needs the permission `offline.access` besides the others.
- The worker sends the summaries through Accounts. There is nothing to set.
- AI matching is off until you set `Gemini:MatchPosts` (`config.ai.matchPosts`). `Gemini:DailyPosts` limits it.
- `Gemini:DailyRequests` counts questions and drafts together. Several can run at once.
- A draft can take almost three minutes, like a research question: see the proxy timeout in
  [the checklist](docs/self-hosting.md#proxies-and-rolling-updates).
- `Directory:Refresh` lets the worker download the current list of conferences. It is off until you set it.
- The limits `ai_tokens` and `grounding_queries` are gone from `deploy/product.json`: usage is what limits AI.
- Posts to a channel need no setting. The API and the worker send them to public addresses that start with `https://`, unless
  `Outbound:AllowedHosts` lists the host.

## 0.7.0 (2026-12-22)

Sign-in, workspaces, plans, usage and the frame of every page now come from the packages that all the apps share, so
they look and work the same everywhere.

### For everyone

- The menu, workspace switcher, sign-in, footer and "Connect an assistant" page are the ones of the other apps.
- A workspace without Xygnal says so and links to its plan, instead of failing on each page.
- A change of someone's role or of the plan reaches their API keys and assistants within ten minutes. Before, a
  connected assistant stopped until the person opened Xygnal again.

### For API clients and assistants

- New error types: `insufficient-scope` (403), `accounts-unavailable` (503, was `commerce-unavailable` for purchases),
  `rate-limited` (429, was `too-many-requests`), `too-large` (413) and `product-not-included` (403).
  `account-not-ready` is 403 (was 409). [Errors](docs/api.md#errors) lists them all.
- A key of a workspace whose plan has no API keys gets 402 `feature-not-included`, not 401.
- A key or an assistant may send 60 requests a minute, and all of one person's together 120.
- `/api/config` has the shape that all the apps share: `app`, `signIn`, `account`, `customization` and `settings`. The
  research models and the most a question can cost are in `settings.ai.models`, no longer in `GET /research`.
- The list of API keys says which ones are your own (`mine`).

### For self-hosters

Settings and chart values changed. The old ones are refused, or stop the start, so change them with the upgrade.

| Before | Now | Helm |
| --- | --- | --- |
| `Auth:Oidc:Authority` | `Accounts:Issuer` | `config.accounts.issuer` |
| `Auth:Oidc:MetadataAddress` | `Accounts:MetadataAddress` | `config.accounts.metadataAddress` |
| `Usage:ControlPlane:BaseUrl` | `Accounts:ApiUrl` | `config.accounts.apiUrl` |
| `Usage:ControlPlane:ClientSecret` | `Accounts:ClientSecret` | Secret key `accounts-client-secret` (was `usage-client-secret`) |
| `Connectors:Issuer` and the links to Accounts | `Accounts:Url` | `config.accounts.url` |
| `App:Links:Docs`, `Support`, `Terms`, `Privacy`, `Repository` | `Links:documentation`, `support`, `terms`, `privacy`, `source` | `config.links.*` |
| `Mcp:Enabled` | `Features:mcp` | `config.features.mcp` |

- Gone: the rest of `Auth:*`, `Usage:*` and `App:Links:*`, and `Connectors:DisplayName`. The clients in Accounts have
  fixed names, `xygnal` for the browser and `xygnal-service` for the server, or those of `Instance:Id`.
- `App:PublicUrl` is required. [Shared settings](docs/shared-settings.md) has everything that all the apps read the same
  way, request limits (`RateLimits:*`) and hosts in your own network (`Outbound:AllowedHosts`) included.
- The chart refuses shared settings in `config.extraAppSettings` and in `extraEnv`, so each has one place.
- Accounts has to be 0.14.0 or newer.
- The upgrade drops the tables that Accounts replaced: stored usage, deletion lists and the link to the identity
  provider. Back up first.

## 0.6.0 (2026-12-22)

Xygnal now always runs next to Accounts, which keeps people, Teams, plans and usage for every app, and the fixes for
what blocked people most: research that stopped for good, limits without a way forward, products that couldn't be
deleted and a card nobody could read in the light theme.

### For everyone

- Xygnal has no monthly AI or search limits of its own anymore. Research uses the usage that your plan includes in
  Accounts.
- An interrupted research question no longer blocks a workspace. A question runs to its end after the browser goes
  away, and a question that never got a result isn't charged. Workspaces that were blocked this way open again.
- When Google stays silent for a minute, a research question is asked once more instead of failing.
- Research asks Google for a short answer from at most 8 searches, so a question uses less. A question is never charged
  more than it reserved, and what the search tool feeds back to the model isn't counted.
- Far fewer matches that only share a word with your product. Everyday words such as "small" or "find" don't count on
  their own anymore, and "invoicing" now matches "invoices". On 200 example posts, 9 of 10 unrelated posts used to be
  shown and now 1 in 8 is.
- Excluded keywords match whole words: excluding "AI" no longer hides everything with "email" in it. "Jams" now matches
  "jam", and evidence loses its high score once it is 90 days old, also when nothing else changes.
- When a plan covers fewer sources than before, only the newest ones pause, and each says why. Pausing a source makes
  room for another.
- A feed's address can have a query, so keyword search feeds work.
- Admins can change a source's name, retention and assistant access. Adding a source twice says so.
- A saved view remembers its list, and offers Delete only to people who can delete it.
- Admins and owners can delete a product, with its sources, matches, actions, campaigns and contacts, under
  **Settings**.
- Reaching a plan limit says which one and links to an upgrade.
- A new account that is still being set up is told to wait, instead of seeing an app without a workspace.
- Adding a source or importing no longer fails now and then when another workspace does it at the same moment.
- What you typed stays: leaving a form with unsaved changes asks first, a failed save says why next to the form, and when
  someone else changed the same record you see that and can save again.
- An open action, contact or campaign has its own address, so links, the Back button and reloading work.
- A list that couldn't load says so and offers a retry, instead of looking empty.
- Dates and numbers follow your region. Forms and records take the keyboard focus when they open and give it back.
- The bundled directory lists only calls that are still open, and an association that closed is gone.
- **Settings** says in words what the plan includes and how many products are used.
- Today's main card is readable in the light theme.
- Community profiles are gone. Members, invitations and Team settings are in Accounts, and **Settings → Manage
  members** opens them.

### For API clients and assistants

- Errors are RFC 9457 problems with a stable `type`, listed in the [API guide](docs/api.md#errors). The old `error`
  member is gone: read `detail`. A used-up plan limit answers 402 everywhere, and the daily research ceiling 429.
- `PUT /sources/{id}` changes a source. `POST /sources` answers 409 for one that the product already has.
- Signed feedback can arrive in parallel, up to 600 events a minute from one address (was 30).
- `GET /views` returns `tab` and `canDelete`, and no longer the workspace and the author.
- `GET /actions/{id}` returns one action.
- Workspace routes are under `/api/workspaces/{slug}` only. `/api/w/{slug}` and the routes that managed Teams, members,
  invitations and community profiles are gone.

### For self-hosters

Xygnal needs Accounts now ([Self-hosting](docs/self-hosting.md)). An installation that ran without it has to start with
a new database. Every setting is in [Configuration](docs/configuration.md).

- Removed settings: `Auth:Mode`, `Auth:Oidc:UseIdToken`, `Workspaces:*`, `Usage:Meter`, `Usage:FailOpen`,
  `Usage:StrictReservationResponses`, `Usage:ControlPlane:Enabled`, `Entitlements:*`, `Pilot:*`, `Operator:*`,
  `Instance:Admission` and its subject lists, `Mcp:OAuth:*`, `Features:Community` and `Features:TeamCreation`. The
  chart refuses the matching values.
- `Auth:Oidc:Authority`, `Auth:Oidc:ClientId` and `Usage:ControlPlane:*` are required.
- The key ring's certificate can be replaced: `Protection:PreviousCertificatePath`
  (`config.protection.previousCertificate`) keeps the older keys readable (Keys in the self-hosting guide).
- `Delivery:Caxadia:Origin` has no default anymore.
- Building the web app from source needs Node 22.22.3 or newer (Angular 22, shared packages 0.1.0-rc.3).
- `compose.oidc.yaml` and the demo realm are gone. `compose.yaml` reads the addresses of Accounts from `.env`.
- A proxy in front of the API needs a timeout of at least 180 seconds for research. The bundled nginx has it.
  `Gemini:QueriesPerRequest` can go down to about 12, which lowers what each question reserves.

## 0.5.1 (2026-12-22)

- Building from source now gets the shared packages (0.1.0-rc.2) from a private registry instead of archives in the
  repository. Run `python3 -I cloudbuild/packages.py` before `npm ci`, a .NET restore or an image build
  (CONTRIBUTING.md). The published images and chart work as before.

## 0.5.0 (2026-12-22)

Xygnal now builds on versioned shared packages, with a few fixes to sign-in and consent. There are no changes to
settings, the API, the chart or the database schema.

- The design tokens, shared controls and shared app code (sign-in, footer, settings, community pages, workspace
  home) now come from two versioned packages, `@jagveerllc/design` and `@jagveerllc/platform`, and the shared backend code
  from the `Jagveer.Platform` .NET packages. The repository carries the exact archives (`spa/xygnal/vendor/`,
  `backend/vendor/`), so building from source needs no extra registry or token.
- Sign-in state is kept per identity provider and client, so installations that share an origin no longer disturb
  each other's sign-in. A sign-in that is under way during the upgrade still completes.
- A 401 ends the session only when it comes from the app's own API. Before, a 401 from any address did.
- Permission to measure a campaign belongs to the person who gave it. Someone else signing in on the same tab is
  asked again, and permission saved by an earlier version is dropped.
- Builds install exactly the locked .NET dependencies (`packages.lock.json`, restored with `--locked-mode`). After
  changing a dependency, run `dotnet restore` and commit the lock files.

## 0.4.0 (2026-12-22)

Xygnal gets optional community profiles and a light theme, and self-hosters can brand an installation and switch
features off.

- Community profiles: people who sign in through OIDC can choose a handle, a display name, a short bio and links under
  **Community profile** in the footer. A profile is private until its owner makes it public, and then only other
  signed-in members see it. People can follow, block and report each other, export their community data and withdraw
  the profile. Operators (`Operator:Subjects`) review the reports, so set at least one before you rely on them.
  `Features:community=false` turns it off and still lets people export or delete what they had.
- People can choose the System, Light or Dark theme in the footer. Dark stays the default. `Branding:Theme` changes
  the default and `Branding:AllowUserTheme=false` hides the choice.
- Operators can set the logo, favicon, social image, tagline, accent color and font (`Branding:*`), order or hide menu
  entries, add links and hide the app switcher or the "Powered by" line (`Navigation:*`, `Links:*`). In Helm these are
  `config.branding`, `config.navigation` and `config.links`. An invalid value stops startup and names the key.
- Feature switches (`Features:*`, all on by default): `community`, `apiKeys`, `teamCreation`, `connectors` and
  `research`. A switched-off feature answers 404 or refuses its credentials, and existing keys can still be listed and
  revoked.
- One control plane can serve several Xygnal installations. Each has its own `Instance:Id`, database, browser client
  and service client. Leave `Instance:Id` unset on an existing installation. The database records the ID with the
  identity provider at startup and refuses a different one later.
- With `Features:research=false` no web research starts, and usage that is already recorded still settles.
- The chart's images can be pinned by digest (`backend.image.digest`, `frontend.image.digest`).

## 0.3.0 (2026-12-21)

Self-hosters can control who joins and what each workspace gets, and the database is tied to one identity provider.

- Before upgrading, check that `Auth:Oidc:Authority` and the workspace source are the ones you use today. The API and the
  worker record them on the first start after the upgrade (`IdentityAuthority`), and later starts refuse a different one
  ([self-hosting.md](docs/self-hosting.md)).
- Operators can restrict who may join. `Instance:Admission` is `open` (the default), `invite`, `approval` or `closed`,
  with exact OIDC subjects. People who already have an account keep it, and the workspace screen explains a refused
  sign-in and lets people try again.
- Standalone servers can set each tier's quotas and how often sources are checked, and `Entitlements:Grants` gives one
  workspace its own, with a reason and an optional end date.
- With a control plane, research can require a separate purchase (`Commerce:Resources:research`). It is off unless you
  set it, and a refused check starts no search.
- The control plane's sync and assistant connections work without usage metering (`Usage:ControlPlane:Enabled` with
  `Usage:Meter=none`).
- `deploy/migration-inventory.sql` lists users, workspaces and memberships to compare before moving to a control plane.
- Dependencies: the MCP server SDK 2.5.0, and the demo Keycloak 26.8.3.

## 0.2.1 (2026-12-21)

Pages no longer fail or sign people out when a session ends, and rolling updates no longer drop requests.

- A request made while the app starts goes out as whoever is signed in once startup ends. Before, when the stored
  session turned out to be over, the request failed with "The signed-in account changed" before it reached the server,
  and the page showed an error instead of loading. When a session can't be renewed for the moment (the identity
  provider unreachable, a laptop waking up), requests fail as network errors and the session is kept, instead of going
  out without a token, answering 401 and signing the person out.
- Helm chart: a stopping API or frontend pod keeps serving for `shutdownDelaySeconds` (20 s, a preStop sleep, on
  Kubernetes 1.30 and later) while the load balancer or ingress stops sending it requests, then gets SIGTERM;
  `terminationGracePeriodSeconds` (API 50, frontend 30) covers the wait and the shutdown after it. The chart refuses a
  grace period that doesn't outlast the wait, and 0 turns the wait off. A new
  pod also has to stay ready for `minReadySeconds` (30) before an old one stops, so the load balancer is already
  sending it requests (a zone the Service had no pods in can take that long to join).

## 0.2.0 (2026-12-19)

- Web research can offer a choice of models. The operator lists them under `Gemini:Models` (Helm
  `config.ai.models`) next to the default `Gemini:Model`; when there is more than one, Web research shows a
  **Model** list with each model's relative usage, remembers your choice in this browser and shows the
  allowance and the most a request can cost for that model. `GET /api/config` lists the offered models
  (`ai.models`), and a research request takes an optional `model`.
- Research meters AI tokens by kind: input, cached input and output (thinking included) each have a weight per
  model, so usage can be charged at each model's cost. With no weights configured, units are plain tokens as
  before. Reservations hold the chosen model's units, and each research record keeps the model it ran with
  (a new database column, added by the migration) ([models and usage](docs/research.md#models-and-usage)).

## 0.1.1 (2026-12-19)

- Web research offers only your own products. A sample product used to be preselected and the search
  failed with "Choose a real product for web research"; with only samples, the panel now asks you to
  add a product of your own and links to Products.

## 0.1.0 (2026-12-19)

The first release of Xygnal: find the communities, events and conversations where a product could help, review
the evidence, act on it and compare the results.

- Products, sources and opportunities: a bundled directory of conferences and organizations, manual signals,
  imports and signed first-party feedback, ranked into opportunities with their evidence
  ([discovery](docs/discovery.md)).
- Actions with manual handoffs, and optional connected delivery that sends only the exact message a person
  approved ([delivery](docs/delivery.md)).
- Campaigns that compare recorded results, labor and spend, campaign links and signed product events
  ([measurement](docs/measurement.md)).
- Shared local sign-in or OIDC, Personal and Team workspaces, workspace API keys, an HTTP API and an MCP server
  with nine tools; with an account center (`Connectors:Issuer`), Claude and ChatGPT connect to one workspace
  with the `xygnal.read`, `xygnal.triage`, `xygnal.drafts` and `xygnal.outcomes` permissions
  ([connect an assistant](docs/agents.md)).
- Optional private Gemini web research with budgets, off by default ([research](docs/research.md)).
- Docker Compose and a Helm chart, with token workspaces, a usage meter and a restricted pilot mode for hosted
  installations.
