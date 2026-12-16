# AnWa NetBoxPorter

AnWa NetBoxPorter moves data between NetBox instances. It reads objects through the NetBox REST API, writes them to JSON or YAML files and imports these files into another NetBox. References between objects are written as natural keys (for example a site by its slug) instead of numeric IDs, because IDs differ between instances.

It comes as a command-line tool (`netbox-porter`) and a Windows application (`NetBoxPorter`). The user interface is German.

## Status

| Feature | State |
|---|---|
| Connection profiles with encrypted tokens, connection test | available (0.1) |
| Schema, endpoint list, export of single endpoints (JSON/YAML) | planned (0.2) |
| Natural keys, references, export with dependencies | planned (0.3) |
| Import plan (dry run) with dependency graph, cycles and diff | planned (0.4) |
| Import with `--apply` (create-only, upsert, update-only) | planned (0.5) |
| Bulk requests, result log | planned (0.6) |

Supported NetBox versions: 4.5 and newer, as source and as target. Plugin endpoints are not supported. NetBoxPorter never deletes objects in the target.

## Requirements

- Windows 10 or 11. Tokens are stored encrypted with Windows DPAPI; other platforms cannot store tokens.
- .NET 10 runtime for the CLI, .NET 11 Desktop runtime for the Windows application.
- A NetBox API token. For an export a read-only token is enough; an import needs write permission for the imported object types.

## Building

```text
dotnet build AnWa.NetBoxPorter.slnx
dotnet test
```

The Windows application uses the AnWa-Soft design library `AnWaSoft.Design.Wpf` from the local package feed `D:\Workspace\Claude\Design\packages` (see `nuget.config`).

## Connection profiles

A profile describes one NetBox instance:

| Field | Meaning |
|---|---|
| Name | Unique name (letters, digits, `.`, `-`, `_`; case-insensitive) |
| Base URL | for example `https://netbox.example.com`; a trailing `/api` is removed |
| API token | legacy token (40 characters, sent as `Authorization: Token …`) or v2 token since NetBox 4.5 (`nbt_<key>.<secret>`, sent as `Authorization: Bearer …`); the format is detected automatically |
| Do not verify TLS | for lab systems with self-signed certificates only |
| CA certificate | optional private CA (PEM or DER) to trust for this connection; the host name is still checked |
| Timeout | per request, 1–3600 seconds, default 30 |

Profiles are stored in `%APPDATA%\AnWa\NetBoxPorter\settings.json`. The token is encrypted with DPAPI for the current Windows user: only this user on this machine can decrypt it. Copying the file to another user or machine therefore requires setting the token again. Tokens never appear in output, logs, error messages or export files.

Plain `http://` and disabled certificate checks are allowed, but every save and test shows a warning.

## Command line

```text
netbox-porter profile add --name lab --url https://netbox.lab.local
netbox-porter profile list
netbox-porter profile test lab
netbox-porter profile edit lab --url https://netbox2.lab.local --timeout 60
netbox-porter profile remove lab
```

Without `--token`, `profile add` asks for the token with hidden input. In scripts, pass it on stdin; `--token <value>` also works, but ends up in the shell history:

```powershell
$env:NETBOX_TOKEN | netbox-porter profile add --name lab --url https://netbox.lab.local --token-stdin
```

| Command | Purpose |
|---|---|
| `profile list` | Lists all profiles with URL, token format, TLS mode and timeout |
| `profile add --name <name> --url <url> [--token <t> \| --token-stdin] [--skip-tls-verify] [--ca-cert <file>] [--timeout <s>]` | Adds a profile |
| `profile edit <name> [--new-name <n>] [--url <u>] [--token <t> \| --token-stdin] [--skip-tls-verify true\|false] [--ca-cert <file>] [--timeout <s>]` | Changes the given values; `--ca-cert ""` removes the CA certificate, `--timeout 0` restores the default |
| `profile remove <name> [--yes]` | Removes a profile; without `--yes` it asks, and in scripts it refuses |
| `profile test <name>` | Reads `/api/status/` and `/api/authentication-check/`: NetBox version, plugins, user, groups and directly assigned permissions |

Global options:

- `--json` writes the result as JSON to stdout (errors as `{"error": …, "exitCode": …}`).
- `--verbose` / `-v` logs the HTTP requests (method, path, status, duration; never headers) to stderr.
- `--help` and `--version`.

`profile test` shows what the API reveals about the token: the user, the groups and the object permissions assigned directly to the user. NetBox does not report through the API whether the user is a superuser or whether the token may write; the result says so when nothing else is visible.

### Exit codes

| Code | Meaning |
|---|---|
| 0 | Success |
| 1 | Unexpected error |
| 2 | Invalid command line or input: unknown option or profile, invalid value or token format |
| 3 | NetBox not usable: no connection, TLS error, timeout, token rejected or NetBox older than 4.5 |
| 4 | The import plan contains errors or unresolved dependencies (from 0.4) |
| 5 | An import with `--apply` failed for some objects (from 0.5) |

## Windows application

`NetBoxPorter.exe` shows the profiles on the left and the connection test on the right. "Neu", "Bearbeiten" and "Entfernen" manage profiles; when editing, an empty token field keeps the stored token. "Verbindung testen" runs the same test as `profile test` and can be cancelled. The application follows the Windows light or dark mode.

CLI and application share the same settings file.

## Planned export and import

The following describes the planned behaviour of the next milestones; it is not available yet.

```text
netbox-porter endpoints --profile lab
netbox-porter export --profile prod --select dcim.sites,dcim.devices --filter site=hq --with-dependencies --format yaml --out ./export
netbox-porter import --profile lab --in ./export --mode upsert
netbox-porter import --profile lab --in ./export --mode upsert --apply
```

Endpoints and fields are read from the OpenAPI schema of each instance. An import without `--apply` only shows the plan: create, update (with field diff), skip or error per object, and unresolved dependencies.
