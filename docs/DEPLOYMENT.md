# Deployment

## Build Recipe

Release artifacts are built from the tagged commit in a clean, detached worktree outside the repository. The restore needs the package `AnWaSoft.Design.Wpf` in the local feed `D:\Workspace\Claude\Design\packages` in the version named in `Directory.Packages.props`:

```powershell
git worktree add --detach <scratch>\release-vX.Y.Z vX.Y.Z
cd <scratch>\release-vX.Y.Z
dotnet build -warnaserror
dotnet test
pwsh tools/Build-Installer.ps1
```

`tools/Build-Installer.ps1` publishes the Windows application (`net11.0-windows`) into `dist\publish\gui` and the CLI (`net10.0`) into `dist\publish\cli`, both self-contained for win-x64. It runs `netbox-porter --version` from the publish output and stops when the version differs from `Directory.Build.props`. Then it builds the WiX 5 MSI (German setup, culture de-DE) and writes `dist\installer\AnWaNetBoxPorter-Setup-X.Y.Z.msi` and its `.sha256` file. It refuses to overwrite an existing MSI of the same version without `-Force`.

Smoke test: start `dist\publish\gui\NetBoxPorter.exe` from the worktree and check that the main window opens and shows the expected version; the script has already checked the CLI. Check the MSI read-only: name, version, manufacturer, UpgradeCode, per-machine, files of both publish outputs without `.pdb`, the Start menu shortcut and the `PATH` entry for the `cli` folder. Then copy the MSI and its `.sha256` file into the repository's git-ignored `dist\installer\`, compare the SHA-256 and remove the worktree.

The MSI installs per machine into `C:\Program Files\AnWa NetBoxPorter`: the application in the folder itself, the CLI in its subfolder `cli`, because the two are self-contained with different .NET versions. The `cli` folder is appended to the system `PATH` and removed from it on uninstall. Profiles (`%APPDATA%\AnWa\NetBoxPorter`) and the schema cache (`%LOCALAPPDATA%\AnWa\NetBoxPorter`) are not part of the installation and stay on uninstall. The `UpgradeCode` in `installer/AnWa.NetBoxPorter.Installer/Package.wxs` never changes, so a higher version replaces the installed one. The project is licensed under the MIT License (`LICENSE`); the setup shows no license page.

Installing and uninstalling change the machine; the user does it.

## GitHub Release

