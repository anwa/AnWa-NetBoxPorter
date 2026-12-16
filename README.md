# AnWa NetBoxPorter

AnWa NetBoxPorter moves data between NetBox instances. It reads objects through the NetBox REST API, writes them to JSON or YAML files and imports these files into another NetBox. References between objects are written as natural keys (for example a site by its slug) instead of numeric IDs, because IDs differ between instances.

It comes as a command-line tool (`netbox-porter`) and a Windows application (`NetBoxPorter`). The user interface is German.

## Status

| Feature | State |
|---|---|
| Connection profiles with encrypted tokens, connection test | available (0.1) |
| Schema, endpoint list, export of endpoints and apps (JSON/YAML) | available (0.2) |
| Natural keys, references, export with dependencies | available (0.3) |
| Import plan (dry run) with dependency graph, cycles and diff | available (0.4) |
| Import with `--apply` (create-only, upsert, update-only) | available (0.5) |
| Bulk requests, result log | planned (0.6) |

Supported NetBox versions: 4.5 and newer, as source and as target. Plugin endpoints are not supported. NetBoxPorter never deletes objects in the target.

## Requirements

- Windows 10 or 11 (x64). Tokens are stored encrypted with Windows DPAPI; other platforms cannot store tokens.
- The MSI needs no separate .NET installation. Building from source needs the .NET 11 SDK.
- A NetBox API token. For an export a read-only token is enough; an import needs write permission for the imported object types.

## Installation

