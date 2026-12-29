# Project Rules

## Inherited Rules

This repository lives in a rule hierarchy. Apply these files in addition to the rules below, in this order of increasing precedence:

| Level | File |
|---|---|
| Global | `../../AGENTS.md` |
| Tools | `../AGENTS.md` |

They define language, Git authority, branches, commit format, versioning principles, documentation style, evidence and the shared tool conventions (configuration, GUI threading, release builds). This file contains only what is specific to this repository and takes precedence over the inherited files.

If the inherited files are not present, for example in a fresh clone: write all repository content in English, never commit secrets, and never push, tag or publish without the user's approval.

## Project

AnWa NetBoxPorter reads data from NetBox through the REST API, writes it to JSON or YAML files and imports these files into another NetBox instance. References between objects are written as natural keys, not as numeric IDs, and dependencies are resolved on import.

- The work is split into milestones (one minor version each): 0.1 profiles and connection test, 0.2 schema, endpoints and single-endpoint export with the file format in `docs/file-format.md`, 0.3 natural keys, references and `--with-dependencies`, 0.4 import plan (graph, topological sort, cycles, diff), 0.5 `--apply` (create-only, upsert, update-only, two-step cycles, component matching), 0.6 bulk requests with fallback, result log, finished README. Each milestone delivers the CLI and the GUI for its feature.
- Implement one milestone at a time on its `feature/` branch. Merge into `main` only when the user confirms the milestone is complete; that merge is tagged `vX.Y.0`.
- Keep `README.md`, `README.de.md`, both manuals and `CHANGELOG.md` current with every behavior change.

## Decisions

User decisions of 2026-12-16; change them only with the user.

- NetBox 4.5 or newer as source and target (`NetBoxVersion.MinimumSupported`); older versions are refused with a clear message.
- Only core endpoints. Plugin endpoints (`/api/plugins/`) are not supported and are ignored; installed plugins are reported as a warning.
- No deletions in the target. A later `--prune` is only a possibility, limited to the exported selection, visible in the plan and executed only with `--apply`.
- Tokens are stored only on Windows, encrypted with DPAPI (`CurrentUser`). Other platforms get no token storage (`UnsupportedSecretProtector`); Core itself stays platform-independent.
- Integration tests run against the NetBox test instance on docker3 (`http://10.50.0.9:8011`) and only when `NETBOXPORTER_IT_PROFILE` names a profile the user created. The agent may create, change and delete test data there; it never sees the token. The home NetBox `10.10.1.30:8000` is read only on request.
- The user interface and all output (CLI and GUI) are available in German and English, with German as the default (user decision, 2026-12-29, replacing German only). The choice is saved in the settings file and applies to both programs. Texts are written in English in the code and XAML; the German texts are in `src/AnWa.NetBoxPorter.Core/Localization/de.json` with the English text as key, and every new text gets its German entry in the same change. Log output for developers, identifiers, JSON property names and all repository content are English.

## Stack

- Core (`src/AnWa.NetBoxPorter.Core`, `net10.0`): API client, profiles, and later schema, natural keys, dependency graph, export and import. No UI references, no console output; progress and cancellation through `IProgress<T>` and `CancellationToken`.
- CLI (`src/AnWa.NetBoxPorter.Cli`, `net10.0`, executable `netbox-porter`): System.CommandLine and Spectre.Console. Exit codes are defined in `ExitCodes.cs` and documented in the README; a change to them is a documented, user-visible change.
- GUI (`src/AnWa.NetBoxPorter.Gui`, `net11.0-windows`, executable `NetBoxPorter`): WPF with MaterialDesignThemes and the AnWa-Soft design library `AnWaSoft.Design.Wpf` from the local package feed `D:\Workspace\Claude\Design\packages` (`nuget.config`). It targets .NET 11 because the design library does. Windows with code-behind like the other AnWa-Soft tools; network work runs on the thread pool, widgets are updated on the UI thread.
- Tests (`tests/AnWa.NetBoxPorter.Tests`, `net10.0`): xUnit v3 on Microsoft.Testing.Platform. API tests use `INetBoxTransport` with recorded or hand-written responses in `Fixtures/`; default tests never contact a real system.
- `System.Text.Json` for JSON, YamlDotNet for YAML (from 0.2), Microsoft.Extensions.DependencyInjection and Logging. Package versions are pinned centrally in `Directory.Packages.props`; Microsoft.Extensions.* follow .NET 10. Add a dependency only when it is needed and name it in the commit body; heavier packages need the user's approval.
- `Nullable` and `ImplicitUsings` are enabled; warnings are errors.

