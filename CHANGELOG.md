# Changelog

All notable changes to AnWa NetBoxPorter are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions follow [Semantic Versioning](https://semver.org/).

## [0.10.0] - 2026-12-29

### Added

- The user interface and the output of the command line are available in German and English. German stays the default; the language button in the title bar or `netbox-porter language en` saves the choice for both programs, and `--language` sets it for one call.
- The manual exists in German and English, with pictures, in `docs/manual`. The application shows the same text in the language of the user interface.
- F1 opens the manual in every window, also in dialogs, at the topic of the focused field. The export, import, profile and about windows have a help button in the title bar.
- The environment variable `ANWA_NETBOXPORTER_DATA` replaces the data folders for settings and schema cache with one folder, for the Windows application and the command line. Tokens stay encrypted there as well.

### Changed

- The manual window has one list of chapters and sections, finds topics that contain all entered words, marks them in the text and stays usable while a dialog is open.
- The columns of the import plan leave more room for the details.

### Fixed

- A data folder that cannot be created is reported as an error message instead of an unexpected error.

## [0.9.2] - 2026-12-28

### Fixed

- Started at the end of the setup, the application window opened behind the setup and other windows. It now comes to the front.

## [0.9.1] - 2026-12-28

### Security

- YamlDotNet updated to 18.1.2: a prepared YAML file could crash the application when it was imported (GHSA-r5w3-c3gf-w53h).

## [0.9.0] - 2026-12-16

### Added

- Export and import window: the endpoint tree can show the object types like the menu of the NetBox web interface (menus, groups and German labels such as "Geräte › Gerätekomponenten › Schnittstellen") or, as before, by API app and endpoint. "NetBox-Menü" and "API" above the tree switch between them; the checked types stay checked, and the choice is saved in `settings.json` as `treeLayout`. The menu view is the default.
- The menu is taken from the NetBox v4.7.7 source by `tools/generate-netbox-menu.py`; object types that the menu does not list appear under "Weitere".

## [0.8.1] - 2026-12-16

### Changed

- Import window: the buttons above the plan are named "Alle übernehmen" and "Keine übernehmen", so that they differ from "Alle" and "Keine" of the object types.

## [0.8.0] - 2026-12-16

### Added

- Title bar of the main window: theme switch (Windows setting, light, dark; saved in `settings.json` as `theme`), manual and about.
- Manual: German pages embedded in the application, with page list, search, links between pages and back navigation; F1 opens it. The pages are Markdown in `src/AnWa.NetBoxPorter.Gui/Manual`.
- About window: version, runtime, operating system, program folder, settings file, schema cache, project page and license; "Kopieren" puts them on the clipboard.

### Changed

- The import window is laid out like the export window: "Exportdatei laden" at the top (choosing a file or folder loads it, "Laden" loads a typed path), the object types of the loaded files with their object counts on the left, and mode, plan and result on the right. Only the checked object types are planned; changing them discards the plan.

## [0.7.0] - 2026-12-16

### Added

- Selection in the import window: every object that the plan creates or updates has a check box, "Alle" and "Keine" select all or no objects. Only the selected objects are written; the others are reported as skipped ("Nicht ausgewählt"). A new object is always written together with the new objects it refers to: selecting it also selects them, deselecting one of them also deselects the objects that need it.
- Result log: `notSelected` per object.

## [0.6.0] - 2026-12-16

### Added

- Bulk requests: consecutive objects of one type that do not refer to each other are created or updated with one request of up to `--batch-size` objects (default 50, 1 to 1000). When NetBox rejects such a request, its objects are written one by one, so that only the rejected objects fail. The deferred fields of the second step are set per type in the same way.
- Result log: `import --apply --log <file>` and "Protokoll speichern …" in the import window write the result of every object as JSON (format in `docs/import.md`). The output and the window show the number of requests.
- README: features, quick start and limits.

### Changed

- The components of a newly created device are read once per type to find the ones NetBox created from templates, instead of one request per component.
- A failed lookup of such components fails only the object instead of stopping the import.

## [0.5.0] - 2026-12-16

### Added

- `netbox-porter import --apply` carries out the import plan: objects are created and updated in the order of the plan, deferred fields are set in a second step, references become the IDs of the target. It asks for confirmation unless `--yes` is given; a plan with errors is only applied with `--skip-errors`. Exit code 5 when objects failed or the import did not finish.
- Components that NetBox creates from the templates of a new device or module are updated with the imported fields instead of being created twice.
- A rejected object fails only itself and the objects that depend on it; a lost connection or a rejected token stops the import; Ctrl+C stops before the next request. The result lists every object with its outcome and target ID, `--json` includes it.
- "Übernehmen" in the import window of the Windows application, with confirmation, progress, cancellation and the result per object.

### Changed

- The button in the main window is now called "Importieren …".

## [0.4.0] - 2026-12-16

### Added

- `netbox-porter import` plans the import of export files and folders into a target profile without writing anything: objects are matched by natural key and created, updated, left unchanged or skipped according to `--mode create-only|upsert|update-only`; updates list the changed fields; `--details` shows every object, `--json` the full plan. Exit code 4 when the plan has errors.
- References are resolved against the import and the target; missing, ambiguous and unknown references are errors, and errors pass on to dependent objects.
- Execution order by topological sort; cycles are broken by setting optional references (`primary_ip4` and similar first) in a second step. Described in `docs/import.md`.
- "Import planen …" in the Windows application: source file or folder, mode, and the plan as a filterable table.
- Installer: per-machine MSI built with WiX 5 (`tools/Build-Installer.ps1`) with the Windows application and the command-line tool, which the setup adds to the system `PATH`. Releases are published on GitHub from this version on; see `docs/DEPLOYMENT.md`.
- MIT License.

## [0.3.0] - 2026-12-16

### Added

- Natural keys for all 131 core object types of NetBox 4.7, listed in `docs/natural-keys.md`, with a default rule for types that are not in the table. References carry the full key of their target; key parts that are references are written as nested keys, generic ones with `$ref`.
- Keys of objects outside the export are read by ID with only their key fields, in batches. References to objects that cannot be read are reported as warnings.
- `export --with-dependencies` (`-d`) and "Abhängigkeiten mitexportieren" in the export window add all objects the selection refers to, transitively. Users, groups, owners and permissions are not followed. The header records `withDependencies`, the summary shows the added objects per type.

### Changed

- File upload fields (device type images, image attachments) are no longer exported; they held URLs of the source instance.
- References no longer carry only the slug; see `docs/file-format.md`.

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
