# C# backend MCP concept

Status: concept implemented on 2026-11-30. See [MCP setup and behavior](MCP.md).
Both server activation and write access are now persistent admin settings, default
off. The original design rationale and implementation acceptance criteria follow.
Production deployment remains separate.

## Requirements and interpretation

Host MCP inside the existing ASP.NET Core backend. Replace the Python MCP bridge
and its dedicated simulator/tests after equivalent C# behavior is verified.
Interpret “verify the user's settings like in login” as using the same Cockpit
accounts, password verification, disabled status, current roles and account-version
invalidation, together with the current application settings and control gates.
There is no separate MCP user database or privileged service identity.

## Current evidence

- `src/Cockpit.Web/SimulatorControl.cs`: despite its name, contains shared login,
  cookie authentication, authorization, rate limiting and command endpoints.
  Login delegates through `SimulatorUsers.Verify` to `UserStore.Verify`.
- `src/Cockpit.Web/UserStore.cs`: PBKDF2 verification, disabled accounts,
  reader/writer/admin roles and a version increment on account updates.
- `SimulatorUsers.Valid` checks expiry and current account version on each cookie
  validation. Remembered sessions are persisted through `UserSessions.cs`.
- `src/Cockpit.Web/Program.cs` and `SimulatorControl.cs`: several authentication,
  HTTPS and CSRF checks explicitly match `/api` and `/hubs`. They do not implicitly
  protect a new `/mcp` route.
- `SettingsEndpoints.cs`: settings mutation is admin-only, feature-gated,
  revision-checked and protected by the existing control-send gate.
- `tools/cockpit_mcp.py`: stdio bridge using REST login, CSRF and existing roles.
  It exposes bounded reads, scalar/curve preparation and confirmation, cancellation
  and settings preparation/confirmation. Writes require explicit opt-in. Pending
  drafts expire after 60 seconds, are limited to 16, and are consumed before I/O.

## Architecture decision

Expose `/mcp` over Streamable HTTP on the existing backend listener and TLS setup.
Use the official `ModelContextProtocol.AspNetCore` package. Do not implement JSON-RPC
or the MCP transport manually. Prefer stateless transport; keep pending draft state
in an explicitly bounded backend service, separate from protocol connections.

Proposed organization:

- `Cockpit.Web/Mcp/`: registration, explicit tool allowlist, DTOs, authorization
  filters, safe protocol error mapping and pending-draft ownership.
- Shared application operations: reuse existing command/curve/history services;
  extract settings/query operations used by both REST and MCP where endpoint lambdas
  currently own behavior. Do not invoke REST handlers or make loopback HTTP calls.
- Shared authentication/account validation: retain existing cookie behavior and
  centralize current-account/version checks for use by both cookies and MCP tokens.
- No direct MQTT publishing, shell execution, arbitrary URLs, SQL or filesystem
  tools. MCP gets access only through the same business operations as the UI.

