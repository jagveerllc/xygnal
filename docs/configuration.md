---
title: Configuration
description: "Every Xygnal setting, its default and its Helm value."
---

[Shared settings](shared-settings.md) has what every app reads the same way: the app's address, the database, Accounts, the name and
look, links, menus, proxies and request limits. This page has the rest. A setting is an environment variable with `__` in place of
`:`, for example `Ai__Model`. With Helm, set the value in the third column, or any setting of this page under
`config.extraAppSettings`. The API and worker share most settings. A wrong value stops the start with a message that names
the setting.

[Google Analytics](shared-settings.md#google-analytics) is optional and off by default. Set `Analytics:*` only
on the API. The [self-hosting guide](self-hosting.md#google-analytics) lists the events.

| Setting | Default | Helm | Meaning |
| --- | --- | --- | --- |
| `App:Role` | `all` | set by the chart | `api`, `worker`, or `all` for both in one process |
| `Features:research` | `true` | `config.features.research` | `false` turns [web research](#ai) off for everyone |
| `Commerce:Resources:Research` | none | `config.commerce.resources.research` | Sells web research on its own ([an optional purchase](research.md#an-optional-purchase)) |

The pages of the menu, for [`Navigation:Order` and `Hidden`](shared-settings.md#links-and-menus), are `today`, `explore`, `actions`,
`campaigns` and `contacts`. Every one but `contacts`, which only Owners and Admins see, can be the `LandingPage`.

## AI

Off by default. The provider, the models that people may choose and what their tokens count as are [shared settings](shared-settings.md#ai).
Xygnal uses them for drafts, for [picking the posts](discovery.md#ai-matching) that fit a product, and for
[web research](research.md), which needs `vertex` or `gemini` and explains the costs and the weights. `Ai:ThinkingLevel=low` is enough
for all of it. These limits are Xygnal's own:

| Setting | Default | Helm | Meaning |
| --- | --- | --- | --- |
| `Ai:ProviderLimitsVerified` | `false` | `config.ai.providerLimitsVerified` | Set it to `true` once the project has a quota: one question can run several searches |
| `Ai:DailyRequests` | | `config.ai.dailyRequests` | Questions and drafts a workspace may ask for in a day, 1 to 1,000 |
| `Ai:QueriesPerRequest` | | `config.ai.queriesPerRequest` | Searches a question reserves, 1 to 100. Only with `gemini` or `vertex`, like `QueryPriceUsd` |
| `Ai:MatchPosts` | `false` | `config.ai.matchPosts` | The default model also picks the posts that fit each product |
| `Ai:DailyPosts` | `1000` | `config.ai.dailyPosts` | Posts a workspace may have judged in a day, 1 to 100,000 |
| `Ai:MaxTokens` | `4096` | `config.ai.maxTokens` | Token units a question reserves, 4,096 to 32,768 |
| `Ai:TokenPricePerMillionUsd`, `Ai:QueryPriceUsd` | | `config.ai.tokenPricePerMillionUsd`, `config.ai.queryPriceUsd` | Your prices, used to show the most a question or draft can cost |

With AI enabled, Xygnal checks these ranges at startup. Set a quota at the provider before setting
`Ai:ProviderLimitsVerified` to `true`. Set a positive token price and, for Gemini or Vertex, a positive query price.
Accounts can grant a workspace unlimited usage through `Operator:Unlimited`. Xygnal skips the daily
request and post limits when the workspace's `unlimited` list includes `usage`. Turning billing off
alone leaves these limits in place. The startup checks still apply, and the provider can still charge
for every call.

## Starter directory

| Setting | Default | Helm | Meaning |
| --- | --- | --- | --- |
| `Directory:Refresh` | `false` | `config.extraAppSettings` | At most once a day, the worker downloads the current [list of conferences](discovery.md#starter-directory) from `raw.githubusercontent.com`. It sends nothing. Without it, the list that came with the version is used |

## Connected delivery

Off by default, and it needs an `https` address in `App:PublicUrl`. With Helm, set these
under `config.extraAppSettings` and the client secrets through `backend.extraEnv` and
`worker.extraEnv`. [Delivery](delivery.md) explains each channel.

| Setting | Default | Meaning |
| --- | --- | --- |
| `Delivery:Enabled` | `false` | Allow connected accounts and sending |
| `Delivery:Caxadia:Enabled`, `Origin` | `false` | The `https` origin of a Caxadia instance |
| `Delivery:Resend:Enabled` | `false` | Email through a workspace's Resend account |
| `Delivery:Resend:Senders:<workspace ID>:<product ID>` | | The product's one verified sender address |
| `Delivery:Instagram:Enabled`, `ClientId`, `ClientSecret`, `AdvancedAccess` | `false` | Instagram, once Meta approved the app |
| `Delivery:X:Enabled`, `ClientId`, `ClientSecret`, `CostApproved` | `false` | X, once you accept its price per post |
| `Delivery:LinkedIn:Enabled`, `ClientId`, `ClientSecret` | `false` | LinkedIn |
| `Delivery:AllowUserTokens` | `false` | Also accept access tokens that people paste for Instagram, X and LinkedIn |

## Retention

Xygnal deletes its own leftovers by itself: write receipts and expired API keys after 30 days, and delivery notices and settled
research charges after 90. The settings below are for your workspaces' data.

| Setting | Default | Meaning |
| --- | --- | --- |
| `Growth:ContactRetentionDays` | `0` | Erase a contact that nobody changed for this many days. `0` keeps contacts |
| `Growth:EventRetentionDays` | `0` | Delete product events after this many days, at least 91. `0` keeps events |

`config/appsettings.extra.json` next to the API is read last. The chart writes
`config.extraAppSettings` there.
