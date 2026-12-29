---
title: Discovery and source controls
description: "Add products and sources, import and correct observations, accept signed first-party feedback and keep source rights in view."
---

## Describe your product

A match is only as good as the description it is compared with. Use words that the people you are looking for would use
themselves. For example:

| Field | Example |
| --- | --- |
| Product name | Queue Lab |
| Who is it for? | Manufacturing engineers who compare production lines |
| What problem does it solve? | Try a layout in a simulation before moving equipment |
| What counts as success? | A manufacturing engineer books a demo |

Change it at any time under **Settings → Products**.

## From sources to matches

From **Sources**, choose the [starter directory](#starter-directory) for communities, events and places to launch, and [follow feeds](#feeds-to-follow) for new posts. **Explore** shows ranked matches, while **Signals** shows individual observations. **Kind** limits both to posts, events, groups, newsletters, podcasts, places to launch or funding. A qualified match says how far it is: **Planned** once it has an open action, **Done** once one is finished, **Missed** when its deadline passed first. When nothing fits, the page says why and what to add. Review the original location before acting. A listed submission deadline can change and a match does not establish permission to contact anyone.

## Starter directory

About 200 places where people meet, read, listen, launch or pay for new projects: groups and forums, newsletters, podcasts, launch sites, funding, and conferences that still accept talks. Each has a note on who it is for and a link to its own site. Xygnal keeps the ones that match your product. They stay until you delete the source, and an event leaves when its call for talks closes, or when it begins if it has none.

A place in the directory hasn't agreed to anything. Read its rules first: many groups don't allow promotion, and most ask you to say that you made what you are showing.

The conferences change every week. Where the installation turns on `Directory:Refresh`, new ones appear on their own. Nothing about you or your product is sent to get them.

## Feeds to follow

**Add a feed** suggests up to six blogs and communities from the directory that fit your product. You can also follow a tag on Stack Overflow, DEV, Mastodon or WordPress.com. Choosing one fills in the form: check the terms of the site before you connect it. Three of the directory's feeds list open grants and competitions. Their posts appear under **Funding and awards**. Any other public RSS or Atom address works too, such as a search or a forum's newest posts.

## Save a page you found

**Add a signal**, the plus sign above every page, keeps something you came across yourself. It always becomes a match, whatever its words. The address is only a reference: Xygnal doesn't open it. Leave out private details of the people you quote.

- **From a computer**: the form's **Add from any page** has a button to drag to your bookmarks bar. Select the part of a page that matters and click it. The form opens with the title, the address and your selection.
- **From an Android phone**: add Xygnal to your [home screen](getting-started.md#on-your-phone). It is then in the share menu of your other apps.
- **From an assistant**: with the `triage` permission it can [add a signal](agents.md) that you found together.

Nothing is saved until you choose **Add signal**. It goes to the workspace you used last.

## Work on a match together

**More → Assign** gives a match to a member of the Team, who gets an email with its title and a link. A
qualified match shows its actions and **People you met here**: contacts that admins added from it. An event or
another listing with a deadline has **Remind me next year**: it adds an action that is due 90 days before the
same date next year.

## Source rights

Each connection belongs to one product in one workspace. Admins and owners can manage connections. Members can add observations and review opportunities. Viewers can save personal filters. Only members can explicitly share filters. A shared filter never changes access to the underlying data.

| Kind | Accepted content | Refresh and retention | Delegated read |
|---|---|---|---|
| `directory` | Built-in list of communities, publications and events, no personal profiles | Read again every week. Delete the source to delete its evidence. | Yes |
| `manual` | Authorized plain text, reference links and dated observations from a workspace member | Local only. Links are never fetched. Withdraw individual records or delete the source. | Yes. Keep private or personal data out of manual records. |
| `feed` | Public RSS or Atom, title, excerpt, source identifier, time and link | Conditional GET. Configure permission for 1–365 days, default 90. | Only with explicit `allowExport` |
| `page` | Authorized public product page, title and plain text excerpt | Same as feed. No scripts or embedded resources are loaded. | Only with explicit `allowExport` |
| `feedback` | Signed, first-party, de-identified feedback | Push only. Same retention as feeds. | Never |

The terms of a source determine what you can copy. For a feed, page or feedback endpoint, set `authorized: true` only after checking retrieval, retention, local analysis and team display rights. Export requires separate permission. If one piece of evidence forbids export, its whole opportunity is hidden from API keys and MCP, and [the workspace's channel](getting-started.md#news-in-slack-or-teams) gets no title or text from it. Calendars, summaries and assignment emails leave out its title and reason, and the titles of the actions for it. [AI matching](#ai-matching) and [AI drafts](delivery.md#drafts-by-ai) say what they send to a model. Web research is separate and cannot populate these records.

A product can have each source once. Adding it again answers 409. Change its name, retention or export permission with `PUT /sources/{id}`. A new retention period starts on the day you set it.

**Pause** stops retrieval and invalidates a pending worker claim. It does not erase evidence. A paused source doesn't count toward the plan's number of sources, and resuming it needs a free place. **Delete** after revocation. On expiry the service hides affected opportunities and the worker removes evidence, revision history and derived drafts. Remaining independent evidence is ranked again. Source IDs, hashed grouping keys and minimal workflow state can remain. A worker must be running for cleanup. A disconnected feed or expired grant cannot be silently renewed.

## Imports and corrections

Use the workspace prefix `/api/workspaces/{slug}`. Submit to `POST /imports` with a product UUID, `format` and `preview: true`. Review `created`, `updated`, `duplicates`, `errors` and the first ten changes. Submit the same payload with `preview: false` to apply valid rows. For a single signal, `opportunityId` is the opportunity that has it. Malformed rows are skipped. Import data is limited to 1 MiB and 250 rows per request. CSV requires a header. JSON requires an array of flat objects. Supply the file contents as a string in `data`. Columns are `title`, `text`, `url`, `deadline` (YYYY-MM-DD), `key` and `withdrawn`. Use `mapping` to read different headers.

```json
{
  "productId": "11111111-1111-4111-8111-111111111111",
  "format": "csv",
  "preview": true,
  "mapping": {"title": "event"},
  "data": "event,key,url,deadline\nSimulation workshop,lab-2027,https://example.org/workshop,2027-01-15"
}
```

For one manual record use `format: "manual"` and set the fields directly. Assign a stable `key` to keep history when the title or location changes. Without a key the importer uses the canonical URL or normalized title. A separate key can corroborate an existing opportunity at the same URL. Submit `withdrawn: true` and the original key to remove the observation. In CSV and JSON, use `true`, `false` or an empty value for this field. Other values flag a row error.

A missing item in a rolling feed does not count as a withdrawal. An Atom tombstone needs a valid `ref` and `when` to remove an entry. HTTP 410 pauses the source and keeps its matches until you delete it or its retention ends. Older updates cannot overwrite a dated entry, even if the latest refresh changed only its timestamp. Changes to a dated entry require a valid timestamp.

Two references to the same conference edition produce one opportunity. Disagreeing deadlines remain visible until a member records the official URL, time zone, rules and deadline. A verified deadline stays open through its listed date in the confirmed time zone. Unverified dates use UTC. A changed record can invalidate verification. Review changes require the current `revision`. A stale revision returns 409. Refresh before trying again. Read prior evidence with `GET /signals/{id}/revisions`.

The ranking compares the subjects of the product profile with the evidence, in any form of a word: "invoicing" matches "invoices". Everyday words such as "small", "find" or "client" never make a match on their own. A match needs two subjects, or one with an everyday word from the profile beside it. When someone asks a question or looks for something, one subject is enough. The rest is archived. An excluded word or phrase matches whole words only, so `AI` doesn't exclude `email`. A post loses 30 points once it is 90 days old. Places and events from the directory don't. Exclusions, passed deadlines and resolved requests take priority. Current calls for proposals, audience matches and independent references can raise a score. The score is a sorting aid, not a probability. Check **All decisions** for archived or unmatched records. Qualifying, dismissing and snoozing never send anything.

## AI matching

Where the installation and the plan include AI, a model reads new posts and picks the ones that fit a product: people who ask for something it does, and places or events where its audience is. The rest is archived. Each pick comes with a short reason and is marked **Judged by AI**. Your exclusions, passed deadlines and resolved requests still take priority, and nothing is ever sent for you.

To teach it, say in the product's settings **What makes a match good**, for example “Only people who ask for help with their own site”. It also follows what you qualify and dismiss.

The AI provider, which the product's settings name, receives the product's name, audience, problem and that rule, the title and first 1,500 characters of posts from feeds, pages and the directory, and the titles of up to 12 such posts that you decided about last. What you type or import, first-party feedback, contacts and accounts are never sent. To do without it, clear **Let AI pick the posts that fit** in the product's settings (`wordsOnly` in the API). Then the ranking above decides, as it does until a post is judged.

It uses the workspace's usage, and the product's settings show about how much. A post is judged once, and again only when it changes or when you change the product's name, audience, problem or rule. When there is no usage left or the day's limit is reached, the page says so, words decide, and the waiting posts are judged later. An answer that fails costs nothing. The [daily matching limit](configuration.md#ai) counts posts submitted in each UTC day across the workspace. Editing or deleting a product, changing the feed or retrying a failed batch does not restore slots. Workspaces with unlimited usage in Accounts are exempt from this limit.

## Signed first-party feedback

Create a source with `POST /sources` using `{"productId":"…","kind":"feedback","authorized":true}`. Keep its one-time hex secret in your server's secret manager. Never place it in a website, URL or browser. Recognize feedback as a team-visible observation only. It does not create a contact or grant outreach permission.

Send `POST /api/feedback/{workspaceId}/{sourceId}` with `Content-Type: application/json`. The body is limited to 16 KiB. Use a stable event UUID per observation. This example prepares the signed headers without sending a request.

```python
import hashlib, hmac, json, os, time, uuid
body = json.dumps({"eventId": str(uuid.uuid4()), "title": "How do I share a simulation?"}).encode()
stamp = str(int(time.time()))
signature = hmac.new(bytes.fromhex(os.environ["FEEDBACK_SECRET"]),
                     stamp.encode() + b"." + body, hashlib.sha256).hexdigest()
headers = {"Content-Type": "application/json", "X-Xygnal-Timestamp": stamp,
           "X-Xygnal-Signature": signature}
```

The timestamp is seconds since the Unix epoch, within five minutes. Same-ID replays of unchanged feedback return 204, conflicting changes return 409. Send at most 600 events a minute from one address. More return 429, and the same event can be sent again a minute later. A 403 means that the source's admin or the plan no longer covers it. Sources shows why. Rotate with `POST /sources/{id}/rotate` and `{"revision":N}`. The old secret stops working. When the account of the admin who connected the source was deleted, its secret is gone too: resuming the source makes a new one and shows it once.

## Worker and troubleshooting

Run `App:Role=worker` alongside an API process or use `all`. Public subscriptions require HTTPS without userinfo, fragment or nonstandard port. An address can have a query, such as a search feed's keywords. Everyone in the workspace can see it, so never use one that contains a private key. Each connection validates every resolved address. Cross-domain redirects, private targets, encoded responses, oversized bodies, XML entities and requests beyond 15 seconds are rejected. The worker fetches at most 1 MiB per pass. The workspace's plan sets the refresh interval.

- **Pending** means a worker has not completed its first pass. Check worker health and outbound HTTPS.
- **Partial** means invalid rows or a feed larger than 250 items. Ask the provider for a bounded feed. Conditional cursors advance only after a clean pass. Backfill gaps manually with permission.
- **Failed** means the worker will retry with backoff and any provider delay. Pausing and resuming preserves a pending retry delay. Verify the endpoint returns plain UTF-8 XML or text.
- **Paused** says why. When a plan covers fewer sources than before, the oldest keep running and the rest pause. Pause one you need less to resume another. When the admin who connected a source loses access, another admin can resume it and takes it over.

A worker claims a two-minute lease for one bounded fetch. It rechecks membership, source version and lease ownership before committing observations and the conditional cursor together. After interruption, another pass may reclaim the source. No external post or email is triggered by a refresh.

See [the directory notice](https://github.com/jagveerllc/xygnal/blob/main/catalog/README.md) for where its entries come from and the license terms.
