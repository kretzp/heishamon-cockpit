# MCP architecture, migration and verification

Updated: **30 November 2026**. Operating guide: [MCP](MCP.md).
Client guides: [Claude](MCP-CLAUDE.md), [ChatGPT](MCP-CHATGPT.md), [Codex](MCP-CODEX.md).
All project documentation must be in English; see [contribution guidelines](../CONTRIBUTING.md#documentation-language).

## Architecture and responsibilities

MCP runs inside `Cockpit.Web` on its existing listener. Transport is stateless
Streamable HTTP using `ModelContextProtocol.AspNetCore` 2.4.0. OAuth uses
OpenIddict 7.10.0 with a separate EF Core SQLite context, reusing the infrastructure
project's existing EF/SQLite dependencies.

| File or area | Responsibility |
| --- | --- |
| `src/Cockpit.Web/Program.cs` | Register when authentication services exist, share system information and map endpoints |
| `src/Cockpit.Web/Mcp/McpHosting.cs` | SDK hosting, OAuth configuration, discovery, certificates, database initialization, host/Origin/HTTPS/activation gates and tool filters |
| `src/Cockpit.Web/Mcp/McpOAuth.cs` | Client administration, browser sign-in through existing login API, consent, code/refresh exchange and revocation |
| `src/Cockpit.Web/Mcp/McpAccess.cs` | Current roles/scopes/account versions, shared write budget, operation gate and draft ownership/consumption |
| `src/Cockpit.Web/Mcp/McpTools.cs` | Explicit tool allowlist and calls to application services without loopback HTTP |
| `src/Cockpit.Web/SettingsEndpoints.cs` | Admin endpoint for the two persistent MCP switches |
| `src/Cockpit.Infrastructure/Persistence/AppSettingsStore.cs` | `McpEnabled` and `McpAllowWrites`, both defaulting to `false` |
| `web/src/McpSettings.tsx` | Admin UI, registration/revocation and canonical URL display |
| `web/src/i18n/mcpEntries.ts` | Labels and risk warning in six languages |

The existing account store is retained. Password verification uses the same login
path as the Cockpit UI. Tokens carry that identity and account version; calls also
check current role, disabled status and scopes. There is no privileged MCP account.

Existing `CommandService`/`CurveService` validation, journals, revisions and transport
gates remain authoritative. MCP does not publish MQTT commands directly or expose
general SQL, shell or filesystem access. The SDK filter caps responses at 2 MiB and
maps errors without exposing internal details.

## Endpoints and authentication boundaries

| Endpoint | Protection and purpose |
| --- | --- |
| `/mcp` | Bearer authentication and `mcp.read`; additional tool/scope checks on every call |
| `/connect/authorize` | OAuth authorization request; Cockpit browser login and CSRF-protected consent |
| `/connect/token` | PKCE code exchange and account revalidation on refresh |
| Discovery under `/.well-known/` | Resource/authorization metadata supplied by SDK/OpenIddict |
| `/mcp/login.js` | Same-origin login script using the normal login API and CSRF |
| `GET /api/v1/settings/mcp` | Switches, revision and configured resource URL; normal API access rules |
| `POST /api/v1/settings/mcp` | Admin, CSRF and write budget; saves `enabled`, `allowWrites`, `revision` |
| `GET/POST /api/v1/settings/mcp/clients` | Admin management of public client registrations; changes require CSRF |
| `POST /api/v1/settings/mcp/clients/{clientId}/revoke` | Admin/CSRF; revokes existing grants for that client ID |

The activation gate runs before authentication handlers. While disabled, MCP, OAuth
and discovery return 404; admin management remains available. Anonymous simulator
mode without authentication services does not register MCP; ordinary read-only
simulator operation remains available.

Browser cookies remain separate from bearer MCP authentication. CSRF still protects
browser login and admin POSTs. Additional write/settings permissions are checked
in discovery and direct calls. The operation gate serializes tool calls and MCP
switch changes so queued calls cannot use an old permission after disable completes.

Pending drafts are held in bounded memory. Ownership includes account, account
version, OAuth client and grant. Preparation checks capacity before the application
operation. Repeated preparation neither steals another client's draft nor extends
its deadline. Confirmation consumes the draft before execution. Restart and settings
changes discard pending MCP drafts.

## Explicit compatibility limits

- Only preregistered public clients with PKCE S256; no client secrets, DCR or CIMD.
- One redirect URL per registration. The current UI cannot edit/delete registrations;
  create a new client ID for a changed URL and revoke old grants.
- Mandatory `cockpit.read`; additional accepted scopes are only `cockpit.control`,
  `cockpit.settings` and `offline_access`.
- Consent is all-or-nothing. Requests exceeding the current role are not silently
  reduced to a permitted subset.
- No OIDC profile/email API or proven compatibility with workspace domain checks
  that depend on those features.
- No local stdio bridge or built-in tunnel.
- Confirmation arguments do not prove human presence. The client must obtain
  specific chat approval; separate browser approval for every command is not implemented.

Preserve these limits in client guides. Mark an actual app connection verified only
after completing its account, callback and scope flow end to end.

## Migration from Python MCP

Removed files:

- `tools/cockpit_mcp.py`
- `tools/cockpit_mcp_simulator.py`
- `tools/test_cockpit_mcp.py`
- `tools/test_mcp_simulator.py`

The package builder no longer copies a Python bridge. The installer points to
Cockpit MCP settings. The transactional updater removes only the obsolete root-level
`cockpit_mcp.py` from its private candidate; the rollback backup retains the previous
installation. Data and OAuth keys are preserved with the data directory.

Python remains necessary for `installation/update_installation.py` and related
installer/update checks. Python detection is retained; messages and installation
guides now describe its actual update purpose. Old MCP environment variables and
local AI configurations are not migrated automatically. Replace stdio client entries
with HTTP/OAuth configuration.

New NuGet versions are recorded in ordinary and runtime lockfiles. Additional
licenses are collected in `third-party/`; upstream supplements are tied to the
package source commit in `third-party-supplements/sources.json`.

## Regenerate and verify lockfiles

After changing dependencies, versions or restore/build settings, run from the
repository root:

```powershell
node tools/refresh-lockfiles.mjs
```

The helper uses the SDK pinned in `global.json` and runs these steps sequentially:

1. Ordinary solution restore with `--force-evaluate`, including tests.
2. Actual self-contained Release publish for each of `win-x64`, `linux-x64` and
   `linux-arm64`, forcing reevaluation of its `packages.<runtime>.lock.json`.
3. Repeat each publish with `RestoreLockedMode=true`.
4. Finish with `dotnet restore Cockpit.slnx --locked-mode`.

A plain `dotnet restore -r` on Windows could add the host RID to a Linux lockfile
while actual publish expected a different graph. Runtime locks therefore come from
the real packaging operation. The helper builds and may download runtime packages;
it does not install/start the application or operate a heat pump.

Only a completely successful run counts as proof. Review and commit changed project
files and locks together. Installer/CI restores remain locked and never silently
regenerate locks. For frontend dependency changes, also maintain `web/package-lock.json`
with the pinned npm; this .NET helper does not handle it.

## Recorded verification

For version 1.2.0, self-contained installation-package verification was explicitly
deferred. Version-dependent lockfiles were regenerated using restore-only targets;
the normal locked solution restore passed. The Docker image build, network-isolated
container smoke test and local production health/version checks passed separately.
These Docker checks do not replace the deferred win-x64, linux-x64 and linux-arm64
installation publishes described above. The results below record the earlier MCP
implementation checks, not a new 1.2.0 installer certification.

Executed during implementation on 30 November 2026:

| Check | Evidence |
| --- | --- |
| Solution build | Passed without compiler warnings/errors |
| Unit suite | 297 passed |
| Full Integration suite before the final restart case | 190 passed |
| Final focused MCP integration/security tests | 7 passed, including the additional restart case |
| Frontend build | TypeScript/Vite passed; Vite reported large bundles |
| Language tests | 8 passed |
| Playwright MCP UI | 2 passed: desktop/mobile UI fixtures with control-disabled simulator |
| Updater | 39 cases, 9 platform-specific skips; remaining cases passed |
| Ordinary/runtime locks | Helper passed; locked restore and actual publish passed for all three runtimes |
| Independent source review | Authentication, ownership, disable behavior, limits and canonical URL reviewed; findings corrected |

Relevant tests: `tests/Integration/McpProtocolTests.cs`, `McpSecurityTests.cs`,
`McpSettingsTests.cs`, `tests/E2E/mcp.dashboard.spec.ts`,
`web/test-languages.mjs` and `tools/test_update_installation.py`.

Protocol tests use an isolated HTTP host, temporary accounts/OAuth data and
in-memory simulators. Coverage includes real OAuth code/token exchange, read/write
tool calls, single-use confirmation, account changes, grant revocation and restart
persistence. The role/scope/switch matrix and foreign/expired drafts are covered
separately. No real heat pump was operated.

### Local Codex connection tested on 30 November 2026

Codex CLI 0.171.0 authenticated to the local Cockpit 1.2.0 container through
Streamable HTTP at `https://localhost:5082/mcp`. The registered public PKCE
client used a fixed loopback callback, trusted local HTTPS and scopes
`cockpit.read offline_access`. The CLI reported successful login and OAuth
authentication status. A separate ephemeral Codex session successfully called
`get_system` and `get_snapshot`; the source was MQTT and telemetry was returned.
MCP writes remained disabled. See the [reproducible setup](MCP-CODEX.md).

The real connection exposed and verified these fixes:

- HTTP partition cleanup must not dispose the DI-owned write budget shared with
  MCP. A non-owning adapter preserves the existing 30/minute limit.
- OpenIddict must register the exact `/mcp` resource and grant its resource
  permission to new and existing registrations. Unknown resources remain rejected.
- Consent CSP must permit the canonical origin of the OpenIddict-validated
  callback. Chromium otherwise blocks the post-consent redirect.

The affected integration suite passed **12 tests**, including resource indicators
in authorization/token requests, rejection of foreign resources, legacy-client
migration, retained grants, revocation and limiter ownership. The solution build
passed without warnings/errors, and **297 unit tests** passed. An isolated
Chromium reproduction confirmed the old CSP blockage and the corrected callback.
Docker image builds used locked restore; isolated simulator container smoke tests
passed. The final local deployment retained its existing data volume and reported
ready. These are connection/runtime checks, not new installer matrix certification.
No real-device command was prepared or executed in the connection test.

The subsequent MCP extension added `setQuietModePriority` and
`setHeatingRegulation` to the scalar allowlist without changing the existing
confirmation or device guards. Four protocol cases cover both values, read-only
and disabled-write rejection, invalid values, no send during preparation or with
`confirmed=false`, single-use confirmation and matching simulator readback.
The affected MCP/limiter suite passed **15 tests**, extended-command unit tests
passed **41 tests**, and the solution build passed without warnings/errors.
The updated Docker image passed the isolated simulator smoke test and was deployed
to the existing local instance.

Codex then authenticated with `cockpit.read cockpit.control offline_access`.
Read-only verification confirmed both MCP switches enabled, `prepare_command`
and `confirm_command` visible, and available contexts for quiet priority, heating
regulation and operating mode. No real-device draft or send was used to verify
write-access configuration; actual hardware command acceptance remains unverified.

Package publish does not prove Linux/ARM hardware execution. Actual Claude/ChatGPT
connections, public reachability, organization-specific permissions and production
deployment require separate verification.
