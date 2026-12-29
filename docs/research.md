---
title: Private web research
description: "Turn on optional Gemini web research with grounding, its cost controls and what happens to interrupted requests."
---

## Ask a question

Choose a real product in **Explore → Web research**. Your question goes to Google, so leave private details out. Use a public question, for example “Which game jams welcome first-time developers entering browser games?” The request sends the text you type with a fixed instruction that asks for a short answer from a few searches. Xygnal does not append contact records, private posts, source content or account identifiers. A response without supporting citations is labeled ungrounded.

When your installation offers more than one model, choose one under **Model**. Some models count more usage for the same question, and the list shows how much, for example “(2x usage)”. Your account keeps the choice, for drafts too, and you can also change it in **Settings → General**. When your model is no longer offered, the default takes its place. The allowance and the most a request can cost shown under the question are for the model you chose.

The original answer, citations and Search Suggestions belong together. They are transient and must not be imported into the opportunity database, logged, exported, retagged or used for automated follow-up. Scheduled refresh uses independently authorized sources. Review [Google Cloud service terms](https://cloud.google.com/terms/service-terms) and [grounding documentation](https://docs.cloud.google.com/vertex-ai/generative-ai/docs/grounding/grounding-with-google-search) before activation.

## Operator setup

Research is off until `Ai:Provider` is `gemini` or `vertex`, the two that can search with Google:

- **`gemini`** needs a key of Google's Gemini API in `Ai:ApiKey`.
- **`vertex`** needs a Google Cloud project with the Vertex AI API, and signs in as the server's own Google identity (Application Default Credentials). Give that identity no more than it needs, and prefer workload identity to a key file. For a local install, mount the credentials from outside the checkout.

Check that the model supports Google Search grounding, for `vertex` in your region, and keep request and response logging off. [Shared settings](shared-settings.md#ai) has the provider, project, region and models, and [Configuration](configuration.md#ai) the prices and limits.

Questions and drafts share the workspace's `Ai:DailyRequests` limit, which resets at midnight UTC. Unlimited usage in Accounts removes this daily limit. Provider quotas still apply.

**A search prompt may trigger several billable queries.** The grounding API cannot guarantee a per-prompt query limit. If the selected deployment cannot enforce the configured exposure independently, leave research off. Budget alerts alone do not enforce a limit. A question first reserves the most it can use in Accounts, for tokens and for searches, and then pays only for what Google reported.

## An optional purchase

To sell web research separately in the marketplace of Accounts, set `Commerce:Resources:Research` (Helm `config.commerce.resources.research`) to the resource's key there, such as `web-research`. Without it there is no extra check.

Xygnal then asks Accounts before each question whether the person holds that purchase now, and caches nothing. Roles, the plan, today's questions and usage still apply, and a purchase changes none of them. Someone without it gets 402 `purchase-required` with a link to the offer. When Accounts gives no clear answer, the question gets 503 `accounts-unavailable`. Neither starts a search.

## Models and usage

Each model has three weights, numbers above 0 and at most 1,000: `UsageMultiplier` for input tokens (default 1), `OutputMultiplier` for output tokens, thinking included, and `CachedInputMultiplier` for input tokens the model served from its context cache. The last two default to the model's `UsageMultiplier`. A request counts

(input − cached input) × UsageMultiplier + cached input × CachedInputMultiplier + output × OutputMultiplier

AI token units, rounded up. What the search tool feeds back to the model isn't counted, because Google doesn't charge for it. With every weight at 1, the default, units are plain tokens. To charge each model at cost, set its weights to its token prices divided by the price of one unit: a model whose output costs five times the unit price gets `OutputMultiplier` 5. People see `UsageMultiplier` next to the model's name.

Before contacting Google, a request reserves 3,000 × UsageMultiplier + (MaxTokens − 3,000) × OutputMultiplier units of the chosen model, with no cache discount. A question never counts more than it reserved, in units or searches, even when Google reports more.

## Limits and interrupted requests

When research is refused, the API answers with a problem whose `type` says why ([errors](api.md#errors)):

| Status and type | Meaning |
| --- | --- |
| 402 `usage-limit` | The workspace has no usage left. `links` leads to its usage and to an upgrade. |
| 402 `feature-not-included` | The plan doesn't include AI |
| 402 `purchase-required` | Research is [sold separately](#an-optional-purchase) here, and the person hasn't bought it |
| 404 `feature-disabled` | This installation has no AI, or a provider that can't search the web |
| 422 `invalid-request` | Google declined the question or didn't finish the answer. You aren't charged for it. |
| 429 `rate-limited` | The workspace has used its questions and drafts for the day, you have three of them running, or Google is busy. Nothing was used. |

### Interrupted requests

A question that has started runs to its end even when the browser goes away, for almost three minutes at most. You can lose the answer and still pay for it, so wait before you ask again. Most take under 30 seconds. When Google stays silent for a minute, the question is asked once more. Give a proxy or load balancer in front of the API a timeout of at least 180 seconds, or people lose answers they paid for.

If Google fails, the workspace isn't charged: the reservation is released. The operator still pays Google for anything it did, so compare Google's bill with Accounts now and then.

Xygnal stores only when a question was asked, for the daily limit. A charge that Accounts didn't confirm is kept and sent again by the worker. What a question reserved runs out by itself when its process stops halfway.
