# Connect HeishaMon Cockpit to the Claude app

Updated: **30 November 2026**. This guide covers a custom **web connector** in
Claude Desktop or the browser. Provider documentation has been checked; an actual
account connection to this Cockpit version has not yet been verified.

## 1. Prepare network access

Claude web connectors connect from Anthropic's cloud, including when used in the
desktop app. Current networking guidance requires publicly reachable HTTPS on
**port 443**. A LAN address, `localhost`, a certificate trusted only locally or a
VPN on your own computer is insufficient.
[Source: Anthropic networking requirements](https://support.claude.com/en/articles/11175166-get-started-with-custom-connectors-using-remote-mcp)

Example Cockpit configuration:

| Location | Value |
| --- | --- |
| Cockpit `Mcp:PublicUrl` | `https://cockpit.example/` |
| Claude MCP URL | `https://cockpit.example/mcp` |
| Public port | 443; do not copy an internal port such as 5080 into the Claude URL |

Replace the example domain. A public proxy can forward internally to the existing
Cockpit port. Preserve the public host and all required authentication/discovery
paths; see [server configuration](MCP.md#configuration-details). This guide does
not change router, tunnel or firewall settings.

## 2. Register Claude in Cockpit

1. Sign in to Cockpit as **admin** and open **Settings > MCP**.
2. Enable **Enable MCP server** and save.
3. Leave **Allow MCP write access** off for the first test.
4. Create this registration:

   | Field | Value |
   | --- | --- |
   | Client ID | `claude-cockpit` |
   | Display name | `Claude – HeishaMon Cockpit` |
   | Redirect URL | `https://claude.ai/api/mcp/auth_callback` |

Anthropic currently documents this callback for a custom OAuth client. If Claude
later displays a different exact callback, check and register that address instead.
[Source: Claude client setup](https://support.claude.com/en/articles/11175166-get-started-with-custom-connectors-using-remote-mcp)

Cockpit creates a public client with PKCE. There is **no secret**. You may choose
a different valid client ID, provided both sides use the same value.

## 3. Configure the Claude connector

Under **Customize > Connectors**, add a custom web connector. Depending on the
interface, use **Add > Custom > Web** or **Add custom connector**. Enter
`HeishaMon Cockpit` and the MCP URL. Choose OAuth sign-in, then **Use your own OAuth
client**, and enter `claude-cockpit`. Leave the secret empty. Save and connect.
[Sources: Claude connectors](https://support.claude.com/en/articles/11176164-use-connectors-to-extend-claude-s-capabilities),
[custom OAuth client](https://support.claude.com/en/articles/11175166-get-started-with-custom-connectors-using-remote-mcp)

For this server, do not select automatic registration, Claude's published client
identity or **No sign in**: only registrations created in Cockpit are supported.
Do not add fixed headers containing a Cockpit password or an invented bearer token.

Team/Enterprise accounts may require organizational approval first. If the menu is
missing, check permission to create custom connectors.
[Source: Claude connectors](https://support.claude.com/en/articles/11176164-use-connectors-to-extend-claude-s-capabilities)

## 4. Sign in and review permissions

The browser displays Cockpit login followed by client consent. Use your
**Cockpit account**, not your Claude credentials.

- Required: `cockpit.read`.
- Device commands: also `cockpit.control`, writer/admin only.
- Application settings: also `cockpit.settings`, admin only.
- Optional: `offline_access` to renew tokens.

Claude may request scopes from server metadata. If all three Cockpit scopes are
requested, only an admin can consent with the current server. A reader cannot
reduce that request to read access on the consent page. If Claude offers no scope
selection, this combination is a compatibility limit; see
[scope pitfalls](MCP.md#client-registration-and-scope-pitfalls).

OAuth consent does **not** enable backend writes. Even broadly granted scopes
cannot write while the MCP write switch remains off.

## 5. Test read access

Enable the connector for the conversation and ask:

> Use HeishaMon Cockpit. Call get_system and get_snapshot and explain the source,
> freshness and state. Do not change anything or prepare a change.

Expect your own installation and the correct source. Simulator readings are
synthetic; missing values do not justify invoking write tools. If tools are absent,
refresh the connector connection and catalog.

## 6. Optionally enable writes and disconnect

When needed, enable **Allow MCP write access** as Cockpit admin, read the warning
and save. The account and client also need the appropriate scopes; device commands
remain subject to ordinary control gates. Refresh Claude's connection or tool
catalog if necessary.

Prepare each change separately and display old/new values. Confirm only after
explicit approval in chat. Drafts expire after 60 seconds; never automatically
repeat writes with uncertain outcomes.

To disconnect, disable/remove the connector in Claude and **Revoke client grants**
in Cockpit. Cockpit revokes all grants for `claude-cockpit`; fresh consent remains
possible. Disable the server to block MCP access entirely.

## Local Claude Desktop configuration

`claude_desktop_config.json` is a separate local integration mechanism. This C#
backend does not provide a stdio process. Do not configure the removed Python
launcher or `Cockpit.Web` as a stdio server. An additional local OAuth-capable
transport adapter would be a separate integration outside this guide. The web
connector described above still requires cloud reachability.

See the [troubleshooting table](MCP.md#operation-revocation-and-troubleshooting).
