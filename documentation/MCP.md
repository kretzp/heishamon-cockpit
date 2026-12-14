# Backend MCP

## Guides and documentation status

Updated: **15 December 2026**. These technical details describe the current source.

- [Connect the Claude app](MCP-CLAUDE.md): web connector with a registered OAuth client.
- [Connect the ChatGPT app](MCP-CHATGPT.md): local desktop and cloud plugin connections.
- [Connect Codex](MCP-CODEX.md): tested local HTTP/OAuth setup and fixed callback configuration.
- [Development, migration and verification](MCP-DEVELOPMENT.md): architecture,
  dependencies, lockfiles and recorded checks.

The app guides were checked against official provider documentation. An actual
Claude or ChatGPT account connection has not yet been tested. Menus and available
features depend on the app version, account and organization. The local Codex
connection was tested successfully on 30 November 2026: OAuth completed and
`get_system` and `get_snapshot` returned MQTT-backed data with writes disabled.

The MCP server runs in `Cockpit.Web` using the official C# SDK and Streamable HTTP.
This integration replaces the Python bridge starting with version **1.2.0**.
No Python process, MQTT connection or additional listener is started for MCP.

## Enable and connect

1. For remote access, configure `Mcp:PublicUrl` in `appsettings.Local.json`, or
   `Mcp__PublicUrl` in the process environment, with the public HTTPS origin:
   `https://cockpit.example:5080/`. Restart after changing this deployment setting.
   The fallback is localhost with the configured application port. HTTP is accepted
   only on an isolated loopback installation without enforced HTTPS.
2. Sign in as an administrator and open **Settings > MCP**.
3. Enable **MCP server** and save. The server defaults off, including after upgrading
   an installation that used the Python bridge.
4. Register the client ID, display name and exact redirect URL supplied by your MCP
   client. Public OAuth clients with authorization code and PKCE S256 are supported;
   HTTPS redirects and HTTP loopback redirects are accepted. Automatic dynamic
   client registration is intentionally unavailable.
5. Configure the MCP client with the displayed `/mcp` endpoint and its registered
   client ID. Authorization-server and protected-resource discovery are provided.
   Sign in through the browser using an existing Cockpit account, then approve the
   requested permissions. Credentials are never MCP tool arguments.

The MCP and write switches persist in the existing history-specific `.settings.json`
file. Both default false, change without restart and remain independent. Disabling
the server blocks MCP/OAuth/discovery requests with 404, including further requests
from existing clients. It preserves the saved write preference. Changing settings
discards pending MCP drafts. Disabling does not undo a command already accepted or
sent to a device.

## Write access

An admin must separately enable **MCP write access**. The warning next to this switch
is translated into German, English, French, Spanish, Italian and Portuguese:
MCP writes can change heat-pump settings and operation; use is at the user's own risk,
with no liability accepted for resulting damage.

Effective access requires all of these:

| Permission | Current account | Client scope | Other gates |
| --- | --- | --- | --- |
| Reads | reader, writer or admin | `cockpit.read` | MCP server enabled |
| Scalar/curve writes | writer or admin | `cockpit.control` plus read | MCP writes enabled; ordinary control safety checks |
| Name/retention writes | admin | `cockpit.settings` plus read | MCP writes enabled; application settings editing enabled |

`offline_access` enables refresh tokens. Access tokens last five minutes; refresh
tokens are bounded to 30 days. Disabled accounts and account-version changes are
checked on every call and refresh. Role/password changes invalidate existing tokens.
Browser logout ends that browser session; it does not revoke independently approved
MCP access. **Revoke client grants** immediately invalidates that client's existing
grants/tokens. Reconnecting requires fresh consent.

Prepare a change, show its old/new values to the human, and confirm only after the
human explicitly approved that exact draft. Drafts expire in 60 seconds and belong
to the account/version/client/grant that prepared them. Confirmation consumes a
draft before dispatch. Never automatically retry an uncertain write: read its
command status. `confirmed: true` is a client contract, not proof of human presence.
There is no autonomous scheduling or regulation through this MCP interface.

## Tools and limits

- `get_system`, `get_snapshot`, `get_storage`, `get_settings`, `get_curve_context`.
- `get_history`, `get_pairs`, `get_intervals`, `get_cop`, `get_energy`, `get_events`,
  `export_csv` (CSV text only).