After the user has approved the push and `main` and the tag are on GitHub, create the GitHub release of a minor or major version (`X.Y.0`; a patch version only with the user's explicit approval for that version) for its tag with the section of the version from `CHANGELOG.md` as notes and the MSI with its `.sha256` file as assets. When patch versions since the previous GitHub release had no release of their own, their `CHANGELOG.md` sections follow in the notes, newest first, as third-level headings below the line "Also contains the patch versions since X.Y.Z, which had no release of their own:".

```powershell
gh release create vX.Y.Z dist\installer\AnWaNetBoxPorter-Setup-X.Y.Z.msi dist\installer\AnWaNetBoxPorter-Setup-X.Y.Z.msi.sha256 --title "AnWa NetBoxPorter X.Y.Z" --notes-file <scratch>\notes-vX.Y.Z.md --verify-tag
```

Check afterwards that the release lists both assets and that the SHA-256 shown by GitHub matches the build record.

Versions 0.1.0 to 0.3.0 were tagged but have no MSI and no GitHub release.

## Build Records

| Version | Commit | Date | SDK | MSI SHA-256 | Result |
|---|---|---|---|---|---|
| 0.4.0 | `f946bb2` | 2026-12-16 | 11.0.101 | `9E319025ED833BA64DF7607C625AD31C7C07B4DE4FC35BDA04886762C4E3724C` | Built from the tag in a clean worktree. Build without warnings, 318 tests passed (3 integration tests skipped there; they passed against docker3 before the merge), format check clean. The published CLI reports 0.4.0; the published application starts and shows 0.4.0 with the buttons "Exportieren …" and "Import planen …" (screenshot, dark mode). MSI properties checked read-only (name AnWa NetBoxPorter, version 0.4.0, manufacturer, UpgradeCode `60148946-03DB-4C78-AB34-E5A4F908000E`, per-machine, language 1031, 641 files with `NetBoxPorter.exe` and `cli\netbox-porter.exe`, no .pdb, Start menu shortcut, system `PATH` entry for the `cli` folder, 85 MB); not installed by the agent. |
| 0.5.0 | `a9acf8c` | 2026-12-16 | 11.0.101 | `D081789FD75D7A379F2D50F0767220EC40C86F9C693ED15CC00DC345FAF54889` | Built from the tag in a clean worktree. Build without warnings, 328 tests passed (4 integration tests skipped there; they passed against docker3 before the merge), format check clean. The published CLI reports 0.5.0 and lists `--apply`, `--yes` and `--skip-errors`; the published application starts and shows 0.5.0 with "Exportieren …" and "Importieren …" (screenshot, dark mode). MSI properties checked read-only (name, version 0.5.0, manufacturer, UpgradeCode `60148946-03DB-4C78-AB34-E5A4F908000E`, per-machine, language 1031, 641 files with `NetBoxPorter.exe` and `cli\netbox-porter.exe`, no .pdb, Start menu shortcut, system `PATH` entry for the `cli` folder, 85 MB); not installed by the agent. |
| 0.6.0 | `f2e99da` | 2026-12-16 | 11.0.101 | `03B015EBBDC9F4475BAC7E44783D13268FC903170052CECC4EB11DAE3229FB4B` | Built from the tag in a clean worktree. Build without warnings, 340 tests passed (4 integration tests skipped there; they passed against docker3 before the merge), format check clean. The published CLI reports 0.6.0 and lists `--batch-size` and `--log`; the published application starts and shows 0.6.0 (screenshot, dark mode). MSI properties checked read-only (name, version 0.6.0, manufacturer, UpgradeCode `60148946-03DB-4C78-AB34-E5A4F908000E`, per-machine, language 1031, 641 files with `NetBoxPorter.exe` and `cli\netbox-porter.exe`, no .pdb, Start menu shortcut, system `PATH` entry for the `cli` folder, 85 MB); not installed by the agent. |
| 0.7.0 | `9cfad34` | 2026-12-16 | 11.0.101 | `6212345431763B57DAB1B2DC39F05B781CB1E32162D68192864D6FE8BF80CE2A` | Built from the tag in a clean worktree. Build without warnings, 343 tests passed (4 integration tests skipped there; they passed against docker3 before the merge), format check clean. The published CLI reports 0.7.0; the published application starts and shows 0.7.0 (screenshot, dark mode). MSI properties checked read-only (name, version 0.7.0, manufacturer, UpgradeCode `60148946-03DB-4C78-AB34-E5A4F908000E`, per-machine, language 1031, 641 files with `NetBoxPorter.exe` and `cli\netbox-porter.exe`, no .pdb, Start menu shortcut, system `PATH` entry for the `cli` folder, 85 MB); not installed by the agent. |
| 0.8.0 | `303688c` | 2026-12-16 | 11.0.101 | `94A28BB654EBE80086384CD6CA813196D3116FB199D25FB65442DDBB8B215B0A` | Built from the tag in a clean worktree. Build without warnings, 350 tests passed (4 integration tests skipped there; they passed against docker3 before the merge), format check clean. The published CLI reports 0.8.0; the published application starts and opens the embedded manual (screenshot, dark mode). MSI properties checked read-only (name, version 0.8.0, manufacturer, UpgradeCode `60148946-03DB-4C78-AB34-E5A4F908000E`, per-machine, language 1031, 641 files with `NetBoxPorter.exe` and `cli\netbox-porter.exe`, no .pdb, Start menu shortcut, system `PATH` entry for the `cli` folder, 85 MB); not installed by the agent. |
| 0.8.1 | `63ba7ae` | 2026-12-16 | 11.0.101 | `A8A47536C74E1E8A77728EDDDE23B5A6A77A9CA6554021C0B86C4066CF4E5726` | Patch release, built from the tag in a clean worktree. Build without warnings, 350 tests passed (4 integration tests skipped there), format check clean. The published CLI reports 0.8.1; the published application starts and shows 0.8.1 (screenshot, dark mode). MSI properties checked read-only (version 0.8.1, UpgradeCode `60148946-03DB-4C78-AB34-E5A4F908000E`, per-machine, 641 files, no .pdb, Start menu shortcut, system `PATH` entry for the `cli` folder, 85 MB); not installed by the agent. |
| 0.9.0 | `7f597ba` | 2026-12-16 | 11.0.101 | `E8CAEBFFFE5F324D9F376AF3BB6B2D01971332F063E6DA1619F7CF00BB825721` | Built from the tag in a clean worktree. Build without warnings, 356 tests passed (4 integration tests skipped there; they passed against docker3 before the merge), format check clean. The published CLI reports 0.9.0; the published application starts and shows the export tree in the NetBox menu layout (screenshot, dark mode). MSI properties checked read-only (version 0.9.0, UpgradeCode `60148946-03DB-4C78-AB34-E5A4F908000E`, per-machine, 641 files, no .pdb, Start menu shortcut, system `PATH` entry for the `cli` folder, 85 MB); not installed by the agent. |