The official SDK supports HTTP hosting and ASP.NET Core authorization filters;
endpoint authentication and per-tool permission checks are both required.
Sources: [SDK transports](https://csharp.sdk.modelcontextprotocol.io/v1/concepts/transports/transports.html),
[SDK authorization filters](https://github.com/modelcontextprotocol/csharp-sdk/blob/main/docs/concepts/filters.md).

## Login and client authorization

Recommended client flow: OAuth authorization code with PKCE, opening the normal
Cockpit login in the browser, followed by explicit consent for that client and its
requested permissions. Reuse the existing login/password verification and cookie
session; MCP clients receive scoped bearer access tokens rather than passwords or
browser cookies. Passwords must never be MCP tool arguments.

Use a maintained authorization-server library (candidate: OpenIddict), not custom
OAuth endpoints or home-grown tokens. The existing application is not currently an
OAuth authorization server: consent, client registration, grants, token persistence,
metadata and key backup are real implementation work. Resolve SDK/library versions,
storage integration and compatibility before adding packages. Begin with explicit
client registration and exact redirect URIs; do not silently allow arbitrary clients.

Publish protected-resource and authorization-server discovery metadata and return
appropriate bearer challenges. Validate issuer, audience for this MCP resource,
expiry, grant revocation and scopes. Check the current account and its version on
every tool invocation, including requests on an established connection. Reject a
disabled/deleted account or version mismatch immediately. Never rely on token role
claims alone. Refresh must revalidate account and grant; bound token lifetimes and
support explicit per-client grant revocation. Ordinary UI logout revokes its browser
session; disconnect/revoke-client explicitly revokes the independently consented MCP
grant. Account changes invalidate both paths through the shared version check.

Cookie auth remains for the browser; `/mcp` explicitly requires the bearer scheme.
Protect browser login/consent POSTs with CSRF. Use explicit HTTPS and Origin/Host
validation for MCP, restrictive cross-origin policy and trusted-proxy handling.
Do not apply browser-cookie CSRF requirements blindly to bearer-only protocol POSTs.
MCP must require authentication even when anonymous simulator UI reads are enabled;
if account authentication is unavailable, do not map the MCP endpoint.

Sources: [MCP authorization](https://github.com/modelcontextprotocol/modelcontextprotocol/blob/main/docs/specification/2026-07-28/basic/authorization/index.mdx),
[OpenIddict flows](https://documentation.openiddict.com/guides/choosing-the-right-flow.html).

## Permission and tool contract

Effective permission is the intersection of current account role, granted client
scopes, MCP write opt-in and existing application/device safety policy.

| Operation | Current role | Additional requirements |
| --- | --- | --- |
| Existing system/snapshot/storage/settings/history/events/context/journal reads | reader, writer, admin | `cockpit.read`; bounded query/output |
| Prepare/confirm/cancel scalar or curve commands | writer, admin | `cockpit.control`; MCP writes enabled; existing control gates |
| Prepare/confirm application settings | admin | `cockpit.settings`; MCP writes enabled; settings editing enabled |

Default grants are read-only and MCP writing defaults off. Hide unauthorized tools
from discovery and independently reject direct calls to them. Recheck authorization
at preparation and confirmation. No user-management, relay switching or autonomous
heating-regulation tools are added as part of parity migration.

Preserve existing tool names and argument/result semantics where practical. Use
typed inputs and existing validation for allowed commands, finite numbers, ranges,
history limits, revisions and idempotency keys. Apply per-account/client read limits
and shared write limits across REST and MCP so neither bypasses the other.
Bound response sizes and use cancellation/timeouts. Errors must not expose secrets,
cookies, token values, SQL or internal paths.

Preparation returns the concrete old/new values, revision, draft ID and expiry.
Bind drafts to user, account version and OAuth client/grant; another client or user
cannot confirm/cancel them. Preserve the 60-second expiry, bounded pending count,
single-use consumption before dispatch, backend ownership checks and command journal.
Confirmation must recheck current settings, control state and revision. Never
automatically retry uncertain writes; return the command ID for status inspection.
Restart discards unconfirmed MCP drafts without replaying them.

Human approval of the concrete change remains mandatory. A `confirmed: true`
argument expresses the client contract but cannot itself prove a human approved it;
tool descriptions must not claim otherwise. Strong server-enforced human presence
would require a separate browser approval step and is an explicit extension.

## Python removal and migration

After C# parity/security tests pass, delete these dedicated files:

- `tools/cockpit_mcp.py`
- `tools/cockpit_mcp_simulator.py`
- `tools/test_cockpit_mcp.py`
- `tools/test_mcp_simulator.py`

Remove the bridge copy from `tools/build-package.mjs` and the old MCP command output
from `installation/install-windows.ps1`. Update README and installation,
compatibility and heating-regulation documentation to describe the backend URL,
client registration/login and permissions. Replace local MCP simulator configuration
only when it references the removed launcher; do not commit local AI configuration.
Existing clients must reconnect using HTTP; this is a deliberate configuration change.

Python is also used by `installation/update_installation.py`, Linux update scripts
and installer/container tests. Preserve those files and their runtime prerequisites.
Keep `installation/ensure-python.ps1` while Windows updates depend on it. Revise
misleading “Python required for MCP” wording without removing updater requirements.
Inspect updater staging rules and explicitly remove the obsolete bridge from an
updated installation; do not delete unrelated user files, accounts or credentials.
No deployment or external client reconfiguration is performed by this concept task.

## Implementation sequence and acceptance

1. Capture existing tool/security behavior in C# simulator fixtures. Extract shared
   account validation and application operations without changing browser behavior.
2. Add SDK hosting, OAuth integration, consent and client-grant revocation. Verify
   one intended MCP client completes discovery/login before expanding the tools.
3. Add read parity, then gated command/settings tools and owned draft handling.
4. Run integration coverage for missing/invalid/expired/wrong-audience tokens,
   disabled/deleted/version-changed accounts, every role/scope combination, hidden
   tool direct calls, consent/redirect/PKCE failures, grant revocation and cookie-only
   rejection. Verify existing login, remembered sessions and CSRF still work.
5. Verify stale revisions, foreign/expired/replayed drafts, concurrent confirmation,
   settings/control gates, uncertain-write non-retry, query limits and safe errors.
   Keep host/device control disabled for E2E. Exercise successful command paths with
   isolated in-memory simulator transports/fixtures, and test disabled-control
   rejection separately. Never operate a real device.
6. Remove the Python MCP files and migrate packaging/docs. Test fresh installation
   and update from a package containing the old bridge; preserve updater Python use.
7. Run `dotnet build Cockpit.slnx`, relevant Unit/Integration tests and applicable
   installer tests. For new packages/build settings regenerate every affected normal
   and runtime lockfile; pass `dotnet restore Cockpit.slnx --locked-mode` and actual
   self-contained Release publish with locked restore for win-x64, linux-x64 and
   linux-arm64, using each runtime's `packages.<runtime>.lock.json` as instructed.

Completion requires C# tool parity, immediate account-change enforcement, successful
client login, removal of stale bridge packaging, and all required packaging proofs.
Target hardware execution and production rollout remain separate verification work.
