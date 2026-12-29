---
title: Workspaces, roles and plans
description: "Who can do what in a Personal or Team workspace, where members and plans are managed, and what a plan limits."
---

Everything in Xygnal belongs to a workspace. You have a Personal workspace of your own and
can belong to any number of Teams. Switch between them in the header.

Accounts keeps the people, Teams, roles and plans of every app. Create a Team, invite
someone, change a role or upgrade there: **Settings → Members** opens the right
page. Changes reach Xygnal within minutes.

## Roles

| Role | Can |
| --- | --- |
| Viewer | Read products, sources, opportunities, actions and results, and create API keys that only read |
| Member | Also add and edit products, review opportunities, draft actions, record outcomes, ask research questions and create API keys that write |
| Admin | Also manage sources, contacts, connected accounts, event keys and [the channel for news](getting-started.md#news-in-slack-or-teams), approve each message, delete products and revoke anyone's API key |
| Owner | The same as an admin here. Owners manage the Team itself in Accounts |

An API key or a connected assistant never has more access than the person who created it,
and never approves messages, reads contacts or manages credentials
([Assistants and API keys](agents.md)).

## When something is missing

- **A product, source or match:** check the workspace in the header, then the product chosen above the list.
- **A page or button:** your role or the plan doesn't include it. The tables here say which.
- **A workspace:** check which account you signed in with, then ask an owner of the Team.
- **Everything, in a new account:** it is still being set up. Try again after a minute.

## Settings

**Settings** in the account menu has everything about you and, below it, about the open workspace. What you change
there is saved at once.

| Page | What it has |
| --- | --- |
| **General** | The theme, dates and numbers, shortcuts of a single key, and the AI model. They follow you to every browser. The first three are the same in every app |
| **API keys**, **Connect an assistant** | [How other programs get in](agents.md) |
| **Account**, **Email** | Your name, sign-in and what you get by email, in Accounts |
| The workspace's **General** | Its name, address and your role. Owners and Admins change it in Accounts |
| **Products** | What the workspace promotes, and [what a good match is](discovery.md) |
| **Connections** | For Owners and Admins: the [accounts that Xygnal can send from](delivery.md) |
| **Channel** | For Owners and Admins: [news in Slack or Teams](getting-started.md#news-in-slack-or-teams) |
| **Plan** | What the plan includes, as below |
| **Export** | For Owners and Admins: [a copy of the workspace](#take-your-work-along) |

## Report a bug

Choose **Report a bug** in the account menu and say what went wrong. Leave out passwords and private data.
On an installation with [Support](self-hosting.md#operator-cutover), the report includes your description,
account identifier and app version. The app skips screenshots and browser logs. Check Support for replies.

On the default Accounts route, review the screenshot and browser logs before sending. You can leave either
out. Replies go to your email address.
If the menu has no reporting option, use the installation's support contact.

## Plans

The workspace's plan in Accounts sets these limits.

| Limit | Counts |
| --- | --- |
| `products` | Products, samples excluded |
| `sources` | Connected sources that run at once. Paused ones, those of a sample product and members' own signals don't count |
| `source_interval_hours` | The shortest time between two refreshes of a source. The starter directory is read once a week on every plan |
| `contacts` | Stored contacts |
| `messages` | Messages sent through connected accounts in a month, posts included. One that is canceled before it goes out doesn't count |
| `events` | Product events accepted in a month |

`ai` turns on drafts, [matching by AI](discovery.md#ai-matching) and [web research](research.md), which use the workspace's
included usage and credit, shared by all apps. `agents` allows [API keys and connected assistants](agents.md). When a limit
stops you, the message links to the upgrade page.

## Take your work along

**Settings → Export** gives owners and admins a ZIP with everything the workspace holds: products, sources, matches with your
decisions, actions with their text and pictures, campaigns, results and contacts. Each kind is a CSV file that opens in a
spreadsheet, and `README.txt` says what is in which. Matches from sources that [only allow internal
use](discovery.md#source-rights) come without their title, text and link, and so do the reasons of their reviews and the text and
pictures of their actions. Connected accounts and keys aren't in it.

The file has your contacts in it, so protect it as personal data. API keys and assistants can't download it.

## Deleted accounts and Teams

Deleting an account in Accounts deletes its Personal workspace and its API keys here. What
the person added to a Team stays with the Team. Deleting a Team deletes everything it
stored here. Both take a few minutes and can't be undone, so [export the work](#take-your-work-along) first.