From version 0.4.0 on, every minor version is released on GitHub (https://github.com/anwa/AnWa-NetBoxPorter/releases) with the MSI `AnWaNetBoxPorter-Setup-X.Y.Z.msi` and its SHA-256. The MSI installs per machine into `C:\Program Files\AnWa NetBoxPorter`:

- the Windows application `NetBoxPorter.exe` with a Start menu shortcut,
- the command-line tool in the subfolder `cli`, which the setup appends to the system `PATH`, so that `netbox-porter` runs in every newly opened terminal.

Both are self-contained. A newer MSI replaces the installed version; profiles in `%APPDATA%\AnWa\NetBoxPorter` and the schema cache in `%LOCALAPPDATA%\AnWa\NetBoxPorter` are kept, also on uninstall. How the MSI is built is described in [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md).

## Building

```text
dotnet build AnWa.NetBoxPorter.slnx
dotnet test
```

The default tests never contact a NetBox instance. The integration tests read from a real instance and run only when the environment variable `NETBOXPORTER_IT_PROFILE` names an existing profile:

```powershell
$env:NETBOXPORTER_IT_PROFILE = 'lab'; dotnet test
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
| `schema --profile <name> --out <file>` | Saves the OpenAPI schema of the instance as JSON |
| `endpoints --profile <name> [--app <app>] [--refresh-schema]` | Lists the exportable endpoints |
| `export --profile <name> --select <sel> [--filter <f>] [--with-dependencies] [--format json\|yaml] --out <target> [--page-size <n>] [--refresh-schema]` | Exports objects to a file or a folder |
| `import --profile <target> --in <file or folder> [--mode create-only\|upsert\|update-only] [--details] [--apply [--yes] [--skip-errors]] [--refresh-schema]` | Plans the import into the target; with `--apply` carries it out |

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
| 2 | Invalid command line or input: unknown option or profile, invalid value or token format, unknown endpoint, filter that applies nowhere, export file not writable |
| 3 | NetBox not usable: no connection, TLS error, timeout, token rejected or NetBox older than 4.5 |
| 4 | The import plan contains errors or unresolved dependencies |
| 5 | An import with `--apply` failed for some objects, or was cancelled or aborted |

## Endpoints and schema

NetBoxPorter reads the endpoints and fields from the OpenAPI schema of each instance (`/api/schema/`); nothing about the NetBox data model is built in. An endpoint is exportable when it lists objects and accepts new ones. Not exportable are read-only endpoints (jobs, object changes, …), plugin endpoints and `users.tokens`, which holds secrets.

NetBox generates the schema on every request, which takes seconds and returns about 15 MB. NetBoxPorter therefore keeps it per NetBox version and plugin list in `%LOCALAPPDATA%\AnWa\NetBoxPorter\schema-cache`. `--refresh-schema` (or "Schema neu laden" in the application) loads it again.

```text
netbox-porter endpoints --profile lab
netbox-porter endpoints --profile lab --app dcim --json
```

## Export

```text
netbox-porter export --profile prod --select dcim.sites --out sites.yaml
netbox-porter export -p prod -s dcim,ipam -f site=hq -f dcim.devices:status=active -o ./export
netbox-porter export -p prod -s tenancy.tenants,extras.tags --format json -o ./export
netbox-porter export -p prod -s dcim.devices -f site=hq --with-dependencies -o hq.yaml
```

- `--select` takes apps (`dcim`), endpoints (`dcim.sites`) or object types (`dcim.site`), several times or separated by commas. An app selects all its exportable endpoints except personal data (bookmarks, notifications, subscriptions, table configurations), which can still be selected by endpoint.
- `--filter name=value` passes a NetBox query parameter to every selected endpoint that knows it and accepts the value (an ID filter such as `site_id` takes no slug); the others are exported unfiltered with a warning. `--filter endpoint:name=value` applies to one endpoint only. A filter that applies nowhere is an error.
- `--out` with the extension `.json`, `.yaml` or `.yml` writes one file; any other path is a folder with one file per object type that has objects (`dcim.site.yaml`, …). `--format` is needed only for a folder (default YAML) and must match a given file extension.
- `--with-dependencies` / `-d` adds every object the selection refers to, and the objects those refer to, until nothing is missing: for devices of a site, for example, the site, its region, the device types, their manufacturers, roles, platforms, racks and VLANs. The summary shows how many objects of each type were added. Users, groups, owners and permissions are not added; references to them keep their key, and they can be selected explicitly.
- Objects are read in pages of `--page-size` (default 500, at most 1000), ordered by ID.

The file format is described in [docs/file-format.md](docs/file-format.md). In short: a header with tool and NetBox version, profile name, time, selection and filters (never the URL or the token), then the objects per type. Each object keeps its source ID as `$id` and only the fields that can be written; choices are written as their value, tags as slugs, and every reference to another object as `{$ref: <type>, $id: <source ID>, $display: <text>, <natural key>}`. Generic references (`assigned_object_type` + `assigned_object_id`, `scope_type` + `scope_id`, cable terminations) become one reference each.

The natural key identifies the target in any instance: `slug` for a site, `manufacturer` and `slug` for a device type, `site`, `tenant` and `name` for a device, `device` and `name` for an interface, `vrf` and `address` for an IP address. [docs/natural-keys.md](docs/natural-keys.md) lists the keys of all types. Keys of objects outside the export are read by ID with only the key fields. A reference whose target cannot be read keeps `$id` and `$display` and is reported as a warning.

## Windows application

`NetBoxPorter.exe` shows the profiles on the left and the connection test on the right. "Neu", "Bearbeiten" and "Entfernen" manage profiles; when editing, an empty token field keeps the stored token. "Verbindung testen" runs the same test as `profile test` and can be cancelled. The application follows the Windows light or dark mode.

"Importieren …" opens the import window for the selected profile as target: an export file or folder, the mode, and the plan as a table with step, action, type, object and details (changed fields, fields of the second step, error messages), filtered to new, changed and failed objects, only errors, or all objects. "Übernehmen" carries out the plan after a confirmation and then shows the result per object in the same table; with errors in the plan it is only available when "Bei Fehlern im Plan die fehlerfreien Objekte trotzdem übernehmen" is checked. Changing the source or the mode requires a new plan.

"Exportieren …" opens the export window for the selected profile: a tree of apps and endpoints to check, a filter field (one filter per line, same syntax as `--filter`), "Abhängigkeiten mitexportieren", YAML or JSON, one file or one folder, and the target. Schema loading and export run in the background, show progress and can be cancelled; the result lists the objects per type, how many of them were added as dependencies, and the warnings.

CLI and application share the same settings file and schema cache.

## Import

```text
netbox-porter import --profile lab --in ./export
netbox-porter import -p lab -i hq.yaml -i tags.json --mode create-only --details
netbox-porter import -p lab -i ./export --json > plan.json
netbox-porter import -p lab -i ./export --apply
netbox-porter import -p lab -i ./export --apply --yes --skip-errors --json > result.json
```

`import` compares export files with the target profile and shows what an import would do. Without `--apply` it never writes to the target. Details, including the rules for keys, order and cycles, are in [docs/import.md](docs/import.md).

- `--in` takes files and folders (every `.json`, `.yaml` and `.yml` file in a folder), several times. Exports of several runs can be combined; the same object in two files must have the same content.
- Every object is looked up in the target by its natural key. Depending on `--mode` it is created, updated, left unchanged or skipped:

  | Mode | Object missing in the target | Object exists |
  |---|---|---|
  | `upsert` (default) | create | update the changed fields, or unchanged |
  | `create-only` | create | skip |
  | `update-only` | skip | update the changed fields, or unchanged |

- References are resolved against the import first (by `$id`) and then against the target (by natural key). A reference that is found in neither, a key that matches several target objects, a type the target does not know and a reference to an object that is not created are errors. Objects that depend on an object with an error are errors too.
- The objects to create or update are ordered so that every object comes after the objects it refers to. Cycles (a device whose primary IP is an address of one of its own new interfaces) are broken by leaving an optional reference out on creation and setting it in a second step; `primary_ip4`, `primary_ip6`, `oob_ip` and `primary_mac_address` are deferred first.
- The output lists the counts per type and all errors; `--details` lists every object that is created, updated, skipped or failed, in execution order, with the changed fields (`status: planned → active`). Fields that the target does not know are reported once and ignored.
- The exit code is 4 when the plan has errors, otherwise 0.

With `--apply` the plan is carried out after it is shown:

- It asks for confirmation; `--yes` skips the question, and in scripts or with `--json` it is required.
- A plan with errors is not applied; `--skip-errors` applies the objects without errors (objects that depend on an object with an error are errors themselves and are left out too).
- Objects are created and updated one by one in the order of the plan; fields deferred to break a cycle are set afterwards. An update sends only the changed fields, and of the custom fields only the changed ones.
- Components that NetBox creates from the templates of a new device or module (interfaces, console and power ports, front and rear ports, device and module bays, inventory items) are not created twice: the existing component of the same name is updated with the imported fields.
- When NetBox rejects an object, its error message is reported, the objects that depend on it fail too, and all other objects are still imported. A lost connection or a rejected token stops the import; Ctrl+C stops it before the next request. Nothing is ever deleted.
- The result lists the counts per type and every failed object; `--details` lists every object that was written, with its ID in the target. The exit code is 5 when an object failed or the import did not run to the end, otherwise 0.

## License

MIT License, see [LICENSE](LICENSE).
