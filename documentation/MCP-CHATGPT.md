# Connect HeishaMon Cockpit to the ChatGPT app

Updated: **30 November 2026**. Provider documentation and Cockpit source have been
checked; an actual ChatGPT account connection has not yet been tested.
The separate local **Codex** connection has been tested successfully, including
OAuth and both system/snapshot read calls. Follow the [tested Codex guide](MCP-CODEX.md)
for fixed callback-port configuration; this does not establish ChatGPT cloud compatibility.

There are two separate connection paths:

| Surface | Connection | Suitable for |
| --- | --- | --- |
| Current desktop app with **Settings > MCP servers** | Direct Streamable HTTP from the local host | Cockpit reachable on the same computer or LAN |
| ChatGPT web, custom plugins | Cloud connection | Public HTTPS or a separately configured supported tunnel |

OpenAI documents direct MCP configuration in the current desktop app and shared
configuration with Codex CLI on the same host. Older app versions may not expose
this interface.
[Source: desktop MCP](https://learn.chatgpt.com/docs/extend/mcp)

## A. Direct desktop connection

### Prepare Cockpit

As admin, open **Settings > MCP**, enable the server and save. Leave writes off
initially. Copy the displayed MCP URL. It must be reachable from the local executing
host and match `Mcp:PublicUrl` exactly. For LAN access, verify HTTPS and certificate
trust in the actual client. HTTP is accepted only in the explicitly permitted
isolated loopback configuration.

Use a separate client ID, `chatgpt-desktop`. Do not use a cloud callback URL for
this surface: local OAuth login uses its own loopback callback.

### Configure the client ID and callback

The app offers Streamable HTTP under **Settings > MCP servers > Add server**.
After saving and restarting, choose **Authenticate** when required. For Cockpit's
mandatory registered client ID, the shared local Codex configuration can be used.
If the app has no suitable fields and the matching Codex CLI is installed on the
**same host**:
[Source: desktop and local OAuth configuration](https://learn.chatgpt.com/docs/extend/mcp)

```powershell
codex mcp add heishamon --url https://cockpit.example/mcp --oauth-client-id chatgpt-desktop
```

Replace the domain/port with the displayed Cockpit URL. Copy the exact **OAuth
callback URL** printed by the command. Register it in Cockpit:

| Field | Value |
| --- | --- |
| Client ID | `chatgpt-desktop` |
| Display name | `ChatGPT Desktop – HeishaMon Cockpit` |
| Redirect URL | The exact local callback URL printed by the command |

Callback selection depends on server metadata and host configuration. A guessed
example address or port is not a substitute.

For a portless loopback callback, also configure a matching fixed listener port;
otherwise Codex can send a temporary port that Cockpit rejects. See the
[tested callback configuration](MCP-CODEX.md#register-and-configure-codex).

For the first login, request reads only:

```powershell
codex mcp login heishamon --scopes cockpit.read,offline_access
```

These CLI options, callback rules and scope selection are officially documented.
If the CLI is unavailable or the installed version rejects these options, check
the host version first. Do not switch to automatic registration or anonymous login.
[Source: OAuth client and scopes](https://learn.chatgpt.com/docs/extend/mcp)

`--scopes` applies to this login. For subsequent logins, add
`scopes = ["cockpit.read", "offline_access"]` directly inside the existing
`[mcp_servers.heishamon]` section in local `config.toml`. Preserve other contents
and the generated `[mcp_servers.heishamon.oauth]` section; do not create duplicate
TOML sections. Keep this private host configuration out of version control.

### Use the connection

Sign in with your Cockpit account in the browser and approve the scopes. Restart
or reload MCP configuration in the desktop app. Choose **Authenticate** if another
login is required. In the relevant desktop interface, `/mcp` shows connection status.
[Source: desktop MCP](https://learn.chatgpt.com/docs/extend/mcp)

Test prompt:

> Use HeishaMon MCP. Read get_system and get_snapshot and explain how fresh the
> readings are. Do not prepare or execute changes.

Local tools do not automatically become available in cloud sessions or on another
computer. For another executing host, check connectivity, registration and login
there as well.

## B. Cloud connection as a custom ChatGPT plugin

### Requirements

The current web interface adds custom MCP connections through **Plugins**.
Account/workspace permissions still apply. The current interface asks for risk
acknowledgement for each connection instead of a separate Developer Mode switch.
If menus are missing, check availability for your account or workspace.
[Source: OpenAI setup guide](https://help.openai.com/en/articles/12584461-connecting-custom-mcp-servers-in-chatgpt)

Cockpit must be reachable by the cloud client. Entering `localhost` or a private
LAN address is insufficient. A direct connection needs publicly reachable, trusted
HTTPS matching `Mcp:PublicUrl`. A **Secure MCP Tunnel** is a separate transport;
this Cockpit version does not create one. Do not assume a tunnel already exists.

### Register the OAuth client and plugin

1. In ChatGPT, open **Plugins > + > Add custom MCP server**.
2. Enter `HeishaMon Cockpit` and the displayed MCP URL.
3. Choose **OAuth** with static client ID `chatgpt-cloud`. Leave the secret empty:
   Cockpit supports public PKCE clients, not confidential clients.
4. Copy the **exact redirect URL** from the connection/management details. If it
   appears only after creation, leave login pending, register it in Cockpit, then
   retry the connection.
5. Save this registration in Cockpit:

   | Field | Value |
   | --- | --- |
   | Client ID | `chatgpt-cloud` |
   | Display name | `ChatGPT Cloud – HeishaMon Cockpit` |
   | Redirect URL | The exact URL displayed for this ChatGPT connection |

6. In ChatGPT, acknowledge the risk warning, create and install the plugin. Sign
   in with the Cockpit account in the browser and approve the appropriate scopes.

Setup supports static OAuth credentials. Production callbacks may be specific to
the connection; do not blindly use an old example. If the actual interface requires
a secret or cannot use a public client with a supplied ID, it is incompatible with
this server registration. Do not invent a placeholder secret.
[Sources: plugin connection](https://developers.openai.com/api/docs/guides/custom-mcp-server),
[OAuth and callbacks](https://developers.openai.com/plugins/build/auth)

The server supports neither DCR nor CIMD, so do not select those automatic
registration methods. Accepted scopes are `cockpit.read`, optionally
`cockpit.control`, `cockpit.settings` and `offline_access`. If all Cockpit scopes
are requested automatically, an admin account is needed; a reader cannot approve
the additional rights. See [scope pitfalls](MCP.md#client-registration-and-scope-pitfalls).

### Test in chat

Select the installed plugin using `@` and give the read-only test prompt above.
Refresh app/plugin details after the available tool set changes.
[Source: using ChatGPT tools](https://developers.openai.com/api/docs/guides/custom-mcp-server)

## Optional writes for either connection

As Cockpit admin, enable **Allow MCP write access** and save. The multilingual
risk warning remains visible. The client also needs `cockpit.control` and a
writer/admin account; settings need `cockpit.settings` and an admin account.
After read-only consent, authenticate again with appropriate scopes. For local CLI:

```powershell
codex mcp login heishamon --scopes cockpit.read,cockpit.control,offline_access
```

For each change, read context and prepare a draft first. Review old/new values,
then explicitly approve that exact draft. Only then call the confirmation tool.
Drafts expire after 60 seconds; never automatically repeat an uncertain write.
General app permissions do not replace this specific confirmation.

## Disconnect

Disable the local MCP connection or disconnect the cloud plugin. Also revoke the
relevant client ID's grants in Cockpit. Keeping separate IDs allows independent
revocation. Cockpit logout alone does not end existing MCP grants.

See the [troubleshooting table](MCP.md#operation-revocation-and-troubleshooting).
