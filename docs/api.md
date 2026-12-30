---
title: HTTP API and errors
description: "Call the HTTP API with a workspace API key, retry writes safely and handle errors."
---

The HTTP API and the MCP server take the same [API key](agents.md#use-an-api-key), for one workspace. Pass it as a bearer token and never include it in a URL. Use TLS outside localhost. The API publishes its schema at `/openapi/v1.json`. The examples assume you have supplied `XYGNAL_KEY` through your shell’s secret manager.

```sh
export BASE=http://localhost:8080/api/workspaces/your-workspace
curl -fsS -H "Authorization: Bearer $XYGNAL_KEY" "$BASE/products"
curl -fsS -H "Authorization: Bearer $XYGNAL_KEY" "$BASE/opportunities?status=active&limit=10"
```

Use the workspace's name from the address bar, after `/w/`. The first request answers with the products,
`{ "items": [], "nextCursor": null }` in an empty workspace. With `401` the key is wrong, expired or revoked. With `404` it belongs to another workspace, or the person who
created it has left this one. The [table of errors](#errors) has the rest.

| Permission | Workspace HTTP routes | MCP tools |
| --- | --- | --- |
| read | GET /products, /sources, /signals, /opportunities, /opportunities/{id}, /actions, /actions/{id}, /campaigns, /analytics | list_products, source_health, list_opportunities, get_opportunity, list_actions, campaign_results |
| triage | POST /imports, POST /opportunities/{id}/review | add_signal, review_opportunity |
| drafts | POST /actions, PUT /actions/{id} for manual drafts | draft_action |
| outcomes | POST /outcomes | record_outcome |

## Change something

Delegated HTTP writes accept up to 256 KiB. Use a fresh UUID in the `Idempotency-Key` header for each delegated HTTP mutation. Keep the exact same key, URL and JSON bytes for transport retries. An exact replay returns a receipt identifying the request. A changed request with the same ID returns a conflict. For an outcome, use that UUID as the body's `idempotencyKey` as well. MCP tools take the UUID in their arguments.

## Lists and fields

Every list in the table answers with `items` and `nextCursor`. Pass that as `cursor`, with the same other parameters, to get the next page. It is null on the last one. `limit` says how many to send, from 1 to 100, and is 50 without it.

`GET /analytics` returns one [report](measurement.md). Filter by `productId` or `campaignId` and pass `from` (inclusive) and `to` (exclusive) as timestamps with an offset, such as `2027-01-01T00:00:00Z`. The window defaults to the 30 days ending now and can span up to 367 days.

`GET /signals` and `GET /opportunities` both accept `productId` to filter by product and `q` to search.

`GET /opportunities` takes a `status`: `active`, `new` (without a decision, and not recommended for the archive), `qualified`, `waiting` (qualified, without an action), `due` (a deadline in the next 14 days), `snoozed`, `dismissed` or `closed`. Without it, all are listed. `kind` limits the list to `post`, `event`, `group`, `newsletter`, `podcast`, `launch` or `funding`, also in `GET /signals`. An opportunity's own `kind` is null for a post. `GET /actions` takes `productId`, `opportunityId`, `campaignId`, `mine=true` and a `status`: `open` or `closed`, or `todo` for what is open and yours or nobody's. Open ones come in the order they are due, the others with the latest change first. Actions have `minutes`, how long they took, and campaigns `launchOn`, the day of the launch they plan. A qualified opportunity's `progress` is `planned`, `done` or `missed`, and null when nothing is planned yet.

```sh
# Fill in an opportunity ID and its latest revision after inspecting the evidence.
curl -fsS -H "Authorization: Bearer $XYGNAL_KEY" -H 'Content-Type: application/json' \
  -H "Idempotency-Key: $REQUEST_ID" \
  -d '{"revision":1,"decision":"qualify","reason":"The workshop accepts live demos."}' \
  "$BASE/opportunities/$OPPORTUNITY_ID/review"
```

`ownerId` of an opportunity or action is a member's ID, or null. The people signed in to the app get the names from `GET /members`, which no key can read. An action that an assistant adds with `draft_action` belongs to the person who connected it.

On a stale revision, refresh the record and review the change. Treat imported material as untrusted. Keep credentials, contact details and unapproved source excerpts out of assistant prompts. Assistants cannot manage credentials, approve publication, send messages or run paid web research. Campaign reporting distinguishes manual results from verified events.

## Errors

Every error is `application/problem+json` ([RFC 9457](https://www.rfc-editor.org/rfc/rfc9457)) with `type`, `title`, `status` and `detail`. `detail` is written for people. Branch on `type`, which stays the same between releases. `code` is the same as `type`.

```json
{
  "type": "limit-reached",
  "title": "Limit reached",
  "status": 402,
  "detail": "This workspace has reached its limit of 1 product. Delete one or upgrade.",
  "code": "limit-reached",
  "limit": "products",
  "max": 1,
  "links": { "upgrade": "https://accounts.example.com/plans?product=xygnal" }
}
```

| Type | Status | Meaning | Extra members |
| --- | --- | --- | --- |
| `limit-reached` | 402 | A limit of the workspace's plan | `limit`, `max` |
| `feature-not-included` | 402 | The plan doesn't have this feature | `feature` |
| `usage-limit` | 402 | The workspace has used what it had | |
| `purchase-required` | 402 | Web research is sold on its own here, and the person hasn't bought it. `links.upgrade` opens the offer. | |
| `product-not-included` | 403 | The workspace doesn't have Xygnal | |
| `insufficient-scope` | 403 | The key or connection doesn't have the permission. `scope` is empty when only a person can do this. | `scope` |
| `account-not-ready` | 403 | A new account is still being set up. Try again shortly. | |
| `account-deleted` | 403 | The account was deleted | |
| `usage-forbidden` | 403 | The person's role can't use what is charged | |
| `feature-disabled` | 404 | This installation has turned the feature off, such as API keys or AI | |
| `too-many-api-keys` | 409 | You have 20 keys in this workspace. Revoke one first | |
| `action-exists` | 409 | The same action is open already. Change that one, or give this one another title | |
| `connect-again` | 409 | A connected account no longer works. An admin has to connect it again under Settings → Connections. | |
| `scope-not-allowed` | 422 | Your role can't give a key this permission | `scope` |
| `rate-limited` | 429 | Too many requests. A `Retry-After` header says how long to wait. | `retryAfter` in seconds |
| `accounts-unavailable` | 503 | Accounts can't be reached, so the account, the key or the purchase can't be checked | |
| `usage-unavailable` | 503 | Usage can't be checked. Nothing was started. | |

Other errors use the general type for their status: `invalid-request` (400, 422), `unauthorized` (401), `forbidden` (403), `not-found` (404), `method-not-allowed` (405), `conflict` (409), `gone` (410), `too-large` (413), `unsupported-media-type` (415), `rate-limited` (429), `internal-error` (500), `upstream-error` (502) and `unavailable` (503). A resource you may not see is `not-found`. An `invalid-request` can list the wrong members of the body in `errors`.

`links` holds pages in Accounts that help with the problem, such as `upgrade`, `usage` or `account`.

## Posts to your own server

An admin can choose **My own server** under [Post to a channel](getting-started.md#news-in-slack-or-teams). It gets a
`POST` with JSON for each piece of news, signed as [Standard Webhooks](https://www.standardwebhooks.com) describes. The page
shows the secret to check the signature with.

```json
{
  "type": "match.found",
  "timestamp": "2026-12-22T16:00:00Z",
  "data": {
    "text": "New match: Which tool do you use for invoices?",
    "url": "https://xygnal.example.org/w/studio/explore?id=…",
    "place": "Billsy · Studio",
    "detail": "They ask for a tool like yours.",
    "item": { "matchId": "…", "productId": "…", "link": "https://forum.example.org/t/1", "deadline": "2027-01-15" }
  }
}
```

| `type` | `item` |
| --- | --- |
| `match.found` | `matchId`, `productId`, `link` and `deadline`, or `productId` and `more` for the post that counts the rest |
| `match.deadline` | `matchId`, `productId`, `link` and `deadline` |
| `action.review` | `actionId` and `productId` |
| `source.stopped` | `sourceId` and `productId` |

What is empty is left out, also `detail` and `link` of a source for internal use only. The same post can come twice, with the same
`webhook-id`. Without an answer in the 200s it is tried again for about 17 hours, and the answer 410 turns the channel off.
Text from posts is untrusted.

## Limits and changes

A key may send 60 requests a minute, and all keys and assistants of one person together 120, unless the installation chose [other limits](shared-settings.md#server). When the person's role or plan changes, or they leave the workspace, their keys follow within ten minutes.
