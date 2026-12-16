# Changelog

All notable changes to AnWa NetBoxPorter are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions follow [Semantic Versioning](https://semver.org/).

## [0.2.0] - 2026-12-16

### Added

- Schema catalog read from the OpenAPI schema of each instance: exportable endpoints, writable fields, references, generic references, choices, tags, custom fields and filter parameters. The schema is cached per NetBox version and plugin list in `%LOCALAPPDATA%\AnWa\NetBoxPorter\schema-cache`.
- CLI commands `schema` (save the OpenAPI schema), `endpoints` (list exportable endpoints) and `export` (apps, endpoints or types; NetBox filters for all or one endpoint; JSON or YAML; one file or one file per type; paging).
- Export file format version 1, described in `docs/file-format.md`: header without URL or token, writable fields only, references as `$ref`/`$id`/`$display` with the slug, generic references and cable terminations as references, tags as slugs, choices as values.
- Export window in the Windows application with endpoint tree, filters, format and target, progress and cancellation.
- Integration test against a real instance, enabled by `NETBOXPORTER_IT_PROFILE`.

### Changed

- Error messages for HTTP 400 include the validation messages of NetBox.
- Requests have a timeout per request; the schema download allows up to three minutes.

## [0.1.0] - 2026-12-16

### Added

- Connection profiles in `%APPDATA%\AnWa\NetBoxPorter\settings.json` with name, base URL, API token, optional "do not verify TLS", optional private CA certificate and optional timeout.
- API tokens are stored encrypted with Windows DPAPI for the current user and never shown in output, logs or error messages. Legacy tokens (`Token`) and v2 tokens since NetBox 4.5 (`Bearer nbt_…`) are detected from their format.
- CLI `netbox-porter` with `profile list`, `profile add`, `profile edit`, `profile remove` and `profile test`, colored output, `--json` for machine-readable results, `--verbose` and documented exit codes.
- `profile test` reports the NetBox version, installed plugins, the user of the token with groups and directly assigned permissions, and warns about plain HTTP, disabled certificate checks and unsupported plugins. NetBox older than 4.5 is refused.
- WPF application `NetBoxPorter` in the AnWa-Soft design to manage profiles and test connections.
