# User accounts

The installer creates the first administrator interactively. Accounts are stored in SQLite; passwords use PBKDF2-SHA256 with a random per-account salt and 600,000 iterations. Sessions expire after 30 minutes.

| Role | Read data | Confirm enabled device changes | Manage users and settings |
| --- | --- | --- | --- |
| Reader | Yes | No | No |
| Reader + Writer | Yes | Yes | No |
| Administrator | Yes | Yes | Yes |

In Settings, administrators create accounts, change roles, reset passwords and disable or re-enable users. At least one active administrator must remain. Saving an account invalidates its existing sessions, including your own session when editing your account.

Login is required for MQTT operation. Network access requires HTTPS and login. Changes are validated on the server, including role, session, CSRF and concurrent-edit checks. The integrated C# MCP server uses the same accounts and checks the current account version and permissions on every call. Both MCP activation and MCP writes default off and are persistent admin settings. Device changes additionally require the existing control gates and explicit confirmation. See [MCP setup](MCP.md), [Claude](MCP-CLAUDE.md) and [ChatGPT](MCP-CHATGPT.md).

The account database defaults to users.db beside the history database. Unix installations restrict access to the installing account; Windows installations restrict the installation directory through ACLs. Protect the containing directory and SQLite journal files. Do not commit credentials or databases.
