---
title: Actions and connected delivery
description: "Plan actions, hand them off by hand or send them through a connected account after a person approves the exact message."
---

Use **Actions → New action** for a task, or start from an opportunity. Pick a product, campaign, owner and due date. Dates are reminders and estimated cost is for planning.

In a Team the owner is one of its members, and starts as you. If you choose someone else, they get an email with the task's title and a link, from Accounts, where each person decides which emails they get. **Assigned to me** shows your own. Only admins can own an action for a contact, and that email leaves out who it is about. An action for a match from a source [for internal use only](discovery.md#source-rights) isn't named either. Someone appears in the list once they have opened Xygnal.

## Your calendar

**Actions → Calendar** makes an address that you can subscribe to in Google Calendar, Outlook or Apple Calendar. It shows the deadlines of matches you qualified and the due dates of open actions: yours, and those that nobody has taken. It covers one workspace, and your calendar app decides how often it looks for changes.

The address works without signing in, so treat it like a password. For the same reason an action for a contact appears without its title, and so do matches from sources [for internal use only](discovery.md#source-rights) and their actions. It is shown once. **Make a new address** replaces it, and **Turn it off** stops it. It also stops when you leave the workspace.

## Manual handoffs

A manual action works without credentials. Drafted from a match, it starts with your review notes, the link and the deadline. Open the destination yourself, do it, then choose **Mark as done** and say what you did and how long it took if you like. Opening the link never marks it done. In a Team, someone submits the draft for review and marks it ready first. In a Personal workspace nobody else reviews, so that is one step. Then [record what came of it](measurement.md#compare-outcomes).

Editors and hosts often miss a first message. **Follow up in a week**, on a finished action for a match, starts the next one with its due date set. **Add this product’s facts** puts the facts from the product's settings below your text.

Reddit stays manual. Check community rules, required flair, title, format and disclosure before posting. There are no Reddit API reads or writes. Written commercial authorization, a data agreement and approval for the specific workflow are prerequisites to adding them.

## Drafts by AI

Where the installation and the plan include AI, an action for a match has **Draft with AI**. A model writes a first version that fits the kind of match: an answer to a question, a proposal for a talk, an email to the editor of a newsletter or the hosts of a podcast, a first message to a community, an entry for a launch, or the core of an application. Say in a few words what it should mention, if you like. It says openly that you made the product, and it leaves a gap in [brackets] for what it doesn't know. Tell it who you are and what you have to show under **Facts for drafts** in the product's settings.

A draft is text in the form and nothing else. It isn't saved until you save the action, and nothing is sent. Check its facts, follow the rules of the place and make it sound like you.

For a draft the AI provider, which the form names, receives the match's title, first 3,000 characters and deadline, the product's name, website, audience, problem and facts for drafts, and your note. For **Fill in from the website** it receives the public text of the page whose address you entered. Matches from [first-party feedback](discovery.md#signed-first-party-feedback) can't be drafted from, and contacts and accounts are never sent. The page shows the most a draft can take from the workspace's usage. A draft can take up to three minutes, depending on the model. One that fails costs nothing. Drafts and [research questions](research.md) share a [daily limit](configuration.md#ai) that resets at midnight UTC. Workspaces with unlimited usage in Accounts are exempt.

## Connected delivery

An installation decides which channels it offers. If yours is missing, use a [manual handoff](#manual-handoffs).

### Approval and recovery

Only a signed-in owner or administrator can connect an account and dispatch. Sample projects, API keys and connected assistants cannot send. A connection belongs to a single product and workspace. Connecting an account never approves a delivery. Disconnecting erases its publishing credential, cancels pending actions, and keeps a verification-only Resend secret for delayed events. It ends the access at X. Revoke the credentials of the other providers there as well.

1. Check [what you may send](privacy.md#before-contacting-anyone). Then select a connection in a new action, enter the final text and submit for review.
2. Review the author and destination, audience, links, media, alt text, disclosure, expense estimate and timing. Email requires one opted-in contact and includes the exact unsubscribe link. Preview expires after ten minutes.
3. Approve. That queues one immediate attempt and consumes one monthly message slot. If a draft changes, review it again.

There are no scheduled sends. A queued approval expires after thirty minutes or at the UTC month boundary, whichever comes first. A cancellation before dispatch stops the action. Once submission has started the provider may already have it.

**When a provider refuses a message, nothing was sent.** The action shows its reason, such as a plan that doesn't include publishing. Put that right and write a new action.

**When a delivery is uncertain, check the destination first.** A missing response, worker interruption or stale in-flight job is never retried automatically. Verify provider records and record a manual check before considering a new draft. Accepted email does not imply delivery. Verified Resend events update status and suppress bounces and complaints. If you record a manual check after a timeout, a later verified callback can still confirm the outcome and cancel pending email to a suppressed address.

The worker rechecks the approver, credential owner, current authority, monthly allowance, provider access, source, exact payload and recipient consent. Caxadia and Resend receive a unique idempotency key. Approval, revision, usage and queue state commit together.

### Operator setup

Connected delivery starts off. It needs an HTTPS public origin in `App:PublicUrl`, a [signing secret](self-hosting.md#the-signing-secret) and a running worker. Use a secrets manager for operator credentials. Do not log request bodies, access tokens, OAuth callback queries, media URLs or unsubscribe URLs at proxies or in traces.

Set `Delivery:Enabled=true` and enable only the channels you have reviewed and tested. [Configuration](configuration.md#connected-delivery) lists the settings. Both per-channel and global switches are checked before dispatch. They do not revoke credentials at the provider.

| Channel | Requirements and supported actions |
| --- | --- |
| Caxadia | Set `Delivery:Caxadia:Enabled` and `Delivery:Caxadia:Origin`, the HTTPS origin of an instance you trust, with Caxadia 4.0.0 or newer. Under **Settings → Connections**, enter one workspace API key with read and optional post permission. The server resolves the author via `GET /api/workspaces`. A key that may not write posts connects read-only. Both apps must use the same workspace in Accounts. Team replies require a parent in the same Caxadia workspace, including posts by a Team agent. All replies must match the parent’s audience. You can view replies only to the connected account’s published posts. |
| Resend | Set `Delivery:Resend:Enabled`. Pin `Delivery:Resend:Senders:{workspace-guid}:{product-guid}` to one verified sender email. Use a dedicated sending-only credential restricted to its verified domain. Never reuse sign-in or transactional mail keys. Create the webhook at the URL shown before connecting and enter its signing secret. Subscribe to sent, delivered, bounced, complained, suppressed and failed events. Test signatures and suppression before real use. |
| Instagram | Set `Delivery:Instagram:Enabled` and `Delivery:Instagram:AdvancedAccess` only after approval. Use Instagram Login for a professional account, with `instagram_business_basic` and `instagram_business_content_publish`. Supply an upright JPEG up to 4 MiB, 320–1440 pixels wide and aspect ratio 4:5 to 1.91:1. Include caption and alt text. The backend decodes and re-encodes the image before preview. Only these bytes can be fetched using an opaque temporary URL during dispatch. Successful container creation is insufficient. Publication must return a media ID. |
| X | Set `Delivery:X:Enabled` and `Delivery:X:CostApproved` after reviewing charges. Use OAuth user context with `users.read tweet.read tweet.write offline.access`. Only original public posts are supported. No mention monitoring, automated replies or direct messages. |
| LinkedIn | Set `Delivery:LinkedIn:Enabled`. Request `openid profile w_member_social` for public member posts. Organization posts, member-data enrichment and shared LinkedIn feeds are unavailable. |

Instagram, X and LinkedIn additionally need `Delivery:{channel}:ClientId` and `Delivery:{channel}:ClientSecret` from the registered OAuth application. Register the exact HTTPS callback at your public origin followed by `/api/delivery/oauth/instagram`, `/api/delivery/oauth/x` or `/api/delivery/oauth/linkedin`. The operator must have access to the requested provider products. Sign in from the same browser that started the connection. The browser challenge expires in ten minutes. Xygnal renews the access of X and Instagram until the day you selected, as long as Instagram is used once in 60 days. LinkedIn asks for a new sign-in after 60 days. When a provider ends the access, the account shows **Not connected any more**. Choose **Connect again** and sign in to the same account: drafts keep it, and pending approvals have to be given again. For operators that distribute their own OAuth tokens, `Delivery:AllowUserTokens=true` separately allows manual import of official user access tokens. Imported grants must be verified against provider scopes and lifetime by the operator.

### Operator check

Run `dotnet test backend/Xygnal.Tests --filter FullyQualifiedName~DeliveryTests` against fixtures. Use controlled test accounts to verify each enabled connection, revocation, provider policy and callbacks before allowing real sends. Set a channel switch or global delivery switch to false and restart API and workers to pause publication. During an incident revoke suspected provider credentials immediately, inspect uncertain deliveries manually, and review in-flight attempts before re-enabling. Database restoration can restore old queued records. Keep delivery off until those records are reviewed against the provider.