- `get_command_context`, `list_commands`, `get_command`.
- `prepare_command`, `prepare_curve`, `confirm_command`, `cancel_command`.
- `prepare_settings`, `confirm_settings` (plant name and retention only).

Scalar command allowlist: DHW temperature/delta, indoor temperature, quiet mode,
quiet mode priority, heating regulation, operating mode, sterilization
start/temperature/max time. No user management,
relay switching, arbitrary URLs, shell or filesystem tools are exposed.
Unauthorized tools are hidden and direct calls are rejected. The normal history
validation applies; responses are capped at 2 MiB. MCP requests are limited per
account/client; writes share the existing REST command rate budget. MCP drafts are
bounded to 16 per owner and 1,600 globally.

## Storage, upgrades and compatibility

OAuth client registrations, grants and tokens use a separate `mcp-oauth.db` beside
`users.db`. Persistent signing/encryption material is in `auth-keys/mcp-oauth.pfx`.
Keep both in protected backups with the existing account/authentication data. On Unix,
key files and the OAuth database must be accessible only to the installation owner.
Keep clocks accurate; renew signing/encryption credentials before their five-year
certificate expires. Certificate renewal and public-hostname changes require a
coordinated maintenance/reconnection procedure.

The installer updater preserves the data directory and removes only the obsolete
root-level `cockpit_mcp.py` from the candidate installation; rollback backups retain
it. Python is still used by installation/update tools. Old stdio configurations,
`COCKPIT_MCP_USERNAME`, `COCKPIT_MCP_PASSWORD` and `COCKPIT_MCP_ALLOW_WRITES` are no
longer used. External MCP client configuration is not automatically modified.

Protocol/SDK validation uses an isolated local test client. Compatibility with a
particular desktop/cloud MCP host also depends on its OAuth registration, requested
scopes, reachable HTTPS URL and certificate trust. This does not publish the Cockpit
to the internet or prove operation on target hardware.

## Configuration details

For a public origin on standard port 443, merge this section into the existing
`appsettings.Local.json`, preserving other settings:

```json
{
  "Mcp": {
    "PublicUrl": "https://cockpit.example/"
  }
}
```

Replace the example domain. `PublicUrl` contains only the origin, without `/mcp`,
credentials, query or fragment. The endpoint is `https://cockpit.example/mcp`.
The environment variable is `Mcp__PublicUrl`. This deployment setting requires a
backend restart; the two admin switches do not.

| Setting | Default | Persistence and effect |
| --- | --- | --- |
| Enable MCP server | Off | `McpEnabled` in the existing settings file; applies immediately and after restart |
| Allow MCP write access | Off | `McpAllowWrites` in the same file; retained as a preference when the server is disabled |
| Public origin | localhost with the application port; HTTPS when required by the server | `Mcp:PublicUrl` in configuration or environment; determines issuer, host validation and resource address |

MCP uses the existing listener. A reverse proxy must preserve the configured public
host and support the application's trusted HTTPS forwarding. Authentication needs
`/connect/authorize`, `/connect/token`, discovery endpoints, `/mcp/login.js` and the
normal Cockpit login API as well as `/mcp`. Forwarding only `/mcp` is insufficient.
An additional proxy login based on browser cookies can block cloud clients.

The standard fresh installation uses a self-signed certificate. Trusting it on your
own computer does not establish trust for a cloud connector. Cloud access requires
an endpoint reachable and trusted by that service. This guide does not configure
a tunnel, DNS, certificate service, router or firewall.

## Client registration and scope pitfalls

Create a separate registration for each app under **Settings > MCP**:

| Field | Example | Meaning |
| --- | --- | --- |
| Client ID | `claude-cockpit`, `chatgpt-desktop`, `chatgpt-cloud` | Same identifier in app and Cockpit; up to 64 ASCII letters/digits plus `_` and `-` |
| Display name | `Claude – HeishaMon Cockpit` | Readable name on the consent page |
| Redirect URL | Copy from the relevant app | HTTPS or HTTP loopback; one URL per registration |

Registration creates a public OAuth client with PKCE S256. There is **no client
secret**. The identifier is not a password. DCR, CIMD, API-key login and confidential
OAuth clients are not implemented. Entering an arbitrary secret or selecting
“No sign in” does not make a client compatible.

