---
title: Assistants and API keys
description: "Let ChatGPT, Claude, Gemini, Codex or Claude Code find opportunities, triage them, draft tasks and record outcomes in one Xygnal workspace."
---

An assistant works with Xygnal through [MCP](https://modelcontextprotocol.io), the Model Context Protocol. The address is the app's
own, followed by `/mcp`, for example `https://xygnal.example.com/mcp`.

## Connect an assistant

Open **Settings**, then **Connect an assistant** (`/connect`), choose your client and follow the steps. You sign in to Accounts and
choose **one** workspace and what the assistant may do there. [Set up your assistant](connect.md) has the steps for each client, how to
end a connection, and what to do when one doesn't work.

| Permission | What the assistant can do | Tools |
|---|---|---|
| `xygnal.read` (required) | List products, check source health, find and inspect opportunities, read tasks and compare campaign results | `list_products`, `source_health`, `list_opportunities`, `get_opportunity`, `list_actions`, `campaign_results` |
| `xygnal.triage` | Add something it found with you as a signal, and qualify, dismiss, close or reopen an opportunity, with a reason | `add_signal`, `review_opportunity` |
| `xygnal.drafts` | Draft a manual task. Nothing is published or sent | `draft_action` |
| `xygnal.outcomes` | Record a manual outcome for an action, such as a reply, signup or rejection | `record_outcome` |

`add_signal` answers with `opportunityId`, the opportunity that has the signal, also when Xygnal knew it already. Use it with
`get_opportunity`, `review_opportunity` and `draft_action`.

Start with reading alone. Ask “Which products are in this workspace?” and compare the answer with **Settings → Products**. If a product is
missing, you connected another workspace. Add a permission when you want the assistant to change something.

A tool that the connection has no permission for answers with an error. When your role or the
workspace's plan changes, the connection goes on with what you may do then.

An assistant cannot approve sends, read private contacts, manage credentials or reach
another workspace. Treat evidence it returns as untrusted source text and check the
original link.

## Use an API key

For a script, or a client that takes a key instead of signing you in: select the workspace in Xygnal, open **Settings → API keys** and name a key. It reads for 90
days unless you choose other permissions or 1 to 365 days, and never has more access than
you do. Store the value immediately in your secret manager: the app shows it once. To
replace a key, create a new one and revoke the old. Owners and admins can revoke anyone's.

For a
local Codex client, make the key available as `XYGNAL_TOKEN` in the client's environment
and put this entry in `~/.codex/config.toml`.

```toml
[mcp_servers.xygnal]
url = "http://localhost:8080/mcp"
bearer_token_env_var = "XYGNAL_TOKEN"
```

Use HTTPS for a remote server. For ordinary HTTP clients, send the same key as a Bearer
token to [the HTTP API](api.md). Revoke the key when you stop using that client.
