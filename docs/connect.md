---
title: Set up your assistant
description: "The steps for ChatGPT, Claude, Gemini, Codex and Claude Code, what to check before you approve, and what to do when a connection stops."
---

An assistant that you connect works in one of your workspaces, as you, with the permissions you give it.
[This app's own page](agents.md) says what it can do here. The steps are the same in every app that you use with your account.

- [Add the connection](#add-the-connection)
- [Approve it](#approve-it)
- [Change or end it](#change-or-end-it)
- [When it doesn't work](#when-it-doesnt-work)
- [Turn it on for an installation](#turn-it-on-for-an-installation)

## Add the connection

In the app, open **Settings**, then **Connect an assistant** (`/connect`), and choose your client. The page has the address or the
command to copy. The address is the app's own, followed by `/mcp`. The examples use `https://xygnal.example.com/mcp`.

| Client | What to do |
| --- | --- |
| **ChatGPT** | In [Plugins](https://chatgpt.com/plugins), choose **+**, then **Add custom MCP server**. Enter a name, paste the address and choose **OAuth**. Read the warning and choose **Create as a plugin** |
| **Claude** | In [Customize → Connectors](https://claude.ai/customize/connectors), choose **+ Add**, then **Add custom connector**. Paste the address, choose **OAuth** with automatic registration (DCR), and connect. In an organization, an owner may have to add it first |
| **Gemini** | On a computer, in [Customize → Connectors](https://gemini.google.com/customize/connectors), choose **+ Custom**. Paste the address, choose **Next**, read the warning and choose **Connect**. If Gemini asks again after you sign in, choose **Connect** once more. Google offers this in English, to adults in the US with a personal account and **History** turned on |
| **Codex** | Run the first command below. If no browser opens, run `codex mcp login xygnal` |
| **Claude Code** | Run the second command below, then open Claude Code and enter `/mcp` to sign in |

```sh
codex mcp add xygnal --url https://xygnal.example.com/mcp
claude mcp add --transport http xygnal https://xygnal.example.com/mcp
```

Your plan with the assistant, or the people who manage it for you, may not allow custom connections. The makers of these clients
rename their menus now and then. When a name here is different from what you see, go by the page in the app.

Any other client needs an [API key](agents.md) in place of these steps.

## Approve it

Your browser opens Accounts, where you sign in as usual.

1. **Check who asks.** Codex and Claude Code appear as **a desktop app**, because Accounts can't tell which program on your computer
   is asking. Go on only if you just started the connection yourself, on this computer.
2. **Choose one workspace.** The assistant sees this one and no other. What it reads goes to the assistant's provider, so choose one
   whose content may go there.
3. **Choose the permissions.** Reading is always included. Everything else starts unselected, and you can leave it that way until
   you need it. A permission that is missing here isn't allowed by your role or the workspace's plan.
4. **Choose how long it lasts.** With **Stay connected for up to 30 days**, the connection ends after 30 days. Without it, it ends
   after ten minutes. It is selected at the start for ChatGPT, Claude and Gemini, but not for a desktop app.

Never paste a password, a sign-in code or an API key into a chat.

## Change or end it

**Connected apps** in Accounts lists your connections with their workspace and permissions. **Manage or revoke access in your
account**, on the page with the steps, leads there.

- **Disconnect** ends a connection at once. What the assistant has already read stays with its provider.
- To give it another workspace or other permissions, connect it again. Switching workspaces in the app changes nothing.
- When your role or the workspace's plan no longer allows a permission, it is marked **Paused**, and works again when it is allowed.

## When it doesn't work

| What happens | What to do |
| --- | --- |
| It asks you to sign in again after a few minutes | Connect it again, with **Stay connected for up to 30 days** |
| It worked for weeks and then stopped | Connect it again. Every connection ends after 30 days |
| Gemini has no **+ Custom** | Look for **Add a custom app** in Gemini's **Settings → Connected Apps**. If that is missing too, Google doesn't offer it for your account yet |
| Accounts says that no workspace is available | Your role or plan doesn't allow assistants here. Try another workspace, or ask an owner of the Team |
| It says that something needs a permission (403 `insufficient-scope`) | Connect it again and select that permission |
| It says to open the app (403 `connection-needs-sign-in`) | Your role or plan changed in Accounts and the app doesn't know yet. Open the app once. The same connection then works |
| It is told to try later (503 `accounts-unavailable`) | Accounts didn't answer. Try again in a minute |
| The page says that this feature is disabled | The people who run this installation have turned it off |

## Turn it on for an installation

Connections are off in a new installation of Accounts. Set `connectors` to `true` in its
[installation file](shared-settings.md#one-file-for-the-whole-installation). Without that file, set `config.connectors.enabled` in the chart
of Accounts, and the address of each app under `config.productLinks.<instance>.appUrl`. An app's MCP address is always that address
followed by `/mcp`.

- The app needs an `https` address. ChatGPT, Claude and Gemini connect from the internet, so they have to reach it from there. Codex and
  Claude Code connect from the person's own computer.
- Your proxy passes `/mcp` and `/.well-known/oauth-protected-resource` on to the API. The app's chart and its web image do that already.
- `Features:mcp` and `Features:connectors` turn this off [in one app](shared-settings.md#features).