The requested scopes must match the account role at consent:

| Required access | Scopes requested by the client |
| --- | --- |
| Read | `cockpit.read` |
| Read and device commands | `cockpit.read cockpit.control` |
| Also application settings | `cockpit.read cockpit.control cockpit.settings` |
| Refresh the connection | Optionally add `offline_access` |

`cockpit.read` is mandatory. Unknown scopes, including `openid`, `profile` and
`email`, are rejected. A reader cannot consent to a request containing
`cockpit.control` or `cockpit.settings`: the entire request fails. The consent page
does not let users select individual scopes.

Some apps automatically request all three Cockpit scopes from the metadata. If the
app cannot restrict them, reader login with that request is currently unsupported.
The complete scope set requires an admin account; MCP writes can still remain off.
This compatibility limit must not lead to silently increasing an account's role.

## Tool reference

Current discovery is authoritative for exact types and optional arguments.
`CancellationToken` is an internal .NET parameter, not a client argument.

| Tool | Main arguments | Result or action |
| --- | --- | --- |
| `get_system` | None | Version, source, plant name, capabilities and control status |
| `get_snapshot` | None | Current readings, source and quality |
| `get_storage` | None | Recording and retention status |
| `get_settings` | None | Application settings and active retention |
| `get_curve_context` | None | Heating curve, limits, availability and revision |
| `get_command_context` | `commandType` | Current value, limits and command revision |
| `list_commands` | `area`: `scalar` or `curve` | Command journal |
| `get_command` | `area`, `id` | Existing command status |
| `get_history` | `keys`, `from`, `to`, optional `bucketSeconds` | Measurement series |
| `get_pairs` | Same history arguments | Temperature pairs and quality |
| `get_intervals` | Same history arguments | State intervals |
| `get_cop` | History arguments, `windowMinutes`: 5, 15 or 30 | COP analysis with measurement boundaries |
| `get_energy` | `year` | Recorded annual energy and completeness |
| `get_events` | Optional `cursor`, `kind` | Events and next cursor |
| `export_csv` | History arguments | CSV text; no server-side file |
| `prepare_command` | `commandType`, `desiredValue`, `expectedStateRevision`, `idempotencyKey` | Prepare one command without sending |
| `prepare_curve` | `desired`, `expectedStateRevision`, `idempotencyKey` | Prepare a heating-curve draft |
| `confirm_command` | `area`, `id`, `confirmed: true` | Confirm an owned prepared command |
| `cancel_command` | `area`, `id` | Cancel an owned pending draft; does not undo sent values |
| `prepare_settings` | `plantName`, `retentionDays`, `revision`, optional `confirmReduction` | Prepare plant-name and retention changes |
| `confirm_settings` | `id`, `confirmed: true` | Save an owned settings draft |

History `keys` is a comma-separated list of technical measurement identifiers.
`from` and `to` require ISO-8601 timestamps with a timezone. Normal history validation
checks known keys, count, time range and buckets; CSV ranges are additionally
limited to 30 days. Reduce oversized queries instead of repeating the same failure.

The ten allowed `commandType` values are `setDhwTemperature`, `setDhwHeatDelta`,
`setIndoorTemperature`, `setQuietMode`, `setQuietModePriority`,
`setHeatingRegulation`, `setOperatingMode`, `startSterilization`,
`setSterilizationTemperature` and `setSterilizationMaxTime`. Read current limits
from the command context. Quiet priority uses `0` Noise / `1` Capacity; heating
regulation uses `0` Comfort / `1` Efficiency. Both require ordinary extended-control
opt-in as well as MCP permissions. Heating-curve `desired` contains `xCold`, `yCold`,
`xWarm`, `yWarm`, `heatDelta` and `heatingOffTemperature`.

## Safe chat workflow

For a read-only connection test:

> Use HeishaMon Cockpit. Read the current state with get_system and get_snapshot.
> Identify stale or missing readings. Do not change anything.

For a separately requested write:

1. Read the context and revision.
2. Prepare exactly one draft with a new idempotency ID.
3. Show all old/new values and their effects.
4. Obtain explicit human approval of that exact draft in chat.
5. Only then call `confirm_command` or `confirm_settings`.
6. If the outcome is uncertain, read status. Do not automatically retry or create
   a replacement draft to obscure an unknown execution result.

