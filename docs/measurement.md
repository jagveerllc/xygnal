---
title: Campaigns, events and contacts
description: "Record results, compare campaigns over time, accept signed events from your own product and handle contact data with consent."
---

Campaign reports use the results and events described here. They work even when
[Google Analytics](self-hosting.md#google-analytics) is off. Enabling it does not forward these results to Google.

## Compare outcomes

When an action is done, use **Record a result** on it, on its match in **Explore** or under **Campaigns** to enter a reply, acceptance, activation or sale. Say when it happened and add a note. Time in minutes and spend in USD are optional. Leave out the minutes you already entered with **Mark as done**, or with another result. Refunds use positive amounts and subtract from net sales. For example, when an organizer accepts a workshop proposal that took you 30 minutes and no ads, record one acceptance, 30 minutes and no spend. Opening a draft, following a link or approving a post does not count as a result.

**Correct** changes a result and **Remove** takes it out of the reports. Either way the page keeps what it said before and when that changed. Only people can do this, not API keys or assistants.

A campaign groups actions around one goal. The report leads with what there is: results recorded by hand, and verified activity once a product reports it.

**Delete** removes a campaign and its links. Its actions stay with their results, and the links still open the website, but later visits count for no campaign. While one of its messages is being sent, wait a few minutes.

Manual entries and signed activity are separate. Compare them over the same time window before drawing conclusions. Manual results are estimates and can overlap signed events. A verified event means the product reported it using its signing key. A campaign association does not prove causality. Reports include aggregate totals for restricted actions but hide their IDs. You can record a result only for an action you can access.

- Reports default to the previous 30 days. The API accepts UTC `from` inclusive and `to` exclusive, up to 366 days. Select a sample product explicitly to see its activity. Portfolio totals exclude samples.
- Add a product’s registered HTTPS website, select a real campaign and choose **Get link**. The link sends visitors straight to the registered origin’s home page with an opaque `?xygnal=` reference. Use one link per campaign or non-personal action. Never retag Gemini results or include personal identifiers.
- A click alone records nothing. With permission, your first-party site can retain the code and observed time. Associate those with a milestone in the next 30 days. Xygnal reports last eligible touch and shows first-touch activations separately. Missing references are direct. Unrecognized, expired and disabled references have unknown attribution.
- **Stop tracking** disables future attribution to that reference. The link still opens the website. Past results remain in the report.

## See what worked

**Campaigns → Report** covers this month, last month, the last 90 days or the last 12 months, for one product or all of them. It lists what was done in that time with its results, and adds up both by product and by kind of place, such as newsletters, events or communities. Once two kinds have time on them, it says which one brought the most good results for the time: replies, acceptances, signups, activations and sales. Enter the minutes when you mark an action as done to make that comparison possible. A handful of results is a hint, not proof.

An action counts in the period in which it was finished, and a result in the period in which it happened. **Print or save as PDF** makes a clean copy for a client or a colleague, and **Download CSV** a file for a spreadsheet. Neither has your notes or says who a message went to: an action for a contact is only **Message to a contact**. An action for a match from a source [for internal use only](discovery.md#source-rights) has no title and no link there either.

With more than one product, **Today** also shows how many new matches, deadlines, unplanned matches and open actions each product has.

## Plan a launch

Open a campaign and choose **Plan a launch**. Pick the day and the places that should hear of it, from the matches that have no action yet. Each one becomes an action that you own:

| Kind of place | Due |
|---|---|
| Podcasts | 4 weeks before |
| Newsletters | 3 weeks before |
| Places to launch, communities | On the day |

Nothing is due after a place's own deadline or in the past, so with little time left the first pitches are due tomorrow. The message starts with your product's **Facts for drafts**, or with [a first version by AI](delivery.md#drafts-by-ai) if you tick the box. Nothing is sent. The campaign lists its actions in the order they are due. When the day changes, the due dates of the open ones move along, except for messages through a connected account.

## Connect a server

Owners and admins can open **Campaigns → Verified events** for a product to issue or rotate its write-only key. Store the secret once in a server-side secrets manager. Use different keys for each product and environment. Rotation invalidates the old secret. Revocation or loss of admin access stops intake. Neither assistant tokens nor normal workspace API keys can submit verified milestones.

Include `Z` or a numeric offset such as `+02:00` on every timestamp. Send a UTF-8 JSON object to `POST /api/v1/events` with a maximum of 4096 bytes. The product and workspace come from the key. The server rejects unknown properties. Use a durable random UUID per logical event. Never send account identifiers, raw URLs, emails or content.

| Field | Meaning |
|---|---|
| `eventId`, `kind`, `occurredAt`, `consent` | UUID, one of `visit`, `signup`, `activation`, `sale`, `refund`, an ISO 8601 timestamp with a UTC offset, and the boolean `true`. Verify consent at the source. Events can arrive up to 90 days late. |
| `reference`, `touchedAt` | Optional 32-character campaign code and observed time. Send both or neither. |
| `firstReference`, `firstTouchedAt` | Optional earlier pair when the last pair is present. |
| `amountCents`, `currency` | For sales and refunds only. Positive integer cents, currency `USD`. |
| `saleId` | Required for a refund. Use the original sale’s event ID. Refunds inherit attribution. Submit the sale first. Partial refunds cannot exceed the remaining balance. |

The timestamp header is Unix seconds within five minutes of the server clock. Sign the ASCII timestamp, a single period and the exact body bytes using HMAC-SHA256. Use the displayed secret as UTF-8 text and encode the signature in hex. Each retry uses a fresh timestamp and signature with the same event ID and payload.

### Node.js example

Call this server-side function with a consented outbox record after verifying the milestone in your own product.

```js
import { createHmac } from 'node:crypto';

export async function sendActivation(record) {
  if (record.measurementConsent !== true) return;
  const body = JSON.stringify({
    eventId: record.eventId,
    occurredAt: record.occurredAt,
    kind: 'activation',
    consent: true,
    reference: record.reference,
    touchedAt: record.touchedAt,
  });
  const timestamp = String(Math.floor(Date.now() / 1000));
  const signature = createHmac('sha256', process.env.XYGNAL_SECRET)
    .update(timestamp + '.').update(body).digest('hex');
  return fetch(new URL('/api/v1/events', process.env.XYGNAL_ORIGIN), {
    method: 'POST', redirect: 'error', signal: AbortSignal.timeout(4000),
    headers: {
      'Content-Type': 'application/json',
      'X-Xygnal-Key': process.env.XYGNAL_KEY_ID,
      'X-Xygnal-Timestamp': timestamp,
      'X-Xygnal-Signature': signature,
    },
    body,
  });
}
```

A 200 response with `duplicate: true` is a successful replay. A 409 indicates a conflicting ID, missing sale or invalid refund. Resolve conflicts before retrying. A 402 `limit-reached` means that the plan's product events for this month are used up. Back off on 429 and transient failures. Recheck consent before retrying. Keep secret values, payloads and full URLs out of logs.

## Optional product event pilot

The pilot is off by default. On a participating **product API**, set `Xygnal__Enabled=true`, `Xygnal__Endpoint=https://your-instance.example/api/v1/events`, `Xygnal__KeyId` and `Xygnal__Secret`. Configure a separate key for each product.

A consenting first-party landing page can hand off `xygnal`, `xygnalAt` (Unix seconds) and `xygnalConsent=1` to the product within 30 minutes. The app requests confirmation independently. Only after approval does the tab keep the reference across sign-in. It lasts for that session, up to 30 days. The user can stop measurement at any time before submission.

The signed-in product verifies a first milestone against its own records, such as a first published project. It never counts what only the browser says. Only code, timing, consent and the opaque event ID are sent. The pilot is best effort while the tab is active. Closing the tab can prevent attribution. Use a consent-aware durable outbox when completeness matters.

## Contact data

Only owners and admins can view, export or change contact records, and only in the web app.

Keep one record per product and email. Record the first-party source, stage, owner and next follow-up. The owner is another admin of the workspace or you. **Add a contact** on a match keeps where you met: the contact shows the match, and the match shows the people. A stage such as **Activated** conveys no marketing permission. Record explicit opt-in and when and how it was obtained. Contacts do not automatically link to event data. Public posts and signed milestones never create contacts.

- **Import a file** adds up to 250 people from a CSV file with a header row. `name`, `email` and `source` are required. `stage` is `interested`, `evaluating`, `activated` or `closed`. `permission` says when and how someone opted into marketing emails: leave it empty for everyone who didn't. You see a preview first, people you already have are skipped, and nobody who opted out gets permission back this way. Rows with a mistake are listed: correct them in the file and choose it again. If the file has more new people than your plan has room for, nobody is added.
- **Search** looks in names, addresses and sources.
- **Edit** corrects the record. Changing the address clears email permission and cancels pending messages.
- **Record opt-out** cancels pending outreach. It counts for every product in the workspace, also for those you add later. A recipient can also unsubscribe by POST through the one-click link. A GET only shows the confirmation page. Keep unsubscribe URLs out of logs. Links issued with address protection stay valid for the original address after correction or erasure. They have no time limit. After a change of the [signing secret](self-hosting.md#the-signing-secret), keep the one from before for them. Previously suppressed addresses cannot opt back in through imports. Fresh permission requires a separate recorded choice on the contact. It counts for that contact only: the opt-out stays for your other products, and for anyone you add or import with that address. Provider complaints and bounces remain suppressed.
- **Export JSON** downloads that contact and its journal. Protect this file as personal data. **Erase** removes the record and history and clears linked outreach content. A digest of the address survives, also after its product is deleted, so a new import cannot silently restore delivery. Erasure cannot retract a message already transmitted.
- Operators can set `Growth__ContactRetentionDays` (1–3650 days since the last contact update) and `Growth__EventRetentionDays` (91–3650 days since a milestone). Both default to zero, which disables automatic erasure. A worker checks every ten minutes in bounded batches. Set durations deliberately and align backup expiry. Once the original sale expires, a refund can no longer be matched to it.