## Configuration and Secrets

- Profiles live in `%APPDATA%\AnWa\NetBoxPorter\settings.json` (`Environment.SpecialFolder.ApplicationData`), written atomically. A profile has a unique name, base URL, encrypted token, token format, optional "do not verify TLS", optional private CA certificate and optional timeout.
- The environment variable `ANWA_NETBOXPORTER_DATA` (`AppPaths.OverrideVariable`) replaces the settings and the schema cache folder with one folder, for CLI and GUI. Agent runs that need no real profile set it to a folder in the scratchpad.
- The token format is detected from the value: `nbt_` prefix means v2 (`Authorization: Bearer`), otherwise legacy (`Authorization: Token`).
- A token never appears in logs, export files, exception messages, `ToString()` or command output. `ApiToken` holds the plain text only in memory; `ConnectionProfile` holds only the encrypted value.
- `Environment.GetFolderPath` ignores the `APPDATA` variable. In the Claude desktop app the agent's own shell sees an app-private copy of `%APPDATA%` and `%LOCALAPPDATA%`; only the user's terminal tabs see the real settings file with the user's profiles. Commands that need a real profile (manual CLI checks, integration tests, GUI checks) run in a terminal tab. Remove test profiles afterwards with `profile remove`.

## Manual and Help

- The manual and the help follow "Manual and Help" in `../AGENTS.md`. `HelpBook` (Core) reads `docs/manual/manual.de.md` and `manual.en.md`, which are embedded in Core.
- `HelpContext.Topic` gives a window or a part of it its topic: always the anchor of the German heading. The English topic is the one at the same place, so both manuals keep the same headings in the same order. A window with a topic gets the help button by itself.
- In the manual, only labels of the application are bold, exactly as they are written in the user interface of that language.
- The pictures exist once per language (`<name>.de.png`, `<name>.en.png`). After a visible change of a window, take them again with `pwsh tools/New-ManualPictures.ps1`: it runs the built application with a data folder of its own against `tools/netbox-demo-server.py`, so it needs no real NetBox. Check the pictures afterwards.

## Version

- The single version source is `<Version>` in `Directory.Build.props` (`x.y.z`, without `v`). The applications read it from the assembly informational version (`AppVersion.Current`); the GUI shows it as the window subtitle, the CLI in `--version` and the help text.

## Checks

Run before every commit that changes code:

```text
dotnet build -warnaserror
dotnet test
dotnet format --verify-no-changes
```

## Installer and Release

User decisions of 2026-12-16; change them only with the user.

- From version 0.4.0 on, releases are deployed like the other AnWa .NET tools: a local MSI and a GitHub release. The repository is `https://github.com/anwa/AnWa-NetBoxPorter` (public) under the MIT License (`LICENSE`); the setup shows no license page.
- The MSI is built with WiX 5 (`installer/AnWa.NetBoxPorter.Installer`), deliberately not WiX 6 or newer, whose EULA requires the Open Source Maintenance Fee. Do not upgrade WiX without the user's decision.
- The MSI contains the GUI in the installation folder and the CLI in its subfolder `cli`, both self-contained; the `cli` folder is appended to the system `PATH`.
- `tools/Build-Installer.ps1` is the pinned build recipe: self-contained win-x64 publish of GUI and CLI, CLI version check, German MSI into `dist\installer\` with SHA-256. The installer project is not part of the solution. `dist/` is git-ignored.
- The `UpgradeCode` in `Package.wxs` never changes once it is committed.
- For a release, build from the tagged commit as `../AGENTS.md` and `docs/DEPLOYMENT.md` describe, and record the build in `docs/DEPLOYMENT.md`.
- Every minor or major release (`X.Y.0`) gets a GitHub release for its tag with the `CHANGELOG.md` section as notes and the MSI and its `.sha256` file as assets; a patch release only with the user's explicit approval for that version. Pushing, creating the repository and creating releases need the user's approval in the conversation.
- Installing or uninstalling the MSI changes the machine; the user does it. Verify the MSI content read-only (properties, files, shortcut, `PATH` entry).

## GUI Verification

Visual verification of the GUI (layout, light and dark mode) is done by the user unless the agent actually started the application and inspected it; never claim GUI verification that was not performed.