Confirmation must happen within 60 seconds. After expiry, read current state again.
A matching state observed in the journal is not causal device confirmation. Writes
are used at the user's own risk; the liability warning remains beside the write
switch in the selected UI language.

## Operation, revocation and troubleshooting

**Block access immediately:** disable the server to block further MCP/OAuth calls,
or disable writes to retain read access. This does not undo accepted or sent device
commands. An app may still display cached tool names; the server checks access again.

**Revoke a client:** as admin, select **Revoke client grants**. This affects all
existing grants for that client ID, not just one selected person. Registration
remains, allowing subsequent login and consent. To keep access blocked, also disable
the server or the relevant Cockpit account. Password/role changes invalidate existing
account versions. Cockpit logout alone ends only the browser session.

**Back up:** stop the backend cleanly and back up the complete data directory,
including settings, `users.db`, `mcp-oauth.db`, MQTT keys and `auth-keys/`. Include
custom data locations if configured. Do not copy a running SQLite database separately
from its journal files. Restore configuration, databases and keys together. Existing
encrypted tokens may become unusable without the OAuth keys.

After a quiet-priority or heating-regulation command has been sent, a brief
age-only gap in its guarded telemetry does not by itself cancel readback
observation. The observer waits within its
existing timeout for fresh, non-retained data. A matching observation still needs
the actual current safety context and a target reading received after the send;
stale values cannot confirm success. Real connection epochs, errors, invalid or
retained readings and relevant state changes still terminate observation. All
freshness checks before preparation/confirmation remain unchanged, and no command
is automatically resent. Historical journal entries are not rewritten after a fix.

| Symptom | Check |
| --- | --- |
| 404 at `/mcp` or discovery | Saved activation switch, new C# version and correct proxy paths |
| 401 before login | Expected bearer challenge; complete OAuth. Browser cookies alone are insufficient. |
| Repeated 401 after login | Expired token, revoked grant, wrong issuer/audience or wrong registration |
| 403 | Role/account version, requested scopes, write switch, host, Origin and HTTPS validation |
| `invalid_client` | Exact client ID, empty secret, no automatic registration |
| Redirect error | Register the exact URL shown by the app; use a new client ID if the URL changes |
| Codex loopback port mismatch | Configure the same fixed `oauth.callback_port` and `oauth.callback_url`; see the [tested Codex setup](MCP-CODEX.md). |
| `invalid_target` or resource permission error | The exact MCP resource must be registered with OAuth and permitted for the client; current startup updates existing registrations. |
| Consent click appears to do nothing | Check browser CSP errors: `form-action` must allow the validated callback origin as well as the server itself. |
| Activation save or grant revocation fails after idle time | Check for `FixedWindowRateLimiter` disposal errors; the shared HTTP/MCP budget must remain owned by DI. |
| `invalid_scope` or rejected consent | Required `cockpit.read`, no OIDC scopes and every requested scope permitted for the role |
| Connection ends after a few minutes | Request refresh tokens with `offline_access`, or sign in again |
| Reads work but write tools are missing | Role, scopes and both switches; refresh the app's tool catalog |
| Draft missing or expired | Different client/grant, restart, settings change, consumed draft or 60-second expiry |
| HTTP 429 | MCP: 120 requests/minute per account/client; shared write budget: 30/minute; login/token requests also limited |
| TLS fails only in a cloud app | Cloud trust and reachability; local certificate trust does not transfer |

Do not include passwords, client secrets, access/refresh tokens or complete callback
URLs containing authorization codes in bug reports. Report the error code, time,
app version and a sanitized origin instead.

## Optional browser approval

Set `Mcp__RequireBrowserApproval=true` before starting the server to require an
independent Cockpit browser session for every MCP write. Keep the existing
explicit human confirmation in the client. This option is off by default.

After preparing a draft, open the trusted Cockpit origin in a browser signed
in as the same user. Navigate to `/api/v1/commands/mcp/AREA/ID`. Replace AREA
with `scalar`, `curve` or `settings` and ID with the draft GUID. Check the client,
the values and the expiry, then approve only the intended change. Settings
require an administrator. Browser approval alone sends no device command.
The originating client still has to confirm within the original 60 seconds.
Close the page without approving to decline. The client can cancel a command
without prior approval. Browser approval is single-use and bound to the draft.
